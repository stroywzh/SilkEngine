using SilkEngine.Editor.Shaders;
using Xunit;

namespace SilkEngine.Rendering.Tests.Shaders;

public sealed class YotsubaShaderCompilerTests
{
    internal const string Source = """
        using YotsubaShader.GlslSyntax;
        using YotsubaShader.GlslSyntax.Resources;
        using YotsubaShader.GlslSyntax.Resources.Types;
        using YotsubaShader.GlslSyntax.Types;
        using YotsubaShader.Language;
        using static YotsubaShader.GlslSyntax.Methods.Intrinsic;

        public struct VertexInput
        {
            [location(0)] public vec3 Position;
            [location(1)] public vec2 Uv;
        }

        public struct VertexOutput
        {
            [gl_Position] public vec4 Position;
            [location(0)] public vec2 Uv;
        }

        public struct PixelInput
        {
            [location(0)] public vec2 Uv;
        }

        public struct CameraFrame
        {
            public mat4 ViewProjection;
        }

        public class ProbeShader
        {
            [uniform, layout(0, 0)]
            public CameraFrame Camera;

            [layout(0, 1)]
            public sampler2D MainTexture;

            [ShaderStage(Stage.Vertex)]
            public VertexOutput Vertex(VertexInput input)
            {
                VertexOutput output;
                output.Position = Camera.ViewProjection * new vec4(input.Position, 1f);
                output.Uv = input.Uv;
                return output;
            }

            [ShaderStage(Stage.Fragment)]
            [return: location(0)]
            public vec4 Fragment(PixelInput input)
            {
                return texture(MainTexture, input.Uv);
            }
        }
        """;

    [Fact]
    public void Compiles_glsl_and_spirv_artifacts_from_csharp_shader()
    {
        CompiledShader shader = YotsubaShaderCompiler.Compile(Source);

        Assert.Contains("ProbeShader", shader.ClassName);
        Assert.Contains("void main", shader.VertexGlsl);
        Assert.Contains("void main", shader.FragmentGlsl);
        Assert.True(shader.SpirV.Length >= 20);
        Assert.Equal(0x07230203u, BitConverter.ToUInt32(shader.SpirV, 0));
        Assert.Contains("OpEntryPoint", shader.SpirVAssembly);
        Assert.Equal("Vertex", shader.VertexEntry);
        Assert.Equal("Fragment", shader.FragmentEntry);
    }
}
