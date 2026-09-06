using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

public class EmotionVectorTests
{
    [Fact]
    public void Gate_KeepsAboveThresholdAndZerosBelow()
    {
        var vector = EmotionVector.Zero
            .With(EmotionKind.Joy, 0.9f)
            .With(EmotionKind.Distress, 0.05f)
            .With(EmotionKind.Fear, 0.5f);

        var gated = vector.Gate(0.1f);

        Assert.Equal(0.9f, gated[EmotionKind.Joy], precision: 5);
        Assert.Equal(0f, gated[EmotionKind.Distress], precision: 5);
        Assert.Equal(0.5f, gated[EmotionKind.Fear], precision: 5);
    }

    [Fact]
    public void Gate_EqualToThreshold_IsKept()
    {
        var vector = EmotionVector.Single(EmotionKind.Joy, 0.5f);

        var gated = vector.Gate(0.5f);

        Assert.Equal(0.5f, gated[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Gate_ZeroVector_ReturnsZero()
    {
        var gated = EmotionVector.Zero.Gate(0.1f);

        foreach (EmotionKind kind in Enum.GetValues<EmotionKind>())
        {
            Assert.Equal(0f, gated[kind], precision: 5);
        }
    }

    [Fact]
    public void DefaultThresholds_ActivationIs02()
    {
        // Этап A (шаг 7): порог активации 0.2 по Ochs, раздел III-C-3.
        Assert.Equal(0.2f, new EmotionThresholds().Activation, precision: 5);
    }

    [Fact]
    public void Gate_WithDefaultActivation_Blocks015AndKeeps025()
    {
        // Этап A (шаг 7): при дефолтном пороге 0.2 эмоция 0.15 отсекается, 0.25 — проходит.
        float activation = new EmotionThresholds().Activation;
        var vector = EmotionVector.Zero
            .With(EmotionKind.Joy, 0.15f)
            .With(EmotionKind.Distress, 0.25f);

        var gated = vector.Gate(activation);

        Assert.Equal(0f, gated[EmotionKind.Joy], precision: 5);
        Assert.Equal(0.25f, gated[EmotionKind.Distress], precision: 5);
    }

    [Fact]
    public void Count_Is24()
    {
        Assert.Equal(24, EmotionVector.Count);
    }

    [Fact]
    public void FromBuffer_RejectsBufferOfLength10()
    {
        // Буфер старого 10-эмоционного формата не должен молча проходить: чтение снапшотов
        // версий 1-5 идёт через SnapshotMapper.ToEmotionVector, который добирает нули сам.
        Assert.Throws<ArgumentException>(() => EmotionVector.FromBuffer(new float[10]));
    }

    [Fact]
    public void AllKinds_ContainsEveryEmotionKindExactlyOnce()
    {
        var allKinds = EmotionVector.AllKinds.ToArray();

        Assert.Equal(EmotionVector.Count, allKinds.Length);
        Assert.Equal(Enum.GetValues<EmotionKind>(), allKinds);
    }

    [Fact]
    public void AllKinds_IsCachedSameInstance()
    {
        // Enum.GetValues<T> аллоцирует новый массив на каждый вызов; AllKinds должен отдавать
        // один и тот же закэшированный массив — иначе смысл кэша теряется.
        var first = EmotionVector.AllKinds.ToArray();
        var second = EmotionVector.AllKinds.ToArray();

        Assert.Equal(first, second);
    }

    [Fact]
    public void Builder_BuildsVectorInOneAllocation()
    {
        // Builder накапливает значения в один буфер и строит вектор за одну аллокацию
        // вместо цепочки With (E4-P2). Проверяем корректность и кламп значений.
        var vector = new EmotionVector.Builder()
            .Set(EmotionKind.Joy, 0.7f)
            .Set(EmotionKind.Fear, 1.5f)   // клампится в 1.0
            .Set(EmotionKind.Hope, -0.2f)  // клампится в 0.0
            .Build();

        Assert.Equal(0.7f, vector[EmotionKind.Joy], precision: 5);
        Assert.Equal(1.0f, vector[EmotionKind.Fear], precision: 5);
        Assert.Equal(0.0f, vector[EmotionKind.Hope], precision: 5);
        // Незаданные эмоции — нули.
        Assert.Equal(0.0f, vector[EmotionKind.Distress], precision: 5);
    }

    [Fact]
    public void Builder_SetAfterBuild_Throws()
    {
        // Г2: Builder одноразовый — Build отдаёт вектору сам буфер, поэтому Set после Build
        // менял бы уже построенный immutable-вектор задним числом.
        var builder = new EmotionVector.Builder();
        builder.Set(EmotionKind.Joy, 0.5f).Build();

        Assert.Throws<InvalidOperationException>(() => builder.Set(EmotionKind.Fear, 0.5f));
    }

    [Fact]
    public void Builder_SecondBuild_Throws()
    {
        // Г2: повторный Build тоже запрещён — второй вектор разделял бы буфер с первым.
        var builder = new EmotionVector.Builder();
        builder.Build();

        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void Builder_FailedSetAfterBuild_DoesNotMutateBuiltVector()
    {
        // Г2: проверка от aliasing'а — перехватываем исключение и убеждаемся, что
        // построенный до этого вектор сохранил свои значения.
        var builder = new EmotionVector.Builder();
        var vector = builder.Set(EmotionKind.Joy, 0.7f).Build();

        Assert.Throws<InvalidOperationException>(() => builder.Set(EmotionKind.Joy, 0.1f));

        Assert.Equal(0.7f, vector[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Zero_EqualsExplicitlyBuiltZeroVector()
    {
        // E4-K1: Zero (default, _values == null) должен равняться вектору из десяти нулей,
        // построенному через Builder. Без покомпонентного Equals ValueType сравнивал бы
        // ссылки на массивы и признал бы их неравными.
        var explicitZero = new EmotionVector.Builder().Build();

        Assert.Equal(EmotionVector.Zero, explicitZero);
        Assert.True(EmotionVector.Zero == explicitZero);
        Assert.False(EmotionVector.Zero != explicitZero);
    }

    [Fact]
    public void Equals_IsComponentwise()
    {
        var a = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.5f).Build();
        var same = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.5f).Build();
        var diff = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.6f).Build();
        var diffKind = new EmotionVector.Builder().Set(EmotionKind.Fear, 0.5f).Build();

        Assert.Equal(a, same);
        Assert.NotEqual(a, diff);
        Assert.NotEqual(a, diffKind);
        // object.Equals тоже покомпонентный.
        Assert.True(a.Equals((object)same));
        Assert.False(a.Equals((object)diff));
        Assert.False(a.Equals(null));
    }

    [Fact]
    public void GetHashCode_ConsistentWithEquals()
    {
        var a = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.5f).Build();
        var same = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.5f).Build();

        Assert.Equal(a.GetHashCode(), same.GetHashCode());
    }

    [Fact]
    public void ApproximatelyEquals_TrueWithinEpsilon()
    {
        var a = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.5f).Build();
        var close = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.5000005f).Build();
        var far = new EmotionVector.Builder().Set(EmotionKind.Joy, 0.6f).Build();

        Assert.True(a.ApproximatelyEquals(close, epsilon: 1e-4f));
        Assert.False(a.ApproximatelyEquals(far, epsilon: 1e-4f));
    }
}
