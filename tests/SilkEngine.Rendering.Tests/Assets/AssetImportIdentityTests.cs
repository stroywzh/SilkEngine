using System.Text.Json;
using SilkEngine.Editor.Asset;
using Xunit;

namespace SilkEngine.Rendering.Tests.Assets;

public sealed class AssetImportIdentityTests
{
    private const string ShaderJson =
        """{"vertexSource":"#version 330\nvoid main(){}","fragmentSource":"#version 330\nout vec4 FragColor; void main(){FragColor=vec4(1.0);}"}""";

    [Fact]
    public void Existing_unreadable_sidecar_fails_without_replacing_the_identity()
    {
        string root = CreateTempProject();
        try
        {
            string source = Path.Combine(root, "Assets", "Test.shader");
            File.WriteAllText(source, ShaderJson);
            var request = new AssetImportRequest
            {
                ProjectRoot = root,
                Mode = AssetImportMode.Strict,
            };

            AssetImportReport first = AssetEditor.Import(request);
            Assert.True(first.TableWritten);

            string sidecarPath = source + ".asset";
            ReadGuid(sidecarPath);
            const string corruptSidecar = "{ this is not a sidecar";
            File.WriteAllText(sidecarPath, corruptSidecar);

            AggregateException error = Assert.Throws<AggregateException>(
                () => AssetEditor.Import(request)
            );

            Assert.Contains(
                "identity",
                Assert.Single(error.InnerExceptions).Message,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.Equal(corruptSidecar, File.ReadAllText(sidecarPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Source_sidecar_keeps_guid_when_content_changes_and_library_is_rebuilt()
    {
        string root = CreateTempProject();
        try
        {
            string source = Path.Combine(root, "Assets", "Test.shader");
            string sidecarPath = source + ".asset";
            string libraryA = Path.Combine(root, "out-a");
            string libraryB = Path.Combine(root, "out-b");
            File.WriteAllText(source, ShaderJson);

            var firstRequest = new AssetImportRequest
            {
                ProjectRoot = root,
                LibraryRoot = libraryA,
                Mode = AssetImportMode.Strict,
            };
            AssetImportReport first = AssetEditor.Import(firstRequest);
            Assert.True(first.TableWritten);
            string guid = ReadGuid(sidecarPath);
            Assert.False(Directory.Exists(Path.Combine(root, "Library")));

            File.WriteAllText(
                source,
                ShaderJson.Replace("FragColor=vec4(1.0);", "FragColor=vec4(0.25);")
            );
            AssetImportReport second = AssetEditor.Import(firstRequest);
            Assert.Equal(1, second.Imported);
            Assert.Equal(guid, ReadGuid(sidecarPath));

            var rebuildRequest = new AssetImportRequest
            {
                ProjectRoot = root,
                LibraryRoot = libraryB,
                Mode = AssetImportMode.Strict,
            };
            AssetImportReport third = AssetEditor.Import(rebuildRequest);
            Assert.True(third.TableWritten);
            Assert.Equal(libraryB, third.LibraryPath);
            Assert.Equal(guid, ReadGuid(sidecarPath));
            Assert.True(File.Exists(Path.Combine(libraryB, "index.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTempProject()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            "SilkEngine.AssetIdentityTests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(Path.Combine(root, "Assets"));
        return root;
    }

    private static string ReadGuid(string sidecarPath)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(sidecarPath));
        return document.RootElement.GetProperty("guid").GetString()!;
    }
}
