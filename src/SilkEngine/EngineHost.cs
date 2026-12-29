using SilkEngine.Asset.Internal;
using SilkEngine.Rendering;
using SilkEngine.Runtime;
using SilkEngine.Runtime.Host;

namespace SilkEngine;

/// <summary>Startup configuration for <see cref="EngineHost"/>.</summary>
/// <remarks>The host supplies the asset library root; when it is omitted the engine starts without assets.</remarks>
public sealed class EngineOptions
{
    /// <summary>
    /// Number of frames <see cref="EngineApp.Run"/> waits for before returning.
    /// <br/> 0 - run until the main loop stops;
    /// <br/> greater than 0 - return after that many frames.
    /// <br/> The value is unsigned, so a negative frame count cannot be expressed.
    /// </summary>
    public ulong Frames { get; init; } = 0;

    /// <summary>Asset library root to load the table and artifacts from; omit to run without assets.</summary>
    public string? LibraryPath { get; init; }

    /// <summary>Rendering backend to start with; when omitted the current <see cref="Application.RenderBackend"/> is used.</summary>
    public IRenderBackend? RenderBackend { get; init; }

    /// <summary>Rendering pipeline to start with; when omitted the current <see cref="Application.RenderPipeline"/> is used.</summary>
    public IRenderPipeline? RenderPipeline { get; init; }

    // /// <summary>Registers project-owned frame input sources before the pipeline's requirements are checked.</summary>
    // public Action<FrameInputRegistration>? ConfigureFrameInputs { get; init; }
}

/// <summary>Starts the engine, waits for the asset table to load, and stops it when disposed.</summary>
public static class EngineHost
{
    // The asset table is loaded on the main thread; the wait only bounds a hung start.
    private static readonly TimeSpan AssetStartupTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Resolves the registered backend/pipeline and starts the main loop.</summary>
    /// <param name="options">Startup options; defaults are used when omitted.</param>
    /// <returns>The running engine; dispose it to stop every engine thread.</returns>
    /// <exception cref="InvalidOperationException">A backend/pipeline is missing.</exception>
    public static EngineApp Start(EngineOptions? options = null)
    {
        options ??= new EngineOptions();

        IRenderBackend backend =
            options.RenderBackend
            ?? Application.RenderBackend
            ?? throw new InvalidOperationException(
                "EngineHost.Start() needs a render backend (RenderBackend option or Application.RenderBackend)."
            );

        IRenderPipeline pipeline =
            options.RenderPipeline
            ?? Application.RenderPipeline
            ?? throw new InvalidOperationException(
                "EngineHost.Start() needs a render pipeline (RenderPipeline option or Application.RenderPipeline)."
            );

        Application.RenderBackend = backend;
        Application.RenderPipeline = pipeline;

        var frameInputs = new FrameInputLayout();
        var registration = new FrameInputRegistration(frameInputs);
        // options.ConfigureFrameInputs?.Invoke(registration);
        Scenes.SceneRenderCollector.Register(frameInputs);
        pipeline.DeclareInputs(registration);
        Application.FrameInputLayout = frameInputs;

        string? libraryPath = options.LibraryPath;
        Application.AssetSetting.LibraryPath = libraryPath;
        Log.Info($"asset library: {libraryPath ?? "<none>"}");

        MainLoop mainLoop = ThreadFactory.StartMainThread();

        if (!AssetSystemHost.WaitInitialized(AssetStartupTimeout))
        {
            Log.Warning(
                $"Asset startup did not complete within {AssetStartupTimeout.TotalSeconds:0} s; "
                    + "asset loads may fail until the table is loaded."
            );
        }

        return new EngineApp(mainLoop, options.Frames);
    }
}

/// <summary>One running engine: wait for the configured frame count, then dispose to stop every thread.</summary>
public sealed class EngineApp : IDisposable
{
    private readonly MainLoop _mainLoop;
    private readonly ulong _frames;
    private bool _disposed;

    internal EngineApp(MainLoop mainLoop, ulong frames)
    {
        _mainLoop = mainLoop ?? throw new ArgumentNullException(nameof(mainLoop));
        _frames = frames;
    }

    /// <summary>Waits until the main loop has processed <see cref="EngineOptions.Frames"/> frames or stopped.</summary>
    public void Run()
    {
        if (_frames > 0)
        {
            while (Time.FrameIndex < _frames && _mainLoop.IsAlive)
            {
                SpinWait.SpinUntil(() => Time.FrameIndex >= _frames || !_mainLoop.IsAlive, 10);
            }

            if (Time.FrameIndex >= _frames)
            {
                Log.Info($"Reached frame {Time.FrameIndex}.");
            }
            else
            {
                Log.Error($"Main loop stopped after frame {Time.FrameIndex} (wanted {_frames}).");
            }
        }
        else
        {
            while (_mainLoop.IsAlive)
            {
                Thread.Yield();
            }
        }
    }

    /// <summary>Registers an action that runs on the main loop thread before the engine stops.</summary>
    /// <param name="action">Cleanup action, for example unloading scenes the host owns.</param>
    /// <remarks>Actions run in reverse registration order; a failing action is logged and the remaining actions
    /// still run. The scene/object system and the asset pipeline are still alive while they run.</remarks>
    /// <exception cref="ObjectDisposedException">The engine was already stopped.</exception>
    public void RegisterShutdownAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _mainLoop.RegisterShutdownAction(action);
    }

    /// <summary>Stops the main loop (and with it the render and asset threads) and flushes the log.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ThreadRegistry.StopMainThread();
        Log.Info("All stopped.");

        try
        {
            Log.Flush();
        }
        catch (Exception)
        {
            // Logging is best effort: a failing flush must not change shutdown.
        }
    }
}
