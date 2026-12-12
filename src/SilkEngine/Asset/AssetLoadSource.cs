namespace SilkEngine.Asset;

/// <summary>Everything a serializer needs to read one asset; the artifact path is absolute.</summary>
/// <remarks>The project path is the logical table path and is only used for diagnostics and render-side merging;
/// serializers read the artifact and never decode the path.</remarks>
internal readonly record struct AssetLoadSource(
    AssetGuid Guid,
    AssetTypeId Type,
    string ArtifactPath,
    string Header,
    string ProjectPath
);
