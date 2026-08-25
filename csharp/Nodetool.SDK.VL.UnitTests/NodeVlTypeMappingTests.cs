using Nodetool.SDK.Api.Models;
using Nodetool.SDK.Types;
using Nodetool.SDK.Types.Assets;
using Nodetool.SDK.Values;
using Nodetool.SDK.VL.Factories;
using Nodetool.SDK.VL.Nodes;
using Nodetool.SDK.VL.Utilities;
using SkiaSharp;
using System.Text.Json.Nodes;
using VL.Lib.Collections;
using Xunit;
using VlPath = VL.Lib.IO.Path;

namespace Nodetool.SDK.VL.UnitTests;

public class NodeVlTypeMappingTests
{
    [Fact]
    public void UnsupportedDeclaredType_ReportsObjectFallback()
    {
        var metadata = new NodeTypeDefinition { Type = "custom_model" };

        Assert.True(VlTypeMapping.UsesObjectFallback(metadata));
        Assert.False(VlTypeMapping.UsesObjectFallback(
            new NodeTypeDefinition { Type = "object" }));
    }

    [Fact]
    public void OptionConstrainedString_UsesDynamicVlEnum()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "str",
            TypeName = "ResizeMode",
            Values = ["cover", "contain"]
        };

        var (type, _) = VlTypeMapping.MapNodeInputType(metadata);

        Assert.NotNull(type);
        Assert.True(typeof(IDynamicEnum).IsAssignableFrom(type));
    }

    [Fact]
    public void DynamicEnumType_HasCompactIdentityAndParameterlessDefault()
    {
        var (type, _) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition
            {
                Type = "enum",
                TypeName = "ResizeMode",
                Values = ["cover", "contain"]
            });
        Assert.NotNull(type);

        var instance = Activator.CreateInstance(type);

        Assert.IsAssignableFrom<IDynamicEnum>(instance);
        Assert.True(
            type.ToString().Length < 300,
            $"Dynamic enum type name is too long: {type}");
    }

    [Fact]
    public void DynamicEnumDefaultAndOutput_RestoreWireSelection()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "enum",
            TypeName = "ResizeMode",
            Values = ["cover", "contain"]
        };
        var (type, fallback) = VlTypeMapping.MapNodeType(metadata);
        Assert.NotNull(type);

        var converted = VlValueConversion.ConvertOrFallback(
            "contain",
            type,
            fallback);
        var dynamicEnum = Assert.IsAssignableFrom<IDynamicEnum>(converted);

        Assert.Equal("contain", dynamicEnum.Value);
        Assert.Equal("contain", VlValueConversion.NormalizeForTransport(converted!));
    }

    [Fact]
    public void IndividualNodeEnumOutput_RestoresWireSelection()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "enum",
            TypeName = "ResizeMode",
            Values = ["cover", "contain"]
        };
        var (type, _) = VlTypeMapping.MapNodeType(metadata);
        Assert.NotNull(type);

        var converted = NodeBase.ConvertNodeToolValueToExpectedType(
            NodeToolValue.From("contain"),
            type);

        Assert.Equal(
            "contain",
            Assert.IsAssignableFrom<IDynamicEnum>(converted).Value);
    }

    [Fact]
    public void InvalidByteList_DoesNotWrapValues()
    {
        var converted = NodeBase.ConvertNodeToolValueToExpectedType(
            NodeToolValue.From(new[] { 1, 256 }),
            typeof(byte[]));

        Assert.Empty(Assert.IsType<byte[]>(converted));
    }

    [Fact]
    public void DynamicEnumSpread_NormalizesEachWireValue()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "enum",
            TypeName = "Quality",
            Values = [1L, 2L]
        };
        var (elementType, fallback) = VlTypeMapping.MapNodeType(metadata);
        Assert.NotNull(elementType);
        var selected = VlValueConversion.ConvertOrFallback(
            2L,
            elementType,
            fallback);
        var spread = VlValueConversion.CreateCollection(
            typeof(Spread<>).MakeGenericType(elementType!),
            elementType!,
            [selected]);

        var normalized = Assert.IsType<object[]>(
            VlValueConversion.NormalizeDynamicEnumsForTransport(spread));

        Assert.Equal(2L, Assert.Single(normalized));
    }

    [Fact]
    public void ListElementType_IsMappedRecursively()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "list",
            TypeArgs = [new NodeTypeDefinition { Type = "int" }]
        };

        var (type, defaultValue) = VlTypeMapping.MapNodeType(metadata);

        Assert.Equal(typeof(Spread<int>), type);
        Assert.Empty(Assert.IsType<Spread<int>>(defaultValue));
    }

    [Fact]
    public void MessageHistory_UsesPortableTypedSpread()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "list",
            TypeArgs = [new NodeTypeDefinition { Type = "message" }]
        };

        var (type, defaultValue) = VlTypeMapping.MapNodeInputType(metadata);

        Assert.Equal(typeof(Spread<NodeToolMessage>), type);
        Assert.Empty(Assert.IsType<Spread<NodeToolMessage>>(defaultValue));
    }

    [Fact]
    public async Task MessageHistory_NormalizesToNamedWireMaps()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "list",
            TypeArgs = [new NodeTypeDefinition { Type = "message" }]
        };
        var history = new[]
        {
            MessageNodeFactory.CreateMessage(
                NodeToolMessageRole.User,
                "Earlier question",
                null,
                false)
        };

        var wire = Assert.IsType<object[]>(
            await NodeBase.ConvertNodeInputValueAsync(
                "history",
                metadata,
                history,
                useTemporaryAssetUploads: false,
                CancellationToken.None));
        var message = Assert.IsType<Dictionary<string, object?>>(Assert.Single(wire));

        Assert.Equal("user", message["role"]);
        Assert.Equal("Earlier question", message["content"]);
    }

    [Fact]
    public void BinaryType_RemainsBinary()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition { Type = "bytes" });

        Assert.Equal(typeof(byte[]), type);
        Assert.Empty(Assert.IsType<byte[]>(defaultValue));
    }

    [Fact]
    public void GeneratedStructuredType_UsesTypedPin()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition { Type = "dataframe" });

        Assert.Equal(typeof(DataframeRef), type);
        Assert.IsType<DataframeRef>(defaultValue);
    }

    [Theory]
    [InlineData("date", typeof(DateOnly))]
    [InlineData("datetime", typeof(DateTimeOffset))]
    [InlineData("dict", typeof(JsonObject))]
    [InlineData("record_type", typeof(JsonObject))]
    [InlineData("json", typeof(JsonRef))]
    [InlineData("image_size", typeof(NodeToolImageSize))]
    [InlineData("color", typeof(NodeToolColor))]
    [InlineData("dataframe", typeof(DataframeRef))]
    [InlineData("script", typeof(ScriptRef))]
    [InlineData("timeline", typeof(TimelineRef))]
    [InlineData("sketch", typeof(SketchRef))]
    public void EasyPortableType_UsesConcretePin(string token, Type expectedType)
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition { Type = token });

        Assert.Equal(expectedType, type);
        Assert.NotNull(defaultValue);
        Assert.False(VlTypeMapping.UsesObjectFallback(
            new NodeTypeDefinition { Type = token }));
    }

    [Theory]
    [InlineData("date", typeof(DateOnly))]
    [InlineData("datetime", typeof(DateTimeOffset))]
    [InlineData("dict", typeof(JsonObject))]
    public void PortableOptionalInputAndOutput_KeepConcretePin(
        string token,
        Type expectedType)
    {
        var metadata = new NodeTypeDefinition { Type = token, Optional = true };

        Assert.Equal(expectedType, VlTypeMapping.MapNodeInputType(metadata).Item1);
        Assert.Equal(expectedType, VlTypeMapping.MapNodeType(metadata).Item1);
    }

    [Theory]
    [InlineData("date", typeof(DateOnly))]
    [InlineData("datetime", typeof(DateTimeOffset))]
    [InlineData("dict", typeof(JsonObject))]
    public void PortableCollections_UseTypedSpreads(string token, Type elementType)
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "list",
            TypeArgs = [new NodeTypeDefinition { Type = token }]
        };
        var expected = typeof(Spread<>).MakeGenericType(elementType);

        Assert.Equal(expected, VlTypeMapping.MapNodeInputType(metadata).Item1);
        Assert.Equal(expected, VlTypeMapping.MapNodeType(metadata).Item1);
    }

    [Fact]
    public void NamedObject_ResolvesGeneratedTypeBeforeObjectFallback()
    {
        var metadata = new NodeTypeDefinition
        {
            Type = "object",
            TypeName = "CalendarEvent"
        };

        var (type, _) = VlTypeMapping.MapNodeType(metadata);

        Assert.Equal(typeof(Nodetool.Types.Core.CalendarEvent), type);
        Assert.False(VlTypeMapping.UsesObjectFallback(metadata));
    }

    [Fact]
    public void ProviderRecordAndCollection_UseCatalogTypedPins()
    {
        var scalar = new NodeTypeDefinition { Type = "lorainput" };
        var collection = new NodeTypeDefinition
        {
            Type = "list",
            TypeArgs = [scalar]
        };

        Assert.Equal(
            typeof(Nodetool.Types.Fal.LoRAInput),
            VlTypeMapping.MapNodeType(scalar).Item1);
        Assert.Equal(
            typeof(Spread<Nodetool.Types.Fal.LoRAInput>),
            VlTypeMapping.MapNodeType(collection).Item1);
        Assert.False(VlTypeMapping.UsesObjectFallback(scalar));
    }

    [Fact]
    public void PortableDateAndJsonOutputs_ConvertFromWireMaps()
    {
        var date = NodeBase.ConvertNodeToolValueToExpectedType(
            NodeToolValue.From(new Dictionary<string, object?>
            {
                ["type"] = "date",
                ["year"] = 2026,
                ["month"] = 8,
                ["day"] = 25
            }),
            typeof(DateOnly));
        var json = NodeBase.ConvertNodeToolValueToExpectedType(
            NodeToolValue.From(new Dictionary<string, object?>
            {
                ["answer"] = 42
            }),
            typeof(JsonObject));

        Assert.Equal(new DateOnly(2026, 8, 25), Assert.IsType<DateOnly>(date));
        Assert.Equal(42, Assert.IsType<JsonObject>(json)["answer"]?.GetValue<int>());
    }

    [Fact]
    public void UnknownStructuredType_UsesObjectFallback()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition { Type = "not_a_real_structured_type" });

        Assert.Equal(typeof(object), type);
        Assert.Null(defaultValue);
    }

    [Theory]
    [InlineData("image", typeof(ImageRef))]
    [InlineData("document", typeof(DocumentRef))]
    [InlineData("asset", typeof(GenericAssetRef))]
    [InlineData("folder", typeof(FolderRef))]
    [InlineData("model_ref", typeof(ModelRef))]
    [InlineData("model_3d", typeof(Model3DRef))]
    [InlineData("font", typeof(FontRef))]
    public void AssetReferenceTypes_UseTypedPins(string typeName, Type expectedType)
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition { Type = typeName });

        Assert.Equal(expectedType, type);
        Assert.IsType(expectedType, defaultValue);
    }

    [Theory]
    [InlineData("audio")]
    [InlineData("video")]
    public void CompletedMediaOutputs_UseNativeVlPath(string typeName)
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition { Type = typeName });

        Assert.Equal(typeof(VlPath), type);
        Assert.IsType<VlPath>(defaultValue);
    }

    [Theory]
    [InlineData("audio")]
    [InlineData("video")]
    [InlineData("document")]
    [InlineData("asset")]
    [InlineData("folder")]
    [InlineData("model_ref")]
    [InlineData("model_3d")]
    [InlineData("font")]
    public void FileBackedAssetInputs_UseNativeVlPath(string typeName)
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeInputType(
            new NodeTypeDefinition { Type = typeName });

        Assert.Equal(typeof(VlPath), type);
        Assert.IsType<VlPath>(defaultValue);
    }

    [Fact]
    public void ImageInput_UsesNativeSkiaImage()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeInputType(
            new NodeTypeDefinition { Type = "image" });

        Assert.Equal(typeof(SKImage), type);
        Assert.Null(defaultValue);
    }

    [Fact]
    public void ImageInputList_UsesNativeSkiaSpread()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeInputType(
            new NodeTypeDefinition
            {
                Type = "list",
                TypeArgs = [new NodeTypeDefinition { Type = "image" }]
            });

        Assert.Equal(typeof(Spread<SKImage>), type);
        Assert.Empty(Assert.IsType<Spread<SKImage>>(defaultValue));
    }

    [Fact]
    public async Task ToolNameInput_UsesStringsAndWrapsWireValues()
    {
        var toolName = new NodeTypeDefinition { Type = "tool_name" };
        var list = new NodeTypeDefinition
        {
            Type = "list",
            TypeArgs = [toolName]
        };

        Assert.Equal(typeof(string),
            VlTypeMapping.MapNodeInputType(toolName).Item1);
        Assert.Equal(typeof(Spread<string>),
            VlTypeMapping.MapNodeInputType(list).Item1);

        var wire = Assert.IsType<Dictionary<string, object?>>(
            await NodeBase.ConvertNodeInputValueAsync(
                "tools[0]",
                toolName,
                "read_file",
                useTemporaryAssetUploads: false,
                CancellationToken.None));
        Assert.Equal("tool_name", wire["type"]);
        Assert.Equal("read_file", wire["name"]);
    }

    [Fact]
    public async Task NativeSkiaInput_IsPreparedAsImageWireValue()
    {
        using var bitmap = new SKBitmap(2, 2);
        using var image = SKImage.FromBitmap(bitmap);

        var wire = Assert.IsType<Dictionary<string, object?>>(
            await NodeBase.ConvertNodeInputValueAsync(
                "image[0]",
                new NodeTypeDefinition { Type = "image" },
                image,
                useTemporaryAssetUploads: false,
                CancellationToken.None));

        Assert.Equal("image", wire["type"]);
        Assert.NotEmpty(Assert.IsType<byte[]>(wire["data"]));
    }

    [Fact]
    public void FileBackedAssetInputList_UsesNativeVlPathSpread()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeInputType(
            new NodeTypeDefinition
            {
                Type = "list",
                TypeArgs = [new NodeTypeDefinition { Type = "audio" }]
            });

        Assert.Equal(typeof(Spread<VlPath>), type);
        Assert.Empty(Assert.IsType<Spread<VlPath>>(defaultValue));
    }

    [Fact]
    public void AnyWithAudioRefTypeName_UsesTypedAudioPin()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition
            {
                Type = "any",
                TypeName = "AudioRef"
            });

        Assert.Equal(typeof(VlPath), type);
        Assert.IsType<VlPath>(defaultValue);
    }

    [Fact]
    public void NamespacedAssetTypeName_UsesTypedPin()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition
            {
                Type = "any",
                TypeName = "nodetool.types.AudioRef"
            });

        Assert.Equal(typeof(VlPath), type);
        Assert.IsType<VlPath>(defaultValue);
    }

    [Fact]
    public void ListTypeName_DoesNotOverrideCollectionShape()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition
            {
                Type = "list",
                TypeName = "VideoRef",
                TypeArgs = [new NodeTypeDefinition { Type = "video" }]
            });

        Assert.Equal(typeof(Spread<VlPath>), type);
        Assert.Empty(Assert.IsType<Spread<VlPath>>(defaultValue));
    }

    [Fact]
    public void AssetReferenceList_UsesTypedVlSpread()
    {
        var (type, defaultValue) = VlTypeMapping.MapNodeType(
            new NodeTypeDefinition
            {
                Type = "list",
                TypeArgs = [new NodeTypeDefinition { Type = "video" }]
            });

        Assert.Equal(typeof(Spread<VlPath>), type);
        Assert.Empty(Assert.IsType<Spread<VlPath>>(defaultValue));
    }
}
