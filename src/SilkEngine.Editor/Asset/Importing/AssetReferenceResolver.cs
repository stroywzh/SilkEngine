using System.IO;
using SilkEngine.Asset;
using SilkEngine.Editor.Asset.Abstractions;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Asset kind a resolved project-relative reference points at.</summary>
internal enum AssetReferenceKind
{
    Texture,
    Mesh,
    Shader,
    Material,
    Scene,
    Prefab,
}

/// <summary>A project-relative asset source path resolved to the persistent identity of its sidecar.</summary>
internal readonly record struct ResolvedAssetReference(
    string LogicalPath,
    AssetGuid Guid,
    AssetReferenceKind Kind
);

/// <summary>Resolves project-relative asset paths to their sidecar identities during import.</summary>
/// <remarks>Resolution reads the target source and its sidecar only, so it is independent of the order in which
/// the editor happens to enumerate sources. A missing source or unreadable sidecar is a source-asset failure and is
/// reported before any identity can be written into an artifact.</remarks>
internal static class AssetReferenceResolver
{
    /// <summary>Resolves <paramref name="logicalPath"/> to its sidecar identity.</summary>
    /// <param name="layout">Project layout that locates the source and sidecar.</param>
    /// <param name="logicalPath">Project-relative source path, for example <c>Assets/Cube.obj</c>.</param>
    /// <param name="expected">Required asset kind; omitted to accept any supported source kind.</param>
    /// <exception cref="InvalidDataException">The path is invalid, the source/sidecar is missing or unreadable, or
    /// the target is not of <paramref name="expected"/>.</exception>
    public static ResolvedAssetReference Resolve(
        ProjectLayout layout,
        string logicalPath,
        AssetReferenceKind? expected = null
    )
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);

        if (!AssetPaths.TryNormalizeLogical(logicalPath, out string normalized))
            throw new InvalidDataException(
                $"Asset reference '{logicalPath}' must be a project-relative logical path."
            );

        string fullSourcePath = Path.GetFullPath(
            Path.Combine(layout.ProjectRoot, normalized.Replace('/', Path.DirectorySeparatorChar))
        );
        string assetsPrefix =
            layout.AssetsRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullSourcePath.StartsWith(assetsPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                $"Asset reference '{logicalPath}' must resolve under '{layout.AssetsRoot}'."
            );

        if (!File.Exists(fullSourcePath))
            throw new InvalidDataException(
                $"Referenced asset source '{logicalPath}' is missing under '{layout.ProjectRoot}'."
            );

        string sidecarPath = SidecarPath.ForSource(fullSourcePath);
        if (!File.Exists(sidecarPath))
            throw new InvalidDataException(
                $"Referenced asset '{logicalPath}' has not been imported yet (no sidecar); its own import may have failed."
            );

        string extension = Path.GetExtension(fullSourcePath);
        if (!AssetImporterRegistry.TryGet(extension, out IAssetImporter importer))
        {
            // Direct importer use (tools/tests) may not have registered the built-ins yet.
            AssetImporterRegistry.RegisterDefaults();
            if (!AssetImporterRegistry.TryGet(extension, out importer))
                throw new InvalidDataException(
                    $"Asset reference '{logicalPath}' has unsupported source extension '{extension.ToLowerInvariant()}'."
                );
        }

        ResolvedAssetReference resolved;
        try
        {
            resolved = From(
                logicalPath,
                importer.ReadSidecarGuid(sidecarPath),
                importer.ReferenceKind
            );
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            throw new InvalidDataException(
                $"Referenced asset '{logicalPath}' has an unreadable sidecar: {error.Message}",
                error
            );
        }

        if (expected is { } kind && kind != resolved.Kind)
            throw new InvalidDataException(
                $"Asset reference '{logicalPath}' is a {resolved.Kind} asset, expected {kind}."
            );

        return resolved with { LogicalPath = normalized };
    }

    private static ResolvedAssetReference From(
        string logicalPath,
        string guidText,
        AssetReferenceKind kind
    )
    {
        if (!AssetGuid.TryParse(guidText, out AssetGuid guid) || !guid.IsValid)
            throw new InvalidDataException(
                $"Referenced asset '{logicalPath}' has a missing or invalid guid in its sidecar."
            );

        return new ResolvedAssetReference(logicalPath, guid, kind);
    }
}
