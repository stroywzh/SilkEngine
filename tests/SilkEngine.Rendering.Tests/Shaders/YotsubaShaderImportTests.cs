using System.Text.Json;
using System.Text.Json.Nodes;
using SilkEngine.Editor.Asset;
using Xunit;

namespace SilkEngine.Rendering.Tests.Shaders;

public sealed class YotsubaShaderImportTests
{
    [Fact]
    public void Editor_writes_glsl_spirv_and_layout_to_library()
    {
        string root = Directory.CreateTempSubdirectory("silk-yshader-").FullName;
        try
        {
            string assets = Directory.CreateDirectory(Path.Combine(root, "Assets")).FullName;
            string source = Path.Combine(assets, "Probe.yshader");
            File.WriteAllText(source, YotsubaShaderCompilerTests.Source);

            var request = new AssetImportRequest
            {
                ProjectRoot = root,
                Mode = AssetImportMode.Strict,
            };
            AssetImportReport first = AssetEditor.Import(request);
            Assert.True(first.TableWritten);
            string sidecar = source + ".asset";
            JsonNode sidecarJson = JsonNode.Parse(File.ReadAllText(sidecar))!;
            string guid = sidecarJson["guid"]!.GetValue<string>();
            Assert.Equal("yotsuba", sidecarJson["importer"]!.GetValue<string>());

            using JsonDocument table = JsonDocument.Parse(
                File.ReadAllBytes(Path.Combine(first.LibraryPath, "index.json"))
            );
            JsonElement row = Assert.Single(table.RootElement.GetProperty("assets").EnumerateArray());
            string artifactRelative = row.GetProperty("artifact").GetString()!.Replace('/', Path.DirectorySeparatorChar);
            string artifactPath = Path.Combine(first.LibraryPath, "artifacts", artifactRelative);
            JsonNode artifact = JsonNode.Parse(File.ReadAllBytes(artifactPath))!;
            Assert.Contains("void main", artifact["vertexSource"]!.GetValue<string>());
            Assert.Contains("void main", artifact["fragmentSource"]!.GetValue<string>());
            Assert.Equal("yotsuba.mesh.pos3n3uv2.v1", artifact["layoutId"]!.GetValue<string>());
            Assert.NotEmpty(artifact["artifactFingerprint"]!.GetValue<string>());
            byte[] spirv = Convert.FromBase64String(artifact["vulkanSpirV"]!.GetValue<string>());
            Assert.Equal(0x07230203u, BitConverter.ToUInt32(spirv, 0));

            AssetImportReport second = AssetEditor.Import(request);
            Assert.Equal(0, second.Imported);
            AssetImportReport forced = AssetEditor.Import(
                new AssetImportRequest
                {
                    ProjectRoot = root,
                    Mode = AssetImportMode.Strict,
                    Force = true,
                }
            );
            Assert.Equal(1, forced.Imported);
            Assert.Equal(guid, JsonNode.Parse(File.ReadAllText(sidecar))!["guid"]!.GetValue<string>());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
