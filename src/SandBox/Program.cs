using SandBox;
using System.Text.Json;
using SilkEngine;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset;
using SilkEngine.Editor.Shaders;
using SilkEngine.Rendering;
using SilkEngine.Rendering.BuiltIn;
using SilkEngine.Rendering.Vulkan;

// Console and log4net sinks come first: everything below depends on a usable console and file log.
ConsoleSetup.Initialize();

ulong frames = ParseFrames(args);
SandBoxMode mode = ParseMode(args);
bool clearProbe = Array.IndexOf(args, "--clear-probe") >= 0;
bool triangleProbe = Array.IndexOf(args, "--triangle-probe") >= 0;
bool texturedTriangleProbe = Array.IndexOf(args, "--textured-triangle-probe") >= 0;
bool inputProbe = Array.IndexOf(args, "--input-probe") >= 0;
bool offscreenProbe = Array.IndexOf(args, "--offscreen-probe") >= 0;
bool parityFixture = Array.IndexOf(args, "--parity-fixture") >= 0;
bool parityResize = Array.IndexOf(args, "--parity-resize") >= 0;
int probeCount = (clearProbe ? 1 : 0) + (triangleProbe ? 1 : 0) + (texturedTriangleProbe ? 1 : 0) + (inputProbe ? 1 : 0) + (offscreenProbe ? 1 : 0);
if (probeCount > 1)
    throw new ArgumentException("Probe modes are mutually exclusive.", nameof(args));
bool probes = clearProbe || triangleProbe || texturedTriangleProbe || inputProbe || offscreenProbe;
string backend = ParseBackend(args, allowBackend: true);
Log.Info($"SandBox mode: {mode}");
if (clearProbe)
    Log.Info($"Clear probe backend: {backend}");
if (triangleProbe)
    Log.Info($"Triangle probe backend: {backend}");
if (texturedTriangleProbe)
    Log.Info($"Textured triangle probe backend: {backend}");
if (inputProbe)
    Log.Info("Input probe: FogProbePipeline");
if (offscreenProbe)
    Log.Info($"Offscreen probe backend: {backend}");

// Source sidecars persist identity; generated artifacts and the table stay in the build output.
AssetImportReport report = AssetEditor.Import(
    new AssetImportRequest
    {
        ProjectRoot = ResolveContentProjectRoot(),
        LibraryRoot = Path.Combine(AppContext.BaseDirectory, "Library"),
    }
);
Log.Info($"Asset import: {report}");

BuiltInPipeline? builtInPipeline = null;
IRenderBackend renderBackend =
    backend == "vulkan" ? new SilkVulkanBackend() : new SilkOpenGLBackend();
if (parityFixture && renderBackend is SilkVulkanBackend vkBackend)
    vkBackend.CaptureWindowReadback = true;
RenderPipelineBase pipeline = clearProbe
    ? new ClearProbePipeline()
    : triangleProbe
        // runtime probe reads the compiled Library artifact, never invokes the compiler
        ? new TriangleProbePipeline(LoadCompiledShader(report.LibraryPath, "Assets/Shaders/TriangleProbe.yshader"))
        : texturedTriangleProbe
            ? new TexturedTriangleProbePipeline(LoadCompiledShader(report.LibraryPath, "Assets/Shaders/TexturedTriangle.yshader"))
            : inputProbe
                ? new FogProbePipeline()
                : offscreenProbe
                    ? new OffscreenProbePipeline(
                        LoadCompiledShader(report.LibraryPath, "Assets/Shaders/TexturedTriangle.yshader"),
                        LoadCompiledShader(report.LibraryPath, "Assets/Shaders/OutputProbe.yshader"))
                    : builtInPipeline = new BuiltInPipeline();
if (parityFixture && builtInPipeline is not null)
{
    builtInPipeline.AfterRecord = (device, target, width, height, frameIndex) =>
    {
        if (parityResize && frameIndex == 10)
        {
            switch (device)
            {
                case OpenGLDevice gl:
                    gl.ResizeWindow(640, 480);
                    break;
                case VulkanClearDevice vkResize:
                    vkResize.ResizeWindow(640, 480);
                    break;
            }
        }
        if (frameIndex < 5)
            return;
        byte[] pixels = device switch
        {
            OpenGLDevice gl => gl.ReadRenderTargetPixels(target),
            VulkanClearDevice vk => vk.ReadRenderTargetPixels(target),
            _ => throw new InvalidOperationException("Unknown render device."),
        };
        if (frameIndex == 20)
        {
            ParityReadback.Report(backend, width, height, pixels);
            byte[]? windowPixels = device switch
            {
                OpenGLDevice gl => gl.ReadWindowPixels(),
                VulkanClearDevice vk => vk.LastWindowPixels,
                _ => null,
            };
            if (windowPixels is not null)
                ParityReadback.ReportFinalSrgb(backend, width, height, windowPixels);
        }
    };
}

using var app = EngineHost.Start(
    new EngineOptions
    {
        Frames = frames,
        LibraryPath = report.LibraryPath,
        RenderBackend = renderBackend,
        RenderPipeline = pipeline,
        // ConfigureFrameInputs = inputProbe
        //     ? registration => registration.Register<FogProbeInput>(output => output.Add(new FogProbeInput(0.35f)))
        //     : null,
    }
);
if (parityFixture)
    SceneShowcase.ScenePathOverride = "Assets/Scenes/Parity.scene";
Log.Info($"Will Stopping after {frames} frames(0 means will not auto exit).");

// Scene/content owned by the host is released on the main loop thread before the engine stops.
app.RegisterShutdownAction(SceneShowcase.Unload);
app.RegisterShutdownAction(CombinedShowcase.Unload);

if (!clearProbe && !triangleProbe && !texturedTriangleProbe && !inputProbe && !offscreenProbe)
switch (mode)
{
    case SandBoxMode.SceneChecks:
        SceneDemo.ScheduleChecks();
        break;

    case SandBoxMode.CombinedAdditive:
        CombinedShowcase.StartAdditive();
        break;

    case SandBoxMode.CombinedSwitch:
        CombinedShowcase.StartSwitch();
        break;

    case SandBoxMode.CombinedUnloadAddon:
        CombinedShowcase.StartUnloadAddon();
        break;

    default:
        SceneShowcase.Start();
        break;
}

app.Run();
Log.Info($"Startup Program exit at:{Time.FrameIndex}");
return 0;

static string ResolveContentProjectRoot()
{
    // Running from a checkout: use the source tree's Assets and committed sidecars.
    for (
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        directory is not null;
        directory = directory.Parent
    )
    {
        if (
            File.Exists(Path.Combine(directory.FullName, "SandBox.csproj"))
            && Directory.Exists(Path.Combine(directory.FullName, "Assets"))
        )
            return directory.FullName;
    }

    // Published builds only carry the copied Assets folder.
    return AppContext.BaseDirectory;
}

static ulong ParseFrames(string[] args)
{
    // 0 就是长期存在直到OS层面让程序退出.
    const ulong DefaultFrames = 0;

    for (int i = 0; i < args.Length; i++)
    {
        if (!string.Equals(args[i], "--frames", StringComparison.Ordinal))
            continue;

        if (i + 1 >= args.Length)
            throw new ArgumentException(
                "--frames requires a positive frame count, but no value was provided.",
                nameof(args)
            );

        if (!ulong.TryParse(args[i + 1], out ulong frames) || frames == 0)
            throw new ArgumentException(
                $"--frames requires a positive frame count, got '{args[i + 1]}'.",
                nameof(args)
            );

        return frames;
    }

    return DefaultFrames;
}

static SandBoxMode ParseMode(string[] args)
{
    bool scene = Array.IndexOf(args, "--scene") >= 0;
    bool checks = Array.IndexOf(args, "--scene-checks") >= 0;
    bool combined = Array.IndexOf(args, "--combined") >= 0;
    bool combinedSwitch = Array.IndexOf(args, "--combined-switch") >= 0;
    bool combinedUnload = Array.IndexOf(args, "--combined-unload") >= 0;

    int selected =
        (scene ? 1 : 0)
        + (checks ? 1 : 0)
        + (combined ? 1 : 0)
        + (combinedSwitch ? 1 : 0)
        + (combinedUnload ? 1 : 0);

    if (selected > 1)
        throw new ArgumentException(
            "Scene entry modes (--scene, --scene-checks, --combined, --combined-switch, "
                + "--combined-unload) are mutually exclusive.",
            nameof(args)
        );

    if (checks)
        return SandBoxMode.SceneChecks;

    if (combined)
        return SandBoxMode.CombinedAdditive;

    if (combinedSwitch)
        return SandBoxMode.CombinedSwitch;

    if (combinedUnload)
        return SandBoxMode.CombinedUnloadAddon;

    // "--scene" and no flag both select the single showcase scene.
    return SandBoxMode.Scene;
}

static string ParseBackend(string[] args, bool allowBackend)
{
    string? value = null;
    for (int i = 0; i < args.Length; i++)
    {
        if (!string.Equals(args[i], "--backend", StringComparison.Ordinal))
            continue;
        if (i + 1 >= args.Length)
            throw new ArgumentException("--backend requires 'opengl' or 'vulkan'.", nameof(args));
        if (value is not null)
            throw new ArgumentException("--backend may only be specified once.", nameof(args));
        value = args[i + 1];
        if (value is not ("opengl" or "vulkan"))
            throw new ArgumentException($"Unknown backend '{value}'.", nameof(args));
    }
    if (!allowBackend && value is not null)
        throw new ArgumentException("--backend is not supported in this mode.", nameof(args));
    return value ?? "opengl";
}

static CompiledShader LoadCompiledShader(string libraryRoot, string logicalPath)
{
    ShaderData data = LoadShaderData(libraryRoot, logicalPath);
    return new CompiledShader(
        "Probe",
        data.VertexSource,
        data.FragmentSource,
        data.VulkanSpirV,
        string.Empty,
        data.VertexEntry,
        data.FragmentEntry
    );
}

static ShaderData LoadShaderData(string libraryRoot, string logicalPath)
{
    string index = Path.Combine(libraryRoot, "index.json");
    using JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(index));
    foreach (JsonElement row in table.RootElement.GetProperty("assets").EnumerateArray())
    {
        if (!string.Equals(row.GetProperty("path").GetString(), logicalPath, StringComparison.Ordinal))
            continue;
        string relative = row.GetProperty("artifact").GetString()!.Replace('/', Path.DirectorySeparatorChar);
        string artifact = Path.Combine(libraryRoot, "artifacts", relative);
        ShaderData data =
            JsonSerializer.Deserialize<ShaderData>(
                File.ReadAllBytes(artifact),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
            ) ?? throw new InvalidDataException($"Empty shader artifact '{artifact}'.");
        if (data.VulkanSpirV.Length == 0)
            throw new InvalidDataException($"Shader artifact '{artifact}' has no Vulkan SPIR-V.");
        return data;
    }
    throw new InvalidDataException($"Library has no shader row for '{logicalPath}'.");
}
