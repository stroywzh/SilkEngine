using SandBox;
using SilkEngine;
using SilkEngine.Editor.Asset;
using SilkEngine.Rendering.BuiltIn;

// Console and log4net sinks come first: everything below depends on a usable console and file log.
ConsoleSetup.Initialize();

// The editor owns content import (scan, decode, table); the runtime only reads the table it wrote.
ulong frames = ParseFrames(args);
AssetImportReport report = AssetEditor.Import();
Log.Info($"Asset import: {report}");

using var app = EngineHost.Start(
    new EngineOptions
    {
        Frames = frames,
        LibraryPath = report.LibraryPath,
        RenderBackend = new SilkOpenGLBackend(),
        RenderPipeline = new BuiltInPipeline(),
    }
);
Log.Info($"Will Stopping after {frames} frames(0 means will not auto exit).");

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
