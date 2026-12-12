namespace SilkEngine.Asset.Abstractions;

/// <summary>Asset serializer: turns one resolved table record into decoded content.</summary>
/// <remarks>Called on a thread-pool thread, so implementations must not touch the asset store, <c>Assets</c> or
/// any shared mutable state. Serializers only read the resolved source they are given.</remarks>
internal interface IAssetSerializer
{
    /// <summary>Asset type id this serializer handles, as stored in the asset table.</summary>
    AssetTypeId Type { get; }

    /// <summary>Asset type the serializer produces; the engine checks it against the requested type.</summary>
    Type AssetClrType { get; }

    /// <summary>Decodes the resolved source into an unbound asset plus its CPU payload.</summary>
    /// <exception cref="AssetLoadException">The artifact is missing or cannot be deserialized.</exception>
    AssetDraft Deserialize(in AssetLoadSource source);
}
