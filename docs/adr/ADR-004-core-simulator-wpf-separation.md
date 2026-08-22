# ADR-004: Разделение ядра, симулятора и WPF

## Контекст

WPF-приложение изначало держало граф, движок и UI-логику в одном `MainWindow`, что мешало тестированию.

## Решение

Вынести модельную логику в `RelationshipSimulator.SimulationSession` — класс без зависимостей от `System.Windows`. `MainWindow` становится тонким code-behindом: обработчик → вызов `Session` → обновление UI-коллекций.

## Последствия

- `RelationshipCore.Tests` и `RelationshipSimulator.Tests` покрывают ядро и сессию без STA-потока.
- WPF-тесты остались только для genuinely UI-специфичного поведения (индикатор файла, очистка таблиц).
