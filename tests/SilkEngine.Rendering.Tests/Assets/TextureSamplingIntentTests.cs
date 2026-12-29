using System.Text.Json;
using System.Text.Json.Nodes;
using SilkEngine.Editor.Asset;
using Xunit;

namespace SilkEngine.Rendering.Tests.Assets;

public sealed class TextureSamplingIntentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Edited_data_texture_stays_linear(bool force)
    {
        string root = Directory.CreateTempSubdirectory("silk-texture-").FullName;
        try
        {
            string dir = Directory.CreateDirectory(Path.Combine(root, "Assets")).FullName;
            string png = Path.Combine(dir, "probe.png");
            File.WriteAllBytes(png, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNoaPj/HwAGggL/s75RMwAAAABJRU5ErkJggg=="));
            var request = new AssetImportRequest { ProjectRoot = root, Mode = AssetImportMode.Strict };
            Assert.True(AssetEditor.Import(request).TableWritten);
            string sidecar = png + ".asset";
            var doc = JsonNode.Parse(File.ReadAllText(sidecar))!.AsObject();
            string guid = doc["guid"]!.GetValue<string>();
            Assert.True(doc["importSettings"]!["srgb"]!.GetValue<bool>());
            doc["importSettings"]!.AsObject()["srgb"] = false;
            File.WriteAllText(sidecar, doc.ToJsonString());

            var again = new AssetImportRequest { ProjectRoot = root, Mode = AssetImportMode.Strict, Force = force };
            var imported = AssetEditor.Import(again);
            Assert.True(imported.TableWritten);
            using var table = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(imported.LibraryPath, "index.json")));
            var row = Assert.Single(table.RootElement.GetProperty("assets").EnumerateArray());
            using var header = JsonDocument.Parse(row.GetProperty("header").GetString()!);
            Assert.Equal("Linear", header.RootElement.GetProperty("colorSpace").GetString());
            Assert.Equal(guid, row.GetProperty("guid").GetString());
            Assert.Equal(0, AssetEditor.Import(request).Imported);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
