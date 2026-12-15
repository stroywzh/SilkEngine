using System.IO;
using SilkEngine.Infrastructure.IO;

namespace SilkEngine.Asset;

/// <summary>Folder layout of one asset library: the table and the content-addressed artifact store.</summary>
internal sealed class AssetLibraryLayout
{
    private AssetLibraryLayout(string libraryRoot)
    {
        LibraryRoot = libraryRoot;
        TablePath = Path.Combine(libraryRoot, AssetConstants.CatalogFileName);
        ArtifactsRoot = Path.Combine(libraryRoot, AssetConstants.ArtifactsFolderName);
    }

    /// <summary>Absolute Library root.</summary>
    public string LibraryRoot { get; }

    /// <summary>Absolute path of the asset table.</summary>
    public string TablePath { get; }

    /// <summary>Absolute root of the content-addressed artifact store.</summary>
    public string ArtifactsRoot { get; }

    /// <summary>Creates the layout for <paramref name="libraryRoot"/>; the root is made absolute.</summary>
    public static AssetLibraryLayout Create(string libraryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryRoot);
        return new AssetLibraryLayout(Path.GetFullPath(libraryRoot));
    }

    /// <summary>Absolute artifact path for an artifact-store-relative path (<c>ab/cd/&lt;hex&gt;.bin</c>, relative to
    /// <see cref="ArtifactsRoot"/>).</summary>
    /// <exception cref="InvalidDataException">The path is missing or escapes the artifact store.</exception>
    public string ArtifactPathFromRelative(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            throw new InvalidDataException("Artifact path is missing.");

        string root = Path.GetFullPath(ArtifactsRoot);
        string normalized = relative.Replace('/', Path.DirectorySeparatorChar);
        string full = Path.GetFullPath(Path.Combine(root, normalized));

        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, PathUtil.Comparison))
            throw new InvalidDataException(
                $"Artifact path '{relative}' escapes the artifact store '{root}'."
            );

        return full;
    }
}
