using SilkEngine.Editor.Asset;
using Xunit;

namespace SilkEngine.Rendering.Tests.Assets;

public sealed class MeshNormalImportTests
{
    [Theory]
    [InlineData("0 0 0")]
    [InlineData("NaN 0 1")]
    public void Invalid_explicit_normal_fails_at_source(string normal)
    {
        string root = Directory.CreateTempSubdirectory("silk-obj-").FullName;
        try
        {
            string dir = Directory.CreateDirectory(Path.Combine(root, "Assets")).FullName;
            File.WriteAllText(Path.Combine(dir, "bad.obj"),
                $"v 0 0 0\nv 1 0 0\nv 0 1 0\nvn {normal}\nf 1//1 2//1 3//1\n");
            var req = new AssetImportRequest { ProjectRoot = root, Mode = AssetImportMode.Strict };
            var ex = Assert.Throws<AggregateException>(() => AssetEditor.Import(req));
            var cause = Assert.IsType<InvalidDataException>(Assert.Single(ex.InnerExceptions));
            Assert.Contains("bad.obj", cause.Message);
            Assert.Contains("line 4", cause.Message);
            Assert.Contains("normal", cause.Message);
            Assert.False(File.Exists(Path.Combine(root, "Library", "index.json")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
