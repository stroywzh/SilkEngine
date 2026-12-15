using System.IO;
using SilkEngine.Asset;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Sidecars;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Common identity fields every importer sidecar carries.</summary>
internal interface IImportSidecar
{
    int SchemaVersion { get; }
    string AssetType { get; }
    string Source { get; }
    string SourceHash { get; }
    string Guid { get; }
    string Importer { get; }
    int ImporterVersion { get; }
    ArtifactRef? Artifact { get; }
}

/// <summary>One shared import run for a source and its sidecar.</summary>
/// <remarks>
/// The run owns the common import flow: previous-sidecar reading and corruption warning, the shared
/// currency rules, GUID preservation and writing the artifact before the sidecar. Each importer only
/// contributes its source parsing and the content-specific currency conditions.
/// </remarks>
internal sealed class AssetImportPipeline<TSidecar>
    where TSidecar : class, IImportSidecar
{
    private readonly ProjectLayout _layout;
    private readonly SidecarFileStore<TSidecar> _store;

    private AssetImportPipeline(
        ProjectLayout layout,
        SidecarFileStore<TSidecar> store,
        string fullSourcePath,
        string sourceName,
        string sourceHash,
        string sidecarPath,
        TSidecar? existing,
        string? sidecarWarning
    )
    {
        _layout = layout;
        _store = store;
        FullSourcePath = fullSourcePath;
        SourceName = sourceName;
        SourceHash = sourceHash;
        SidecarFilePath = sidecarPath;
        Existing = existing;
        SidecarWarning = sidecarWarning;
    }

    /// <summary>Absolute source path of this run.</summary>
    public string FullSourcePath { get; }

    /// <summary>File name of the source used in sidecar records.</summary>
    public string SourceName { get; }

    /// <summary>SHA-256 digest of the source bytes.</summary>
    public string SourceHash { get; }

    /// <summary>Absolute sidecar path for this source.</summary>
    public string SidecarFilePath { get; }

    /// <summary>Previous sidecar, or <c>null</c> when it is missing or unreadable.</summary>
    public TSidecar? Existing { get; }

    /// <summary>Warning describing a corrupt previous sidecar that was discarded; otherwise <c>null</c>.</summary>
    public string? SidecarWarning { get; }

    /// <summary>Starts an import run for <paramref name="sourcePath"/> and reads its previous sidecar.</summary>
    /// <param name="sourcePath">Absolute or project-relative source path.</param>
    /// <param name="sourceKind">Human-readable source kind used in the missing-file error.</param>
    /// <param name="layout">Project layout that locates the source, sidecar and artifact store.</param>
    /// <param name="store">Sidecar reader/writer for the asset type.</param>
    /// <exception cref="FileNotFoundException">The source does not exist.</exception>
    public static AssetImportPipeline<TSidecar> Begin(
        string sourcePath,
        string sourceKind,
        ProjectLayout layout,
        SidecarFileStore<TSidecar> store
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKind);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(store);

        string fullSourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSourcePath))
            throw new FileNotFoundException(
                $"Source {sourceKind} not found: '{sourcePath}'.",
                fullSourcePath
            );

        string sourceName = Path.GetFileName(fullSourcePath);
        string sourceHash = ContentHash.Sha256(fullSourcePath);
        string sidecarPath = SidecarPath.ForSource(fullSourcePath);

        TSidecar? existing = ReadExisting(store, sidecarPath, out string? sidecarWarning);
        return new AssetImportPipeline<TSidecar>(
            layout,
            store,
            fullSourcePath,
            sourceName,
            sourceHash,
            sidecarPath,
            existing,
            sidecarWarning
        );
    }

    /// <summary>True when the previous sidecar is current apart from the importer-specific content conditions.</summary>
    /// <param name="existing">Previous sidecar to test.</param>
    /// <param name="schemaVersion">Schema version required for a current sidecar.</param>
    /// <param name="importerName">Importer name recorded for this source kind.</param>
    /// <param name="importerVersion">Importer version required for a current sidecar.</param>
    public bool IsCurrent(
        TSidecar existing,
        int schemaVersion,
        string importerName,
        int importerVersion
    )
    {
        ArgumentNullException.ThrowIfNull(existing);

        return existing.SchemaVersion == schemaVersion
            && existing.Artifact is { } artifact
            && ArtifactStore.Exists(_layout.Library, artifact)
            && AssetGuid.TryParse(existing.Guid, out AssetGuid guid)
            && guid.IsValid
            && string.Equals(existing.Importer, importerName, StringComparison.Ordinal)
            && existing.ImporterVersion == importerVersion
            && string.Equals(existing.Source, SourceName, StringComparison.Ordinal)
            && string.Equals(existing.SourceHash, SourceHash, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Result for a source whose current sidecar and artifact are reused without rewriting.</summary>
    /// <param name="existing">Current sidecar.</param>
    public AssetImportResult Current(TSidecar existing)
    {
        ArgumentNullException.ThrowIfNull(existing);

        return new AssetImportResult(
            FullSourcePath,
            SidecarFilePath,
            existing.AssetType,
            existing.ToString() ?? string.Empty,
            Changed: false
        );
    }

    /// <summary>True when both reference maps hold the same paths mapped to the same identities.</summary>
    public bool ReferencesMatch(
        Dictionary<string, string>? existing,
        Dictionary<string, string> current
    )
    {
        if (existing is null || existing.Count != current.Count)
            return false;

        foreach (KeyValuePair<string, string> pair in current)
        {
            if (
                !existing.TryGetValue(pair.Key, out string? guid)
                || !string.Equals(guid, pair.Value, StringComparison.Ordinal)
            )
                return false;
        }

        return true;
    }

    /// <summary>Writes the artifact, then the sidecar built from the preserved or fresh GUID and the result.</summary>
    /// <param name="artifactBytes">Payload to store; written before the sidecar so it never points at missing bytes.</param>
    /// <param name="createSidecar">Builds the sidecar from the identity and the written artifact reference.</param>
    public AssetImportResult Commit(
        ReadOnlySpan<byte> artifactBytes,
        Func<string, ArtifactRef, TSidecar> createSidecar
    )
    {
        ArgumentNullException.ThrowIfNull(createSidecar);

        // Order: materialize the artifact before writing the sidecar, so the sidecar never points at missing bytes.
        ArtifactRef artifact = ArtifactStore.Write(_layout.Library, artifactBytes);
        TSidecar sidecar = createSidecar(ResolveGuid(), artifact);
        _store.Write(SidecarFilePath, sidecar);

        return new AssetImportResult(
            FullSourcePath,
            SidecarFilePath,
            sidecar.AssetType,
            sidecar.ToString() ?? string.Empty,
            Changed: true,
            Warnings: SidecarWarning is null ? null : [SidecarWarning]
        );
    }

    // A missing or corrupt sidecar both mean "reimport": that is the importer's policy, not reader tolerance.
    private static TSidecar? ReadExisting(
        SidecarFileStore<TSidecar> store,
        string sidecarPath,
        out string? warning
    )
    {
        warning = null;
        if (!File.Exists(sidecarPath))
            return null;

        try
        {
            return store.Read(sidecarPath);
        }
        catch (InvalidDataException error)
        {
            warning = $"existing sidecar was unreadable and is rebuilt ({error.Message})";
            return null;
        }
    }

    // A GUID is generated only when no usable one exists: reimports, setting changes and importer upgrades
    // must keep the identity.
    private string ResolveGuid() =>
        Existing is not null
        && AssetGuid.TryParse(Existing.Guid, out AssetGuid existingGuid)
        && existingGuid.IsValid
            ? existingGuid.ToString()
            : AssetGuidFactory.NewText();
}
