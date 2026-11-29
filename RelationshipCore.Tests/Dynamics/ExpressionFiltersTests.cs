using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

public class ExpressionFiltersTests
{
    [Fact]
    public void MaskExpressionFilter_IntensityAboveOne_IsClampedToOne()
    {
        // C4 аудита: Intensity фильтра mask клампится в [0,1] наравне с остальными
        // типами-значениями — иначе Capture сохранял бы 1.5, а Restore падал.
        var filter = new MaskExpressionFilter(EmotionKind.Fear, EmotionKind.Joy, 1.5f);
        Assert.Equal(1f, filter.Intensity);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MaskExpressionFilter_UndefinedEmotionKind_Throws(bool invalidHidden)
    {
        var hidden = invalidHidden ? (EmotionKind)999 : EmotionKind.Fear;
        var shown = invalidHidden ? EmotionKind.Joy : (EmotionKind)999;

        Assert.Throws<ArgumentOutOfRangeException>(() => new MaskExpressionFilter(hidden, shown, 0.5f));
    }

    [Fact]
    public void SuppressExpressionFilter_NullKinds_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new SuppressExpressionFilter(null!));

    [Fact]
    public void SuppressExpressionFilter_UndefinedEmotionKind_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SuppressExpressionFilter(new[] { (EmotionKind)999 }));

    [Fact]
    public void SuppressExpressionFilter_KindsAreImmutableAfterExternalMutation()
    {
        // C4 аудита: внешняя мутация исходного массива не влияет на фильтр (защитная копия).
        var kinds = new[] { EmotionKind.Fear };
        var filter = new SuppressExpressionFilter(kinds);
        kinds[0] = EmotionKind.Joy;

        Assert.Equal(EmotionKind.Fear, Assert.Single(filter.Kinds));
    }

    [Fact]
    public void SuppressExpressionFilter_Kinds_RejectsCastAndMutation()
    {
        var filter = new SuppressExpressionFilter(new[] { EmotionKind.Fear });

        Assert.IsNotType<EmotionKind[]>(filter.Kinds);
        Assert.Throws<NotSupportedException>(() => ((IList<EmotionKind>)filter.Kinds)[0] = EmotionKind.Joy);
        Assert.Equal(EmotionKind.Fear, Assert.Single(filter.Kinds));
    }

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
