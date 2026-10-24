namespace RelationshipCore.Dynamics;

/// <summary>
/// Вектор интенсивностей двадцати четырёх эмоций (полный набор OCC-2e), каждая в [0,1].
/// Immutable: любое изменение возвращает новый вектор через <see cref="With"/>.
/// </summary>
public readonly struct EmotionVector : IEquatable<EmotionVector>
{
    /// <summary>Число компонент вектора эмоций (24 — полный набор листовых типов OCC-2e).</summary>
    public const int Count = 24;

    /// <summary>
    /// Закэшированный массив всех значений <see cref="EmotionKind"/>. Enum.GetValues&lt;T&gt;
    /// аллоцирует новый массив на каждый вызов, поэтому в горячем пути (Decay, Merge, модуляция
    /// личностью, сериализация) надо итерироваться по этому кэшу либо по индексу
    /// <c>(EmotionKind)i</c> через <see cref="Count"/>.
    /// </summary>
    public static ReadOnlySpan<EmotionKind> AllKinds => AllKindsArray;

    private static readonly EmotionKind[] AllKindsArray = Enum.GetValues<EmotionKind>();

    private readonly float[]? _values;

    private EmotionVector(float[] values)
    {
        _values = values;
    }

    /// <summary>
    /// Создаёт вектор из уже подготовленного буфера длины <see cref="Count"/>, принимая его во владение.
    /// Внутренний способ построить вектор за одну аллокацию; буфер не публикуется наружу.
    /// </summary>
    internal static EmotionVector FromBuffer(float[] values)
    {
        if (values.Length != Count)
        {
            throw new ArgumentException($"Ожидался буфер из {Count} эмоций, получено {values.Length}.", nameof(values));
        }

        return new EmotionVector(values);
    }

    public static readonly EmotionVector Zero = default;

    /// <summary>
    /// Вектор с одной ненулевой эмоцией — типичный результат правила триггера (рис. 2 статьи).
    /// Конечные значения вне [0,1] клампятся; нефинитные (NaN, ±∞) отклоняются
    /// ArgumentOutOfRangeException — NaN в состоянии недопустим (§5.2
    /// TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public static EmotionVector Single(EmotionKind kind, float intensity)
    {
        var values = new float[Count];
        values[(int)kind] = Clamp(intensity);
        return new EmotionVector(values);
    }

    public float this[EmotionKind kind] => _values is null ? 0f : _values[(int)kind];

    /// <summary>Возвращает новый вектор с изменённой интенсивностью одной эмоции, остальные без изменений. Нефинитное значение отклоняется ArgumentOutOfRangeException.</summary>
    public EmotionVector With(EmotionKind kind, float intensity)
    {
        var values = new float[Count];
        if (_values is not null)
        {
            Array.Copy(_values, values, Count);
        }

        values[(int)kind] = Clamp(intensity);
        return new EmotionVector(values);
    }

    /// <summary>
    /// Возвращает новый вектор, в котором все компоненты ниже <paramref name="threshold"/>
    /// обнулены. Используется для порога активации выражаемых эмоций (статья, III-C-3).
    /// Нефинитный порог отклоняется ArgumentOutOfRangeException.
    /// </summary>
    public EmotionVector Gate(float threshold)
    {
        if (!float.IsFinite(threshold))
        {
            throw new ArgumentOutOfRangeException(
                nameof(threshold), threshold, "Порог должен быть конечным числом (NaN и ±∞ недопустимы).");
        }

        var values = new float[Count];
        if (_values is not null)
        {
            for (int i = 0; i < Count; i++)
            {
                values[i] = _values[i] >= threshold ? _values[i] : 0f;
            }
        }

        return new EmotionVector(values);
    }

    // Конечные вне [0,1] клампятся (прежняя политика); нефинитные отклоняются явным
    // исключением — молчаливая подмена NaN нулём запрещена (§5.2).
    private static float Clamp(float v)
    {
        if (!float.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(
                nameof(v), v, "Интенсивность эмоции должна быть конечным числом (NaN и ±∞ недопустимы).");
        }

        return Math.Clamp(v, 0f, 1f);
    }

    // Доступ к компоненте по индексу с трактовкой null-буфера (Zero = default) как Count нулей —
    // нужен покомпонентному равенству и хеш-коду, чтобы Zero (default) равнялся вектору из
    // Count нулей, построенному через With/Builder (E4-K1).
    private float Component(int i) => _values is null ? 0f : _values[i];

    /// <summary>
    /// Покомпонентное равенство (включая вектор из Count нулей, построенный через With/Builder,
    /// и <see cref="Zero"/> = default). Без этой реализации ValueType.Equals ушёл бы в рефлексию
    /// и сравнил ссылки на массивы, что сделало бы Zero ≠ new Builder().Build() (E4-K1).
    /// </summary>
    public bool Equals(EmotionVector other)
    {
        for (int i = 0; i < Count; i++)
        {
            if (Component(i) != other.Component(i))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is EmotionVector other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        for (int i = 0; i < Count; i++)
        {
            hash.Add(Component(i));
        }

        return hash.ToHashCode();
    }

    public static bool operator ==(EmotionVector left, EmotionVector right) => left.Equals(right);

    public static bool operator !=(EmotionVector left, EmotionVector right) => !left.Equals(right);

    /// <summary>
    /// Покомпонентное сравнение с допуском <paramref name="epsilon"/> — для вещественной арифметики
    /// затухания/обновления, где точное равенство непрактично. По умолчанию epsilon = 1e-6.
    /// </summary>
    public bool ApproximatelyEquals(EmotionVector other, float epsilon = 1e-6f)
    {
        for (int i = 0; i < Count; i++)
        {
            if (MathF.Abs(Component(i) - other.Component(i)) > epsilon)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Пакетный построитель вектора: накапливает значения в один буфер и строит
    /// <see cref="EmotionVector"/> за одну аллокацию (вместо цепочки <see cref="With"/>).
    /// Используется там, где несколько компонент задаются сразу (EmotionRules.ComputeStimulus,
    /// EmotionRules.AddCompounds). По умолчанию буфер заполнен нулями.
    /// [П] Builder одноразовый: Build отдаёт вектору сам буфер, а не копию, поэтому
    /// любое последующее Set меняло бы уже построенный (immutable) вектор (Г2).
    /// </summary>
    public sealed class Builder
    {
        private readonly float[] _values = new float[Count];

        private bool _built;

        /// <summary>Задаёт интенсивность одной эмоции с клампом в [0,1]; нефинитное значение отклоняется ArgumentOutOfRangeException.</summary>
        public Builder Set(EmotionKind kind, float intensity)
        {
            ThrowIfBuilt();
            _values[(int)kind] = Clamp(intensity);
            return this;
        }

        /// <summary>Строит immutable-вектор, передавая буфер во владение.</summary>
        public EmotionVector Build()
        {
            ThrowIfBuilt();
            _built = true;
            return FromBuffer(_values);
        }

        private void ThrowIfBuilt()
        {
            if (_built)
            {
                throw new InvalidOperationException(
                    "EmotionVector.Builder одноразовый: после Build() буфер принадлежит " +
                    "построенному вектору. Создайте новый Builder.");
            }
        }
    }
}
