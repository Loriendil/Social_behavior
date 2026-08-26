using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

/// <summary>
/// Структурная фиксация перечисления <see cref="EmotionKind"/> редакции OCC-2e (24 типа,
/// этап A). Индексы 0..9 зафиксированы форматом снапшота: снапшот сериализует эмоции
/// позиционным массивом, и сдвиг индекса сломал бы чтение файлов версий 1-5.
/// </summary>
public class EmotionKindTests
{
    [Fact]
    public void EmotionKind_HasExactly24Members()
    {
        Assert.Equal(24, Enum.GetValues<EmotionKind>().Length);
    }

    [Fact]
    public void SelfReproach_KeepsIndex7_AfterRename()
    {
        // Индекс сохранён при переименовании на шаге 1 (OCC-1e и вторичная литература: shame).
        Assert.Equal(7, (int)EmotionKind.SelfReproach);
    }

    [Fact]
    public void Reproach_KeepsIndex9_AfterRename()
    {
        // Индекс сохранён при переименовании на шаге 1 (у Ochs эта эмоция ошибочно названа anger).
        Assert.Equal(9, (int)EmotionKind.Reproach);
    }

    [Fact]
    public void Anger_IsNewCompoundAtIndex17()
    {
        // Новая составная эмоция (reproach + distress), не путается со старым индексом 9.
        Assert.Equal(17, (int)EmotionKind.Anger);
    }

    [Fact]
    public void SelfSatisfaction_AtIndex18_Gratification_AtIndex10()
    {
        // Защита от смешения имён между изданиями OCC: в 1e «gratification» означало
        // компаунд pride+joy (здесь — SelfSatisfaction, 18), а в 2e Gratification (10) —
        // листовой тип «подтверждение желательной перспективы».
        Assert.Equal(18, (int)EmotionKind.SelfSatisfaction);
        Assert.Equal(10, (int)EmotionKind.Gratification);
    }
}
