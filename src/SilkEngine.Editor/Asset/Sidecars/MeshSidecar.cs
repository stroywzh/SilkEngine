using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Importing;
using SilkEngine.Rendering;

namespace SilkEngine.Editor.Asset.Sidecars;

/// <summary>Mesh import record: identity, artifact reference and the vertex/index layout of the artifact.</summary>
internal sealed class MeshSidecar : IImportSidecar
{
    string IImportSidecar.AssetType => "mesh";

    public const int CurrentSchemaVersion = 1;
    public const string ObjImporterName = "obj";
    public const int CurrentImporterVersion = 1;

    private static readonly SidecarFileStore<MeshSidecar> s_store = new(Validate);

    /// <summary>Reader/writer for mesh sidecars.</summary>
    public static SidecarFileStore<MeshSidecar> Store => s_store;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string Source { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public string Guid { get; init; } = string.Empty;
    public string Importer { get; init; } = ObjImporterName;
    public int ImporterVersion { get; init; } = CurrentImporterVersion;
    public ArtifactRef? Artifact { get; init; }
    public int VertexCount { get; init; }
    public int IndexCount { get; init; }
    public int VertexStride { get; init; }
    public IndexFormat IndexFormat { get; init; }
    public int VertexBytes { get; init; }
    public int IndexBytes { get; init; }

    /// <summary>Mesh content derived from the import record.</summary>
    internal MeshData ToData() =>
        new()
        {
            VertexCount = VertexCount,
            IndexCount = IndexCount,
            VertexStride = VertexStride,
            VertexBytes = VertexBytes,
            IndexBytes = IndexBytes,
            IndexFormat = IndexFormat,
        };

    public override string ToString()
    {
        string artifact =
            Artifact is { } value ? $"{Shorten(value.Hash)}({value.Length} B)" : "none";

        return $"[mesh] Info: \n -Source='{Source}' \n -Vertices={VertexCount} \n -Indices={IndexCount} \n -Stride={VertexStride} \n -IndexFormat={IndexFormat}"
            + $"\n -Guid={Guid} \n -Artifact={artifact} \n -Importer={Importer}/ver:{ImporterVersion} "
            + $"\n -schema={SchemaVersion} \n -SourceHash={Shorten(SourceHash)}";
    }

    private static string Shorten(string value) =>
        value.Length <= 12 ? value : value[..12] + "…";

    private static void Validate(MeshSidecar sidecar, string sidecarPath)
    {
        if (sidecar.SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException(
                $"Unsupported schemaVersion {sidecar.SchemaVersion} in '{sidecarPath}' (expected {CurrentSchemaVersion})."
            );

        if (string.IsNullOrWhiteSpace(sidecar.Source))
            throw new InvalidDataException($"Missing source in mesh sidecar '{sidecarPath}'.");

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
            throw new InvalidDataException($"Missing or invalid guid in mesh sidecar '{sidecarPath}'.");

        if (sidecar.Artifact is null)
            throw new InvalidDataException($"Missing artifact in mesh sidecar '{sidecarPath}'.");

        if (sidecar.VertexCount <= 0 || sidecar.IndexCount <= 0 || sidecar.VertexStride <= 0)
            throw new InvalidDataException(
                $"Invalid vertex/index counts or stride in mesh sidecar '{sidecarPath}'."
            );

        if (sidecar.IndexFormat is not (IndexFormat.UInt16 or IndexFormat.UInt32))
            throw new InvalidDataException(
                $"Unsupported index format '{sidecar.IndexFormat}' in mesh sidecar '{sidecarPath}'."
            );

        long expectedVertexBytes = (long)sidecar.VertexCount * sidecar.VertexStride;
        if (sidecar.VertexBytes != expectedVertexBytes)
            throw new InvalidDataException(
                $"Vertex bytes mismatch in mesh sidecar '{sidecarPath}'."
            );

        long expectedIndexBytes =
            (long)sidecar.IndexCount
            * (sidecar.IndexFormat == IndexFormat.UInt16 ? sizeof(ushort) : sizeof(uint));
        if (sidecar.IndexBytes != expectedIndexBytes)
            throw new InvalidDataException(
                $"Index bytes mismatch in mesh sidecar '{sidecarPath}'."
            );
    }
}
