using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Shader;

/// <summary>Imports two-stage shader documents into the project's artifact store and sidecar.</summary>
/// <remarks>The editor validates the document structure only; device compilation belongs to the render side and is
/// never attempted here.</remarks>
internal static class ShaderImporter
{
    /// <summary>Importer version.</summary>
    public const int ImporterVersion = ShaderSidecar.CurrentImporterVersion;

    /// <summary>Imports the shader source; <paramref name="force"/> skips the up-to-date check.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(layout);

        AssetImportPipeline<ShaderSidecar> import = AssetImportPipeline<ShaderSidecar>.Begin(
            sourcePath,
            "shader",
            layout,
            ShaderSidecar.Store
        );

        if (
            !force
            && import.Existing is { } existing
            && import.IsCurrent(
                existing,
                ShaderSidecar.CurrentSchemaVersion,
                ShaderSidecar.ShaderImporterName,
                ShaderSidecar.CurrentImporterVersion
            )
        )
        {
            return import.Current(existing);
        }

        ShaderData data;
        try
        {
            data = JsonCodec.Decode<ShaderData>(
                File.ReadAllBytes(import.FullSourcePath),
                import.FullSourcePath
            );
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException(
                $"Shader source '{import.FullSourcePath}' is invalid: {error.Message}",
                error
            );
        }

        Validate(data, import.FullSourcePath);

        byte[] artifactBytes = JsonCodec.Encode(data, humanReadable: false);
        return import.Commit(
            artifactBytes,
            (guid, artifact) =>
                new ShaderSidecar
                {
                    Source = import.SourceName,
                    SourceHash = import.SourceHash,
                    Guid = guid,
                    Artifact = artifact,
                }
        );
    }

    internal static void Validate(ShaderData data, string sourcePath)
    {
        if (
            string.IsNullOrWhiteSpace(data.VertexSource)
            || string.IsNullOrWhiteSpace(data.FragmentSource)
        )
        {
            throw new InvalidDataException(
                $"Shader '{sourcePath}' must declare a vertex and a fragment stage."
            );
        }
    }
}
