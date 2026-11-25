using SandBox;
using SilkEngine;
using SilkEngine.Asset;
using SilkEngine.Rendering.BuiltIn;

// Console and log4net sinks come first: everything below depends on a usable console and file log.
ConsoleSetup.Initialize();

// The host owns content startup (scan/import/catalog) and every engine thread; Program only supplies
// the rendering configuration and asks for textures.
ulong frames = ParseFrames(args);
using var app = EngineHost.Start(
    new EngineOptions
    {
        Frames = frames,
        AssetBootstrap = ContentAssets.CreateBootstrap(),
        RenderBackend = new SilkOpenGLBackend(),
        RenderPipeline = new BuiltInPipeline(),
    }
);
Log.Info($"Will Stopping after {frames} frames.");

// Explicit content paths: startup already imported and cataloged them, so these are plain loads.
string[] textures = ["Assets/Image.png", "Assets/hakiri.png"];
int loaded = 0;
foreach (string texturePath in textures)
{
    try
    {
        await Assets.LoadAsync<Texture>(texturePath);
        loaded++;
    }
    catch (Exception error)
    {
        // A missing or invalid texture must not stop the engine: the pipeline falls back to the DEBUG triangle.
        Log.Exception(error);
    }
}

Log.Info($"Loaded {loaded}/{textures.Length} texture(s).");

app.Run();
Log.Info($"Startup Program exit at:{Time.FrameIndex}");
return 0;

static ulong ParseFrames(string[] args)
{
    // 0 就是长期存在直到OS层面让程序退出.
    const ulong DefaultFrames = 0;

    for (int i = 0; i < args.Length - 1; i++)
    {
        if (!string.Equals(args[i], "--frames", StringComparison.Ordinal))
            continue;

        if (!ulong.TryParse(args[i + 1], out ulong frames) || frames == 0)
            throw new ArgumentException(
                $"--frames requires a positive frame count, got '{args[i + 1]}'.",
                nameof(args)
            );

        return frames;
    }

    return DefaultFrames;
}