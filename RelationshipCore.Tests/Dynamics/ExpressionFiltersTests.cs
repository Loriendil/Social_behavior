using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

public class ExpressionFiltersTests
{
    [Fact]
    public void Suppress_RemovesSpecifiedEmotions()
    {
        var vector = EmotionVector.Zero
            .With(EmotionKind.Joy, 0.8f)
            .With(EmotionKind.Fear, 0.6f);

        var filter = ExpressionFilters.Suppress(EmotionKind.Fear);
        var result = filter.Apply(vector);

        Assert.Equal(0.8f, result[EmotionKind.Joy], precision: 5);
        Assert.Equal(0f, result[EmotionKind.Fear], precision: 5);
    }

    [Fact]
    public void Mask_ReplacesHiddenWithShown_WhenHiddenIsPresent()
    {
        var vector = EmotionVector.Zero
            .With(EmotionKind.Fear, 0.7f)
            .With(EmotionKind.Joy, 0.2f);

        var filter = ExpressionFilters.Mask(EmotionKind.Fear, EmotionKind.Joy, 0.9f);
        var result = filter.Apply(vector);

        Assert.Equal(0f, result[EmotionKind.Fear], precision: 5);
        Assert.Equal(0.9f, result[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Mask_DoesNothing_WhenHiddenIsAbsent()
    {
        var vector = EmotionVector.Zero
            .With(EmotionKind.Joy, 0.8f);

        var filter = ExpressionFilters.Mask(EmotionKind.Fear, EmotionKind.Joy, 0.9f);
        var result = filter.Apply(vector);

        Assert.Equal(0f, result[EmotionKind.Fear], precision: 5);
        Assert.Equal(0.8f, result[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Mask_ProducesFalseCongruence()
    {
        // Притворное совпадение эмоций: переживает distress, но выражает joy.
        // Наблюдатель, также испытывающий joy, увидит совпадение и solidarity вырастет,
        // хотя переживания противоположны.
        var felt = EmotionVector.Zero
            .With(EmotionKind.Distress, 0.8f)
            .With(EmotionKind.Joy, 0f);

        var mask = ExpressionFilters.Mask(EmotionKind.Distress, EmotionKind.Joy, 0.8f);
        var expressed = mask.Apply(felt.Gate(0.05f));

        Assert.Equal(0f, expressed[EmotionKind.Distress], precision: 5);
        Assert.Equal(0.8f, expressed[EmotionKind.Joy], precision: 5);
    }
}
