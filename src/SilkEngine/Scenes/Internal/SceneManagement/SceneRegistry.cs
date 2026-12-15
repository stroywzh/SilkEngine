using System.Collections.ObjectModel;

namespace SilkEngine.Scenes;

/// <summary>Tracks loaded and active scene instances; main-thread only.</summary>
internal static class SceneRegistry
{
    private static readonly List<SceneInstance> s_loadedInstances = new();
    private static readonly List<SceneInstance> s_activeInstances = new();
    private static readonly ReadOnlyCollection<SceneInstance> s_loadedInstancesView =
        s_loadedInstances.AsReadOnly();
    private static readonly ReadOnlyCollection<SceneInstance> s_activeInstancesView =
        s_activeInstances.AsReadOnly();

    /// <summary>Loaded scenes, in load order.</summary>
    internal static IReadOnlyList<SceneInstance> Loaded => s_loadedInstancesView;

    /// <summary>Active scenes, in load order.</summary>
    internal static IReadOnlyList<SceneInstance> Active => s_activeInstancesView;

    /// <summary>Adds a newly instantiated scene to the loaded list and, when active, to the active list.</summary>
    internal static void Register(SceneInstance instance)
    {
        s_loadedInstances.Add(instance);
        if (instance.IsActive)
            s_activeInstances.Add(instance);
    }

    /// <summary>Removes an unloaded scene from both lists; unknown instances are ignored.</summary>
    internal static void Forget(SceneInstance instance)
    {
        s_loadedInstances.Remove(instance);
        s_activeInstances.Remove(instance);
    }

    /// <summary>Mirrors <see cref="SceneInstance.IsActive"/> into the active list; unloaded instances are ignored.</summary>
    internal static void SyncActive(SceneInstance instance, bool active)
    {
        if (!s_loadedInstances.Contains(instance))
            return;

        if (active)
        {
            if (!s_activeInstances.Contains(instance))
                s_activeInstances.Add(instance);
        }
        else
        {
            s_activeInstances.Remove(instance);
        }
    }
}
