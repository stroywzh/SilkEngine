using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Abstractions;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Editor.Shaders;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Shader;

/// <summary>Imports a C# shader source into GLSL, SPIR-V and layout metadata stored in the Library.</summary>
internal static class YotsubaShaderImporter
{
    public const string ImporterName = "yotsuba";
    public const int ImporterVersion = 1;
    public const string Extension = ".yshader";
    public const string CompilerVersion = "YotsubaShader.Compiler.Library 1.1.4";

    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(layout);

        AssetImportPipeline<ShaderSidecar> import = AssetImportPipeline<ShaderSidecar>.Begin(
            sourcePath,
            Extension,
            layout,
            ShaderSidecar.Store
        );
        if (
            !force
            && import.Existing is { } existing
            && import.IsCurrent(
                existing,
                ShaderSidecar.CurrentSchemaVersion,
                ImporterName,
                ImporterVersion
            )
        )
            return import.Current(existing);

        CompiledShader compiled;
        try
        {
            compiled = YotsubaShaderCompiler.Compile(File.ReadAllText(import.FullSourcePath));
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            throw new InvalidDataException(
                $"Yotsuba shader source '{import.FullSourcePath}' is invalid: {error.Message}",
                error
            );
        }

        string fingerprint = ContentHash.Sha256(
            Encoding.UTF8.GetBytes(
                compiled.VertexGlsl + "\n" + compiled.FragmentGlsl + "\n" + compiled.SpirVAssembly
            )
        );
        var data = new ShaderData
        {
            VertexSource = compiled.VertexGlsl,
            FragmentSource = compiled.FragmentGlsl,
            VulkanSpirV = compiled.SpirV,
            VertexEntry = compiled.VertexEntry,
            FragmentEntry = compiled.FragmentEntry,
            LayoutId = "yotsuba.mesh.pos3n3uv2.v1",
            ArtifactFingerprint = fingerprint,
            CompilerVersion = CompilerVersion,
        };
        ShaderImporter.Validate(data, import.FullSourcePath);

        byte[] artifactBytes = JsonCodec.Encode(data, humanReadable: false);
        return import.Commit(
            artifactBytes,
            (guid, artifact) =>
                new ShaderSidecar
                {
                    Source = import.SourceName,
                    SourceHash = import.SourceHash,
                    Guid = guid,
                    Importer = ImporterName,
                    ImporterVersion = ImporterVersion,
                    Artifact = artifact,
                }
        );
    }
}

internal sealed class YotsubaShaderAssetImporter : IAssetImporter
{
    public string Extension => YotsubaShaderImporter.Extension;

    public AssetReferenceKind ReferenceKind => AssetReferenceKind.Shader;

    public int ImportPriority => 0;

    public string ReadSidecarGuid(string sidecarPath) =>
        ShaderSidecar.Store.Read(sidecarPath).Guid;

    public AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        YotsubaShaderImporter.Import(sourcePath, layout, force);

    public bool TryCreateEntry(
        ProjectLayout layout,
        string sourcePath,
        out AssetTableEntryData entry
    )
    {
        entry = null!;
        string sidecarPath = SidecarPath.ForSource(sourcePath);
        if (!File.Exists(sidecarPath))
            return false;

        ShaderSidecar sidecar;
        try
        {
            sidecar = ShaderSidecar.Store.Read(sidecarPath);
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': {error.Message}");
            return false;
        }
        if (sidecar.Artifact is not { } artifact)
            return false;
        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
            return false;
        if (!ImportedArtifact.TryVerifyFile(layout, artifact, sidecarPath, "shader", out string artifactPath))
            return false;

        try
        {
            ShaderData data = JsonCodec.Decode<ShaderData>(
                File.ReadAllBytes(artifactPath),
                sidecarPath
            );
            ShaderImporter.Validate(data, sidecarPath);
            if (data.VulkanSpirV.Length < 20 || data.VulkanSpirV[0] != 0x03 || data.VulkanSpirV[1] != 0x02 || data.VulkanSpirV[2] != 0x23 || data.VulkanSpirV[3] != 0x07)
                throw new InvalidDataException("Vulkan SPIR-V artifact is missing or invalid.");
        }
        catch (Exception error)
            when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Skipping shader sidecar '{sidecarPath}': {error.Message}");
            return false;
        }

        entry = new AssetTableEntryData
        {
            Guid = guid.ToString(),
            Type = AssetTypeIds.Shader.Value,
            Path = AssetPaths.ToProjectRelative(layout.ProjectRoot, sourcePath),
            Artifact = ArtifactStore.RelativePath(artifact.Hash),
            Length = artifact.Length,
            Header = string.Empty,
        };
        return true;
    }
}
