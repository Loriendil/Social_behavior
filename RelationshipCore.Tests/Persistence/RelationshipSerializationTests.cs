using System.Text.Json;
using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;

namespace RelationshipCore.Tests.Persistence;

public class RelationshipSerializationTests
{
    private static RelationshipSerializerRegistry RegistryWithDefaults() => new();

    [Fact]
    public void TryRead_SocialRelation_ReturnsTrueAndValue()
    {
        var json = "{\"type\":\"SocialRelation\",\"liking\":0.5,\"dominance\":-0.3,\"familiarity\":0.1,\"solidarity\":0.2}";
        using var document = JsonDocument.Parse(json);

        bool ok = RelationshipSerialization.TryRead(document.RootElement, RegistryWithDefaults(), out var result, out string error);

        Assert.True(ok);
        Assert.Empty(error);
        var relation = Assert.IsType<SocialRelation>(result);
        Assert.Equal(0.5f, relation.Liking, precision: 5);
    }

    [Fact]
    public void TryRead_MissingType_ReturnsFalseAndError()
    {
        var json = "{\"liking\":0.5}";
        using var document = JsonDocument.Parse(json);

        bool ok = RelationshipSerialization.TryRead(document.RootElement, RegistryWithDefaults(), out var result, out string error);

        Assert.False(ok);
        Assert.Null(result);
        Assert.Contains("дискриминатор", error);
    }

    [Fact]
    public void TryRead_UnknownType_ReturnsFalseAndError()
    {
        var json = "{\"type\":\"Unknown\"}";
        using var document = JsonDocument.Parse(json);

        bool ok = RelationshipSerialization.TryRead(document.RootElement, RegistryWithDefaults(), out var result, out string error);

        Assert.False(ok);
        Assert.Null(result);
        Assert.Contains("Unknown", error);
    }

    [Fact]
    public void Register_AfterBuildJsonOptions_Throws()
    {
        // Г6: кэш JsonSerializerOptions строится лениво и не инвалидируется, поэтому
        // регистрация после первой сборки опций отвергается исключением.
        // Собственный экземпляр, а не Default: заморозка статического синглтона
        // повлияла бы на другие тесты при параллельном выполнении.
        var registry = new RelationshipSerializerRegistry();
        registry.BuildJsonOptions(writeIndented: false);

        Assert.Throws<InvalidOperationException>(
            () => registry.Register("ActionCarrying", new ActionCarryingRelationship.Serializer()));
    }

    [Fact]
    public void Register_BeforeFirstBuild_WorksAndSerializes()
    {
        // Г6: регистрация до первой сборки опций по-прежнему работает,
        // зарегистрированный тип сериализуется.
        var registry = new RelationshipSerializerRegistry();
        registry.Register("ActionCarrying", new ActionCarryingRelationship.Serializer());

        var relationship = new ActionCarryingRelationship(1, new ActionId(7), 2);
        bool ok = RelationshipSerialization.TryWrite(relationship, registry, out string? json, out string error);

        Assert.True(ok, error);
        Assert.Contains("\"type\":\"ActionCarrying\"", json);
    }

    [Fact]
    public void DefaultRegistry_IsSingleton()
    {
        // E4-P5: реестр по умолчанию — статический синглтон, чтобы кэш конвертеров
        // System.Text.Json переиспользовался между вызовами сериализации.
        Assert.Same(RelationshipSerializerRegistry.Default, RelationshipSerializerRegistry.Default);
    }

    [Fact]
    public void BuildJsonOptions_CachesPerIndentFlag()
    {
        // E4-P5: опции строятся лениво и кэшируются по флагу WriteIndented.
        var registry = new RelationshipSerializerRegistry();

        var indented1 = registry.BuildJsonOptions(writeIndented: true);
        var indented2 = registry.BuildJsonOptions(writeIndented: true);
        var flat1 = registry.BuildJsonOptions(writeIndented: false);
        var flat2 = registry.BuildJsonOptions(writeIndented: false);

        Assert.Same(indented1, indented2);
        Assert.Same(flat1, flat2);
        Assert.NotSame(indented1, flat1);
    }
}
