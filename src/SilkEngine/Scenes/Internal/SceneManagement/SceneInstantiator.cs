using SilkEngine.Asset.DataStructure;

namespace SilkEngine.Scenes;

/// <summary>Instantiates a validated scene document and registers the resulting scene instance.</summary>
internal static class SceneInstantiator
{
    /// <summary>Validates <paramref name="data"/>, builds its entities and prefab placements, and registers the scene.</summary>
    internal static SceneInstance Instantiate(SceneData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SceneGraphValidator.ValidateScene(
            data,
            "Scene",
            PrefabReferenceMode.Handle,
            static message => new InvalidDataException(message)
        );

        SceneAssembly assembly = SceneAssembly.Assemble(data.Entities);
        var prefabInstances = new List<PrefabInstantiator.PrefabInstantiation>();

        try
        {
            if (data.Prefabs is not null)
            {
                foreach (PrefabInstanceData placement in data.Prefabs)
                {
                    prefabInstances.Add(
                        PrefabInstantiator.InstantiatePlaced(placement, assembly.Pins)
                    );
                }
            }

            foreach (PrefabInstantiator.PrefabInstantiation prefab in prefabInstances)
                prefab.MergeInto(assembly.Entities, assembly.Pins);

            var instance = new SceneInstance(assembly.Entities, assembly.Pins);
            SceneRegistry.Register(instance);
            return instance;
        }
        catch
        {
            foreach (PrefabInstantiator.PrefabInstantiation prefab in prefabInstances)
                prefab.Rollback();

            assembly.Rollback();
            throw;
        }
    }
}
