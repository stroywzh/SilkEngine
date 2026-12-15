using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;
using SilkEngine.Asset.Payload;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime texture serializer: header plus content-addressed artifact, no sidecar or source read.</summary>
internal sealed class TextureSerializer : AssetSerializerBase<TextureData, Texture>
{
    public override AssetTypeId Type => AssetTypeIds.Texture;

    protected override TextureData LoadData(in AssetLoadSource source) =>
        DecodeHeader<TextureData>(in source);

    protected override IAssetPayload CreatePayload(TextureData data, in AssetLoadSource source)
    {
        int expected = data.ExpectedPayloadBytes;
        byte[] pixels = ReadArtifactPayload(in source, data, expected);
        return new TexturePayload(pixels, expected);
    }

    protected override Texture CreateAsset(AssetHandle handle, TextureData data) =>
        new(handle, data);

    protected override string DescribePayloadSizeMismatch(
        TextureData data,
        int expectedBytes,
        long actualBytes
    ) => $"expected {expectedBytes} (RGBA32 {data.Width}x{data.Height}).";
}
