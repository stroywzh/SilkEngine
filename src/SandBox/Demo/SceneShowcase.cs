using SilkEngine;

namespace SandBox;

/// <summary>Normal scene entry: loads the showcase scene, which declares its mesh, material, shader and texture
/// references in the document, and keeps the instance alive until the engine shuts down.</summary>
/// <remarks>Loading, instantiation and unloading run on the main loop thread; <see cref="Start"/> only posts the
/// load.</remarks>
internal static class SceneShowcase
{
    private const string ScenePath = "Assets/Scenes/Showcase.scene";

    internal static string? ScenePathOverride;

    private static SceneInstance? s_scene;
    private static bool s_stopped;

    /// <summary>Posts the showcase load to the main loop thread.</summary>
    internal static void Start()
    {
        SynchronizationContext? context = Application.MainThreadContext;
        if (context is null)
        {
            Log.Warning("Scene showcase skipped: the main loop thread context is unavailable.");
            return;
        }

        context.Post(static _ => StartOnMainThread(), null);
        Log.Info($"Scene showcase scheduled for '{ScenePathOverride ?? ScenePath}'.");
    }

    /// <summary>Releases the scene on the main loop thread.</summary>
    /// <remarks>Registered as an engine shutdown action, so it also runs when the window closes.</remarks>
    internal static void Unload()
    {
        s_stopped = true;

        SceneInstance? scene = s_scene;
        s_scene = null;
        if (scene is null)
            return;

        try
        {
            Scene.Unload(scene);
            Log.Info("Scene showcase: scene unloaded on the main loop thread.");
        }
        catch (Exception error)
        {
            Log.Exception(error);
        }
    }

    private static void StartOnMainThread()
    {
        if (s_stopped)
        {
            Log.Warning("Scene showcase skipped: the engine is already shutting down.");
            return;
        }

        try
        {
            SceneInstance scene = Scene.Load(ScenePathOverride ?? ScenePath);
            s_scene = scene;
            Log.Info($"Scene showcase: {scene.Entities.Count} entit(ies).");
        }
        catch (Exception error)
        {
            Log.Exception(error);
            Unload();
        }
    }
}
