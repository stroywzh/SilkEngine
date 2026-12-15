using System.IO;
using SilkEngine.Asset;
using SilkEngine.Infrastructure.IO;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Content-addressed store for imported payloads under the library's artifacts folder.</summary>
internal static class ArtifactStore
{
    /// <summary>Writes <paramref name="content"/> under its SHA-256 name; an existing artifact wins (dedup).</summary>
    public static ArtifactRef Write(AssetLibraryLayout layout, ReadOnlySpan<byte> content)
    {
        ArgumentNullException.ThrowIfNull(layout);

        string hash = ContentHash.Sha256(content);
        string target = layout.ArtifactPathFromRelative(RelativePath(hash));
        if (File.Exists(target))
            return new ArtifactRef { Hash = hash, Length = content.Length };

        AtomicFile.TryWriteNew(target, content);
        return new ArtifactRef { Hash = hash, Length = content.Length };
    }

    /// <summary>True when the artifact file named by <paramref name="artifact"/> exists.</summary>
    public static bool Exists(AssetLibraryLayout layout, ArtifactRef artifact)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(artifact);

        try
        {
            return File.Exists(layout.ArtifactPathFromRelative(RelativePath(artifact.Hash)));
        }
        catch (Exception error)
            when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Artifact path relative to the artifact store root, using <c>/</c> separators
    /// (<c>ab/cd/&lt;hex&gt;.bin</c>).</summary>
    /// <exception cref="InvalidDataException"><paramref name="hash"/> is not a SHA-256 digest.</exception>
    public static string RelativePath(string hash)
    {
        if (!ContentHash.TryGetHex(hash, out string hex))
            throw new InvalidDataException(
                $"Artifact hash '{hash}' must be a '{ContentHash.Prefix}' SHA-256 hex digest."
            );

        return $"{hex[..2]}/{hex[2..4]}/{hex}{AssetConstants.ArtifactExtensionName}";
    }
}
