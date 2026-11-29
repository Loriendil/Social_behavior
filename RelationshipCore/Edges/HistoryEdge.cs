using System.Collections;

namespace RelationshipCore.Edges;

/// <summary>
/// Ребро, хранящее полную историю значений Relationship, а не только текущее (дисс. О'Коннора,
/// разделы 3.2.1 и 4.2.4 — "HistoryEdge"/"DeepEdge"). Каждое присваивание Relationship ДОПИСЫВАЕТ
/// значение в историю вместо замены — старые значения не теряются.
///
/// История хранится в кольцевом буфере: вытеснение самой старой записи при насыщении — O(1),
/// без сдвига массива; буфер растёт удвоением от <see cref="InitialCapacity"/> до
/// <see cref="MaxHistory"/>, поэтому короткоживущее ребро не платит за верхнюю границу.
///
/// Начальное значение (<see cref="InitialRelationship"/>) хранится ОТДЕЛЬНО от кольцевого
/// буфера и не вытесняется никогда: «начальное отношение» — это то, из чего выросло всё
/// остальное, и оно обязано переживать переполнение окна истории
/// (TASK_implementation_state_integrity_rev1.md, §9).
///
/// Совместимо с DeepGraph.AddEdge без каких-либо изменений вызывающего кода: AddEdge вызывает
/// Relationship-сеттер УЖЕ НАЙДЕННОГО существующего ребра (см. DeepGraph), поэтому если это ребро —
/// HistoryEdge, а не обычный Edge, то апдейт через throwaway `new Edge(from, to, updated)` (как это
/// уже делает SocialDynamicsEngine.WriteRelation) автоматически становится записью в историю.
/// SocialDynamicsEngine создаёт HistoryEdge для всех рёбер SocialRelation (см. ADR-011).
/// </summary>
public sealed class HistoryEdge : IEdge
{
    /// <summary>
    /// Верхняя граница длины истории (E4-K7). Диссертация О'Коннора (раздел 5.2) предупреждает про
    /// рост памяти в E × R: длинная симуляция с HistoryEdge гарантированно переполнила бы кучу.
    /// При превышении вытесняются САМЫЕ СТАРЫЕ записи. По умолчанию 1024.
    /// Задаётся через init при создании ребра; снапшот сохраняет фактическое содержимое.
    /// [П] Значение обязано быть положительным: при MaxHistory ≤ 0 эффективная ёмкость
    /// кольца обращается в ноль, а первая запись уже сделана конструктором под умолчанием,
    /// поэтому чтение Relationship ушло бы в деление по модулю нуля (Г3).
    /// </summary>
    public int MaxHistory
    {
        get => _maxHistory;
        init
        {
            if (value <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value), value, "MaxHistory должен быть строго положительным.");
            }

            _maxHistory = value;
        }
    }

    private readonly int _maxHistory = 1024;

    /// <summary>[К] Минимальная ёмкость, с которой начинается рост кольцевого буфера.</summary>
    private const int InitialCapacity = 4;

    // Кольцевой буфер: записи лежат в логических позициях (_start + i) % Capacity, i in [0, _count),
    // от самой старой (i = 0) к текущей (i = _count - 1). Модуль — именно Capacity, а не
    // _buffer.Length: при вырожденном MaxHistory < InitialCapacity буфер длиннее окна, и лишние
    // слоты никогда не используются.
    private IRelationship[] _buffer = new IRelationship[InitialCapacity];
    private int _start;   // индекс самой старой записи
    private int _count;   // сколько записей заполнено

    // Единственный экземпляр вида истории: обращение к History не выделяет память.
    private readonly HistoryView _historyView;

    // Счётчик версии для fail-fast при перечислении истории во время записи (Hunyuan B2).
    private int _version;

    public HistoryEdge(INode from, INode to, IRelationship relationship)
    {
        From = from;
        To = to;
        _historyView = new HistoryView(this);
        Relationship = relationship;
        InitialRelationship = relationship;
    }

    public INode From { get; }

    public INode To { get; }

    /// <summary>
    /// Неизменное начальное значение ребра (§9 TASK_implementation_state_integrity_rev1.md):
    /// первое значение, заданное при создании ребра. Живёт вне кольцевого буфера и потому
    /// не вытесняется при переполнении истории — в отличие от History[0], который после
    /// вытеснения показывает просто самую старую ИЗ ОСТАВШИХСЯ записей. init-аксессор нужен
    /// восстановлению из снапшота v9 (начальное значение могло уже выйти из окна истории).
    /// </summary>
    public IRelationship InitialRelationship { get; init; }

    /// <summary>
    /// Эффективная ёмкость кольца: длина буфера, ограниченная MaxHistory (буфер никогда не растёт
    /// выше MaxHistory, но при MaxHistory &lt; InitialCapacity стартовый буфер длиннее границы).
    /// </summary>
    private int Capacity => Math.Min(_buffer.Length, MaxHistory);

    /// <summary>Текущее (последнее записанное) значение. Присваивание ДОПИСЫВАЕТ в историю, не заменяет.</summary>
    public IRelationship Relationship
    {
        // Защита от пустой истории (E4-K13): до первой записи геттер возвращает null.
        get => _count > 0 ? _buffer[(_start + _count - 1) % Capacity] : null!;
        set
        {
            _version++; // fail-fast: перечисление истории во время записи запрещено (B2)

            // Инвариант MaxHistory > 0 обеспечивается при конструировании (init-аксессор, Г3),
            // поэтому отдельной ветки «история не ведётся» здесь нет.
            int capacity = Capacity;
            if (_count < capacity)
            {
                _buffer[(_start + _count) % capacity] = value;
                _count++;
            }
            else if (_buffer.Length < MaxHistory)
            {
                // Рост удвоением, но не выше MaxHistory; содержимое переносится
                // в порядке от старого к новому, кольцо «выпрямляется» (_start = 0).
                // Здесь capacity == _buffer.Length, поэтому старый модуль — длина старого буфера.
                int newLength = Math.Min(_buffer.Length * 2, MaxHistory);
                var grown = new IRelationship[newLength];
                for (int i = 0; i < _count; i++)
                {
                    grown[i] = _buffer[(_start + i) % _buffer.Length];
                }

                _buffer = grown;
                _start = 0;
                _buffer[_count] = value;
                _count++;
            }
            else
            {
                // Буфер насыщен (capacity == MaxHistory): запись встаёт на место самой старой,
                // окно сдвигается по кругу — вытеснение за O(1), без копирования (E4-K7).
                _buffer[_start] = value;
                _start = (_start + 1) % capacity;
            }
        }
    }

    /// <summary>
    /// Полная история значений от самой старой к текущей; последний элемент == Relationship.
    /// Обращение к свойству не выделяет память (возвращается один и тот же вид поверх буфера);
    /// материализация через ToList() — на стороне вызывающего.
    /// </summary>
    public IReadOnlyList<IRelationship> History => _historyView;

    /// <summary>Сколько раз было установлено значение Relationship (включая текущее).</summary>
    public int Count => _count;

    /// <summary>
    /// Значение Relationship stepsBack шагов назад от текущего (1 — предыдущее значение, 2 — то,
    /// что было перед ним, и т.д.); null, если истории на столько шагов назад ещё нет
    /// (в т.ч. после вытеснения старых записей — см. <see cref="MaxHistory"/>).
    /// </summary>
    public IRelationship? PreviousRelationship(int stepsBack = 1)
    {
        int index = _count - 1 - stepsBack;
        return index >= 0 ? _buffer[(_start + index) % Capacity] : null;
    }

    /// <summary>
    /// Вид поверх кольцевого буфера: отображает индекс i в _buffer[(_start + i) % Capacity]
    /// без выделения памяти и без копирования.
    /// </summary>
    private sealed class HistoryView : IReadOnlyList<IRelationship>
    {
        private readonly HistoryEdge _edge;

        public HistoryView(HistoryEdge edge) => _edge = edge;

        public int Count => _edge._count;

        public IRelationship this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_edge._count);
                int capacity = _edge.Capacity;
                return _edge._buffer[(_edge._start + index) % capacity];
            }
        }

        public IEnumerator<IRelationship> GetEnumerator()
        {
            // Стандартный .NET fail-fast (Hunyuan B2): запись в историю во время обхода
            // меняла бы читаемые значения молча — теперь это явная ошибка.
            int version = _edge._version;
            int capacity = _edge.Capacity;
            for (int i = 0; i < _edge._count; i++)
            {
                if (_edge._version != version)
                {
                    throw new InvalidOperationException("История ребра изменена во время перечисления.");
                }

                yield return _edge._buffer[(_edge._start + i) % capacity];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
