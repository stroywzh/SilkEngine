using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using YotsubaShader.Compiler.Library;
using YotsubaShader.Extensions;
using YotsubaShader.GlslSyntax.Resources.Types;
using YotsubaShader.GlslSyntax.Types;
using YotsubaShader.IR.Intermediate;
using YotsubaShader.Language;
using IntermediateStage = YotsubaShader.IR.Intermediate.Stage;

namespace SilkEngine.Editor.Shaders;

//TODO: 这个东西不确定要不要提升到程序集内，也许可以考虑，ShaderData作为持久化，加载后成为Compiled作为运行时数据？
/// <summary>Device artifacts produced from one C# shader class.</summary>
public sealed record CompiledShader(
    string ClassName,
    string VertexGlsl,
    string FragmentGlsl,
    byte[] SpirV,
    string SpirVAssembly,
    string VertexEntry,
    string FragmentEntry
);

/// <summary>Compiles C# shader source with YotsubaShader into OpenGL and Vulkan artifacts.</summary>
public static class YotsubaShaderCompiler
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
    {
        string platform =
            (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("Trusted platform assemblies are unavailable.");
        var paths = platform.Split(Path.PathSeparator).ToList();
        paths.Add(typeof(ShaderStageAttribute).Assembly.Location);
        paths.Add(typeof(vec4).Assembly.Location);
        paths.Add(typeof(sampler2D).Assembly.Location);
        return paths
            .Where(static path => !string.IsNullOrEmpty(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static path => MetadataReference.CreateFromFile(path))
            .ToArray();
    });

    /// <summary>Compiles one shader class; throws <see cref="InvalidDataException"/> when source or shader is invalid.</summary>
    public static CompiledShader Compile(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "SilkEngine.ShaderProbe",
            [CSharpSyntaxTree.ParseText(source)],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        Diagnostic[] errors = compilation
            .GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        if (errors.Length > 0)
            throw new InvalidDataException(
                "Shader C# compilation failed: " + string.Join(" | ", errors.Select(static d => d.ToString()))
            );

        List<CompiledCode> shaders = CSharpToSpirvCompiler.Compile(compilation);
        if (shaders.Count != 1)
            throw new InvalidDataException(
                $"Expected one shader class in the source, found {shaders.Count}."
            );

        CompiledCode shader = shaders[0];
        string vertexEntry = shader.Reflection.IntermediateLanguage.Functions
            .First(static function => function.Stage == IntermediateStage.Vertex)
            .HumanName;
        string fragmentEntry = shader.Reflection.IntermediateLanguage.Functions
            .First(static function => function.Stage == IntermediateStage.Fragment)
            .HumanName;
        return new CompiledShader(
            shader.CSharpFullClassName,
            shader.ToGlsl(IntermediateStage.Vertex, 330),
            shader.ToGlsl(IntermediateStage.Fragment, 330),
            shader.SpirV.ToArray(),
            shader.SpirVAs,
            vertexEntry,
            fragmentEntry
        );
    }
}
