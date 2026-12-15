using System.IO;
using SilkEngine.Asset;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Shared artifact-file checks for table entry creation.</summary>
internal static class ImportedArtifact
{
    /// <summary>Resolves the artifact file and verifies that it exists with the recorded length.</summary>
    /// <param name="layout">Project layout that locates the artifact store.</param>
    /// <param name="artifact">Artifact reference recorded in the sidecar.</param>
    /// <param name="sidecarPath">Sidecar path used in skip warnings.</param>
    /// <param name="kind">Asset kind used in the missing-artifact warning, for example <c>texture</c>.</param>
    /// <param name="artifactPath">Absolute artifact path when the check succeeds; otherwise empty.</param>
    /// <returns><c>true</c> when the file exists and its length matches the recorded length.</returns>
    public static bool TryVerifyFile(
        ProjectLayout layout,
        ArtifactRef artifact,
        string sidecarPath,
        string kind,
        out string artifactPath
    )
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        artifactPath = string.Empty;
        try
        {
            artifactPath = layout.Library.ArtifactPathFromRelative(
                ArtifactStore.RelativePath(artifact.Hash)
            );
            var info = new FileInfo(artifactPath);
            if (!info.Exists)
            {
                Log.Warning($"Skipping sidecar '{sidecarPath}': {kind} artifact is missing.");
                return false;
            }

            if (info.Length != artifact.Length)
            {
                Log.Warning(
                    $"Skipping sidecar '{sidecarPath}': artifact has {info.Length} bytes, "
                        + $"expected {artifact.Length}."
                );
                return false;
            }

            return true;
        }
        catch (Exception error)
            when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': {error.Message}");
            return false;
        }
    }
}
