using SilkEngine;

namespace SandBox;

/// <summary>Hand-test entries that combine the base showcase scene with the additive combined scene.</summary>
/// <remarks>
/// <para>The additive scene carries a higher-depth camera, a parent-child chain using the default material and two
/// material assets, two prefab placements and assets shared with the base scene. Every operation runs on the main loop
/// thread; the process exits through the registered shutdown action.</para>
/// <para>Prefab placements belong to their scene and are instantiated as GameObjects; unloading a scene unloads its
/// prefab copies with it.</para>
/// </remarks>
internal static class CombinedShowcase
{
    internal const string BaseScenePath = "Assets/Scenes/Showcase.scene";
    internal const string AddonScenePath = "Assets/Scenes/Combined.scene";

    private static readonly List<SceneInstance> s_scenes = new();
    private static bool s_stopped;

    /// <summary>Loads the base scene, then loads the additive scene on top; both stay active.</summary>
    internal static void StartAdditive() => Start("additive", RunAdditive);

    /// <summary>Loads the base scene, then switches to the additive scene; the base is unloaded after the new scene
    /// is instantiated.</summary>
    internal static void StartSwitch() => Start("switch", RunSwitch);

    /// <summary>Loads the base scene and the additive scene, then unloads only the additive scene.</summary>
    internal static void StartUnloadAddon() => Start("unload-addon", RunUnloadAddon);

    private static void Start(string operation, Action action)
    {
        SynchronizationContext? context = Application.MainThreadContext;
        if (context is null)
        {
            Log.Warning("Combined showcase skipped: the main loop thread context is unavailable.");
            return;
        }

        context.Post(_ => Run(operation, action), null);
        Log.Info($"Combined showcase ({operation}) scheduled.");
    }

    private static void Run(string operation, Action action)
    {
        if (s_stopped)
        {
            Log.Warning("Combined showcase skipped: the engine is already shutting down.");
            return;
        }

        try
        {
            action();
            Log.Info(
                $"Combined showcase ({operation}): LoadedInstances={Scene.LoadedInstances.Count}, "
                    + $"ActiveInstances={Scene.ActiveInstances.Count}."
            );
        }
        catch (Exception error)
        {
            Log.Exception(error);
            Unload();
        }
    }

    private static void RunAdditive()
    {
        _ = LoadTracked(BaseScenePath, "base");
        _ = LoadTracked(AddonScenePath, "addon");
    }

    private static void RunSwitch()
    {
        SceneInstance baseScene = LoadTracked(BaseScenePath, "base");
        SceneInstance addon = Scene.Switch(baseScene, AddonScenePath);

        s_scenes.Remove(baseScene);
        s_scenes.Add(addon);
        LogScene("addon", addon);
        Log.Info("Combined showcase (switch): base scene unloaded after the addon was instantiated.");
    }

    private static void RunUnloadAddon()
    {
        SceneInstance baseScene = LoadTracked(BaseScenePath, "base");
        SceneInstance addon = LoadTracked(AddonScenePath, "addon");

        Scene.Unload(addon);
        s_scenes.Remove(addon);
        Log.Info(
            $"Combined showcase (unload-addon): addon unloaded; base active={baseScene.IsActive}; "
                + $"LoadedInstances={Scene.LoadedInstances.Count}, "
                + $"ActiveInstances={Scene.ActiveInstances.Count}."
        );
    }

    private static SceneInstance LoadTracked(string path, string label)
    {
        SceneInstance scene = Scene.Load(path);
        s_scenes.Add(scene);
        LogScene(label, scene);
        return scene;
    }

    private static void LogScene(string label, SceneInstance scene)
    {
        Log.Info($"Combined showcase: {label} entities={scene.Entities.Count}.");
    }

    /// <summary>Releases every scene this entry loaded.</summary>
    /// <remarks>Registered as an engine shutdown action; a second call does nothing.</remarks>
    internal static void Unload()
    {
        s_stopped = true;

        SceneInstance[] scenes = s_scenes.ToArray();
        s_scenes.Clear();
        for (int i = scenes.Length - 1; i >= 0; i--)
        {
            try
            {
                Scene.Unload(scenes[i]);
            }
            catch (Exception error)
            {
                Log.Exception(error);
            }
        }

        if (scenes.Length > 0)
            Log.Info("Combined showcase: scenes unloaded.");
    }
}
