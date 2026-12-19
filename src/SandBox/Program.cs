using SandBox;
using SilkEngine;
using SilkEngine.Editor.Asset;
using SilkEngine.Rendering.BuiltIn;

// Console and log4net sinks come first: everything below depends on a usable console and file log.
ConsoleSetup.Initialize();

ulong frames = ParseFrames(args);
SandBoxMode mode = ParseMode(args);
Log.Info($"SandBox mode: {mode}");

// Source sidecars persist identity; generated artifacts and the table stay in the build output.
AssetImportReport report = AssetEditor.Import(
    new AssetImportRequest
    {
        ProjectRoot = ResolveContentProjectRoot(),
        LibraryRoot = Path.Combine(AppContext.BaseDirectory, "Library"),
    }
);
Log.Info($"Asset import: {report}");

using var app = EngineHost.Start(
    new EngineOptions
    {
        Frames = frames,
        LibraryPath = report.LibraryPath,
        RenderBackend = new SilkOpenGLBackend(),
        // The scene pipeline never creates demo resources; only the legacy mode selects the demo pipeline.
        RenderPipeline = mode == SandBoxMode.Legacy2D
            ? new LegacyDemoPipeline()
            : new BuiltInPipeline(),
    }
);
Log.Info($"Will Stopping after {frames} frames(0 means will not auto exit).");

// Scene/content owned by the host is released on the main loop thread before the engine stops.
app.RegisterShutdownAction(SceneShowcase.Unload);
app.RegisterShutdownAction(CombinedShowcase.Unload);

switch (mode)
{
    case SandBoxMode.Legacy2D:
        await LoadLegacyDemoContentAsync();
        break;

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

static async Task LoadLegacyDemoContentAsync()
{
    // Explicit content paths: the import pass above wrote the table these resolve against, so these are plain loads.
    string[] textures = ["Assets/Image.png", "Assets/hakiri.png"];
    int loaded = 0;
    foreach (string texturePath in textures)
    {
        try
        {
            // Runtime load only: the editor already imported these sources and wrote the asset table.
            await Assets.LoadAsync<Texture>(texturePath);
            loaded++;
        }
        catch (Exception error)
        {
            // A missing or invalid texture must not stop the engine.
            Log.Exception(error);
        }
    }

    Log.Info($"Loaded {loaded}/{textures.Length} texture(s).");

    // Mesh load validation only (no drawing): the import pass above already wrote the table row.
    try
    {
        await Assets.LoadAsync<Mesh>("Assets/Cube.obj");
        Log.Info("Loaded mesh 'Assets/Cube.obj'.");
    }
    catch (Exception error)
    {
        Log.Exception(error);
    }
}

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
    bool legacy = Array.IndexOf(args, "--legacy-2d") >= 0;
    bool combined = Array.IndexOf(args, "--combined") >= 0;
    bool combinedSwitch = Array.IndexOf(args, "--combined-switch") >= 0;
    bool combinedUnload = Array.IndexOf(args, "--combined-unload") >= 0;

    int selected =
        (scene ? 1 : 0)
        + (checks ? 1 : 0)
        + (legacy ? 1 : 0)
        + (combined ? 1 : 0)
        + (combinedSwitch ? 1 : 0)
        + (combinedUnload ? 1 : 0);

    if (selected > 1)
        throw new ArgumentException(
            "Scene entry modes (--scene, --scene-checks, --legacy-2d, --combined, --combined-switch, "
                + "--combined-unload) are mutually exclusive.",
            nameof(args)
        );

    if (checks)
        return SandBoxMode.SceneChecks;

    if (legacy)
        return SandBoxMode.Legacy2D;

    if (combined)
        return SandBoxMode.CombinedAdditive;

    if (combinedSwitch)
        return SandBoxMode.CombinedSwitch;

    if (combinedUnload)
        return SandBoxMode.CombinedUnloadAddon;

    // "--scene" and no flag both select the single showcase scene.
    return SandBoxMode.Scene;
}
