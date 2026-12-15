using System.Text.Json.Nodes;
using SilkEngine;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;

namespace SandBox;

/// <summary>Explicit self-check suite for scene loading, switching, unloading and object-graph fields.</summary>
/// <remarks>
/// <para>Only runs when the host selects the check mode; the normal scene entry never injects the intentional failure
/// or these checks. Loading, instantiation and unloading must run on the main loop thread, so
/// <see cref="ScheduleChecks"/> posts the whole suite to <see cref="Application.MainThreadContext"/>.</para>
/// <para>Every check writes a PASS/FAIL line to the log; one failing check does not stop the others.</para>
/// </remarks>
internal static class SceneDemo
{
    private const string StartupScenePath = "Assets/Scenes/Test.scene";
    private const string HierarchyScenePath = "Assets/Scenes/Hierarchy.scene";
    private const string AlternateScenePath = "Assets/Scenes/Alt.scene";
    private const string IntentionalFailureScenePath = "Assets/Scenes/IntentionalFailure.scene";
    private const string SharedPinTexturePath = "Assets/Image.png";
    private const string ShowcaseScenePath = "Assets/Scenes/Showcase.scene";
    private const string PrefabPath = "Assets/Prefabs/Cube.prefab";

    private static int s_failures;

    /// <summary>Posts the self-check suite to the main loop thread; without a main loop context it is skipped.</summary>
    internal static void ScheduleChecks()
    {
        SynchronizationContext? context = Application.MainThreadContext;
        if (context is null)
        {
            Log.Warning("Scene checks skipped: the main loop thread context is unavailable.");
            return;
        }

        context.Post(static _ => Run(), null);
        Log.Info("Scene checks scheduled on the main loop thread.");
    }

    private static void Run()
    {
        s_failures = 0;
        Log.Info("Scene checks: begin.");

        RunCheck("startup scene", CheckStartupScene);
        RunCheck("hierarchy scene", CheckHierarchyScene);
        RunCheck("failed instantiation", CheckIntentionalFailureRollsBack);
        RunCheck("shared asset references", CheckSharedAssetPins);
        RunCheck("additive scenes", CheckAdditiveScenes);
        RunCheck("component construction", CheckComponentConstruction);
        RunCheck("prefab instances", CheckPrefabInstances);

        if (s_failures == 0)
        {
            Log.Info("Scene checks: all checks passed.");
            return;
        }

        Log.Warning($"Scene checks: {s_failures} check(s) failed; see the warnings above.");
    }

    private static void CheckStartupScene()
    {
        SceneInstance scene = Scene.Load(StartupScenePath);
        GameObject[] created = Snapshot(scene);
        bool rootActive = created.Length > 0 && created[0].ActiveInHierarchy;

        Scene.Unload(scene);

        Check(created.Length > 0, "Test.scene created at least one entity");
        Check(rootActive, "Test.scene root entity is active");
        Check(AllDestroyed(created), "unloading Test.scene destroyed its entities");
    }

    private static void CheckHierarchyScene()
    {
        SceneProbe.ResetDestroyedCount();

        SceneInstance scene = Scene.Load(HierarchyScenePath);
        GameObject[] created = Snapshot(scene);

        try
        {
            Check(created.Length == 5, "hierarchy scene has five entities");
            if (created.Length != 5)
                return;

            GameObject root = created[0];
            GameObject child = created[1];
            GameObject grandchild = created[2];
            GameObject sibling = created[3];
            GameObject dormant = created[4];

            Check(
                ReferenceEquals(child.Transform.Parent, root.Transform),
                "child's parent is the root transform"
            );
            Check(
                ReferenceEquals(grandchild.Transform.Parent, child.Transform),
                "grandchild's parent is the child transform"
            );
            Check(
                ReferenceEquals(sibling.Transform.Parent, root.Transform),
                "sibling's parent is the root transform"
            );
            Check(root.Transform.Children.Count == 3, "root has three direct children");
            Check(
                Vector3.Approximately(grandchild.Transform.Position, new Vector3(2f, 3f, 0f)),
                "grandchild world position composes the parent chain"
            );
            Check(child.ActiveInHierarchy, "child is active in the hierarchy");
            Check(!dormant.ActiveInHierarchy, "dormant entity is inactive in the hierarchy");

            SceneProbe? probe = root.GetComponent<SceneProbe>();
            Check(probe is not null, "root carries the probe component");
            if (probe is not null)
            {
                Check(
                    probe.Index == 7 && probe.Label == "root-probe",
                    "probe integer and string fields match the document"
                );
                Check(
                    EngineMath.Approximately(probe.Weight, 0.75f),
                    "probe float field matches the document"
                );
                Check(
                    Vector3.Approximately(probe.Offset, new Vector3(1f, 2f, 3f)),
                    "probe vector field matches the document"
                );
                Check(
                    probe.Tags.Count == 2 && probe.Tags[0] == "alpha" && probe.Tags[1] == "beta",
                    "probe list field matches the document"
                );
            }

            SharedTarget? target = child.GetComponent<SharedTarget>();
            SharedTarget? grandchildTarget = grandchild.GetComponent<SharedLink>()?.Target;
            SharedTarget? siblingTarget = sibling.GetComponent<SharedLink>()?.Target;
            Check(
                target is not null && grandchildTarget is not null && siblingTarget is not null,
                "shared reference fields resolve to components"
            );
            if (target is not null && grandchildTarget is not null && siblingTarget is not null)
            {
                Check(
                    ReferenceEquals(grandchildTarget, target),
                    "grandchild link shares the child's target instance"
                );
                Check(
                    ReferenceEquals(siblingTarget, target),
                    "sibling link shares the child's target instance"
                );
                Check(target.Name == "shared-target-1", "shared target field matches the document");
            }

            LogHierarchy(scene);

            // Intentional failure: the target scene has an unresolvable asset reference, so the new scene is rolled
            // back while the current one stays untouched.
            try
            {
                Scene.Switch(scene, IntentionalFailureScenePath);
                Check(false, "switching to the intentional failure scene throws");
            }
            catch (AssetLoadException)
            {
                Check(AllAlive(created), "failed switch kept the current scene alive");
                Check(
                    SceneProbe.DestroyedCount == 1,
                    "failed switch rolled back its partially created scene"
                );
            }

            SceneInstance alternate = Scene.Switch(scene, AlternateScenePath);
            GameObject[] alternateEntities = Snapshot(alternate);

            Check(AllDestroyed(created), "successful switch destroyed the previous scene's entities");
            Check(alternateEntities.Length == 2, "alternate scene has two entities");
            Check(AllAlive(alternateEntities), "successful switch loaded the next scene");
            Check(
                SceneProbe.DestroyedCount == 3,
                "switching away ran OnDestroy for both probes of the previous scene"
            );
            Scene.Unload(alternate);
            Check(AllDestroyed(alternateEntities), "unloading the alternate scene destroyed its entities");
        }
        finally
        {
            // No-op when a successful switch already disposed the instance.
            Scene.Unload(scene);
        }
    }

    private static void CheckIntentionalFailureRollsBack()
    {
        SceneProbe.ResetDestroyedCount();

        try
        {
            Scene.Load(IntentionalFailureScenePath);
            Check(false, "the intentional failure scene cannot load");
        }
        catch (AssetLoadException)
        {
            Check(true, "the intentional failure scene cannot load");
        }

        Check(
            SceneProbe.DestroyedCount == 1,
            "failed loading destroyed the entities it had already created"
        );
    }

    private static void CheckSharedAssetPins()
    {
        using AssetHandle<Texture> texture = Assets.LoadHandle<Texture>(SharedPinTexturePath);

        SceneInstance scene = Scene.Instantiate(CreateSharedAssetScene(texture.Guid));
        GameObject[] entities = Snapshot(scene);

        Check(entities.Length == 2, "shared asset scene creates two entities");
        if (entities.Length == 2)
        {
            GameObject first = entities[0];
            GameObject second = entities[1];
            TextureRefProbe? firstRef = first.GetComponent<TextureRefProbe>();
            TextureRefProbe? secondRef = second.GetComponent<TextureRefProbe>();

            Check(
                firstRef is not null && secondRef is not null,
                "both entities carry the texture reference component"
            );
            if (firstRef is not null && secondRef is not null)
            {
                Check(
                    firstRef.Texture.AssetId == texture.Guid
                        && secondRef.Texture.AssetId == texture.Guid,
                    "both reference fields hold the texture identity"
                );
            }
        }
        else
        {
            Check(false, "the shared asset scene has both texture-reference entities");
        }

        Scene.Unload(scene);

        Check(AllDestroyed(entities), "unloading the shared asset scene destroyed its entities");
        Check(texture.IsValid, "the caller ticket outlives the scene pins");
    }

    private static void CheckAdditiveScenes()
    {
        SceneInstance first = Scene.Load(StartupScenePath);
        GameObject[] firstEntities = Snapshot(first);
        SceneInstance? second = null;

        try
        {
            second = Scene.Load(AlternateScenePath);

            Check(
                Scene.LoadedInstances.Contains(first)
                    && Scene.LoadedInstances.Contains(second),
                "additive loading keeps both scenes in the loaded list"
            );
            Check(
                Scene.ActiveInstances.Contains(first)
                    && Scene.ActiveInstances.Contains(second),
                "both additive scenes are active snapshot sources"
            );

            Check(
                ReferenceEquals(first.SetActive(false), first),
                "scene instance SetActive is chainable"
            );
            Check(
                Scene.LoadedInstances.Contains(first),
                "deactivating a scene keeps it loaded"
            );
            Check(
                !Scene.ActiveInstances.Contains(first),
                "an inactive scene stops contributing to the snapshot"
            );
            Check(
                Scene.ActiveInstances.Contains(second),
                "deactivating one scene leaves the other active"
            );

            first.SetActive(true);
            Check(
                Scene.ActiveInstances.Contains(first),
                "reactivating a scene restores snapshot contribution"
            );

            Check(
                ReferenceEquals(first.Unload(), first),
                "scene instance Unload is chainable"
            );
            Check(
                !Scene.LoadedInstances.Contains(first),
                "unloading one instance removes only that instance"
            );
            Check(
                Scene.LoadedInstances.Contains(second)
                    && Scene.ActiveInstances.Contains(second),
                "the remaining additive scene stays loaded and active"
            );
            Check(
                AllDestroyed(firstEntities),
                "unloading one instance destroys only its entities"
            );
        }
        finally
        {
            if (second is not null && Scene.LoadedInstances.Contains(second))
                Scene.Unload(second);
            if (Scene.LoadedInstances.Contains(first))
                Scene.Unload(first);
        }
    }

    private static void CheckPrefabInstances()
    {
        // Scene-declared prefab placements become ordinary GameObjects owned by the scene.
        int loadedBeforePlacements = Scene.LoadedInstances.Count;
        SceneInstance scene = Scene.Load(ShowcaseScenePath);
        GameObject[] created = Snapshot(scene);
        try
        {
            Check(
                loadedBeforePlacements == Scene.LoadedInstances.Count - 1,
                "scene-declared prefabs are not separate loaded scenes"
            );
            Check(
                created.Length == 8,
                "Showcase.scene contains its four entities plus four prefab entities"
            );

            GameObject[] prefabRoots = created
                .Where(static entity =>
                    entity.Transform.Parent is null && entity.Transform.Children.Count == 1
                )
                .ToArray();
            Check(prefabRoots.Length == 2, "Showcase.scene has two prefab placement roots");
            if (prefabRoots.Length == 2)
            {
                Check(
                    prefabRoots.Any(static root =>
                        Vector3.Approximately(
                            root.Transform.LocalPosition,
                            new Vector3(0f, -5f, 0f)
                        )
                    )
                        && prefabRoots.Any(static root =>
                            Vector3.Approximately(
                                root.Transform.LocalPosition,
                                new Vector3(0f, -5f, 3f)
                            )
                        ),
                    "prefab roots are placed at the declared positions"
                );

                Transform firstChild = prefabRoots[0].Transform.Children[0];
                Transform secondChild = prefabRoots[1].Transform.Children[0];
                Check(
                    ReferenceEquals(firstChild.Parent, prefabRoots[0].Transform)
                        && ReferenceEquals(secondChild.Parent, prefabRoots[1].Transform),
                    "prefab children keep their hierarchy inside each placement"
                );
                Check(
                    !ReferenceEquals(prefabRoots[0], prefabRoots[1])
                        && !ReferenceEquals(firstChild, secondChild),
                    "prefab placements have independent entities"
                );
            }
        }
        finally
        {
            Scene.Unload(scene);
        }

        Check(
            scene.Entities.Count == 0 && AllDestroyed(created),
            "unloading the scene destroys its prefab copies with its entities"
        );

        // Detached prefab instances are GameObjects too, but they are not scene sources.
        int loadedBefore = Scene.LoadedInstances.Count;
        int activeBefore = Scene.ActiveInstances.Count;
        GameObject prefabFirst = Scene.InstantiatePrefab(
            PrefabPath,
            new Vector3(1f, 2f, 3f)
        );
        GameObject prefabSecond = Scene.InstantiatePrefab(
            PrefabPath,
            new Vector3(4f, 5f, 6f)
        );
        GameObject[] firstEntities = SnapshotTree(prefabFirst);
        GameObject[] secondEntities = SnapshotTree(prefabSecond);
        try
        {
            Check(
                Scene.LoadedInstances.Count == loadedBefore
                    && Scene.ActiveInstances.Count == activeBefore,
                "detached prefab instances do not become scene sources"
            );
            Check(
                firstEntities.Length == 2 && secondEntities.Length == 2,
                "detached prefab instances copy the prefab's two entities"
            );
            if (firstEntities.Length == 2 && secondEntities.Length == 2)
            {
                GameObject firstRoot = firstEntities[0];
                GameObject firstChild = firstEntities[1];
                GameObject secondRoot = secondEntities[0];
                GameObject secondChild = secondEntities[1];

                Check(
                    Vector3.Approximately(
                        firstRoot.Transform.LocalPosition,
                        new Vector3(1f, 2f, 3f)
                    )
                        && Vector3.Approximately(
                            secondRoot.Transform.LocalPosition,
                            new Vector3(4f, 5f, 6f)
                        ),
                    "detached prefab roots are placed at the requested positions"
                );
                Check(
                    ReferenceEquals(firstChild.Transform.Parent, firstRoot.Transform)
                        && ReferenceEquals(secondChild.Transform.Parent, secondRoot.Transform),
                    "detached prefab hierarchy is rebuilt per instance"
                );
                Check(
                    !ReferenceEquals(firstRoot, secondRoot)
                        && !ReferenceEquals(firstChild, secondChild),
                    "detached prefab instances do not share entities"
                );

                firstChild.Transform.LocalPosition = new Vector3(9f, 9f, 9f);
                Check(
                    Vector3.Approximately(
                        secondChild.Transform.LocalPosition,
                        new Vector3(0f, 2.5f, 0f)
                    ),
                    "editing one prefab instance does not affect another"
                );
            }
        }
        finally
        {
            Scene.UnloadPrefab(prefabFirst);
            Scene.UnloadPrefab(prefabSecond);
        }

        Check(
            AllDestroyed(firstEntities) && AllDestroyed(secondEntities),
            "prefab unload destroys the copied entities"
        );
    }

    private static void CheckComponentConstruction()
    {
        GameObject entity = GameObject.Create();
        try
        {
            bool rejected = false;
            try
            {
                _ = new SceneProbe(entity);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            Check(rejected, "direct component construction is rejected");

            SceneProbe probe = entity.AddComponent<SceneProbe>();
            Check(
                ReferenceEquals(probe.GameObject, entity),
                "factory-created component is bound to its owner"
            );
        }
        finally
        {
            GameObject.DestroyImmediate(entity);
        }
    }

    private static SceneData CreateSharedAssetScene(AssetGuid texture)
    {
        return new SceneData
        {
            NextLocalId = 2,
            Entities =
            {
                new EntityData
                {
                    LocalId = 0,
                    Components = { ["sandbox.texture-ref"] = CreateTextureRef(texture) },
                },
                new EntityData
                {
                    LocalId = 1,
                    Components = { ["sandbox.texture-ref"] = CreateTextureRef(texture) },
                },
            },
        };
    }

    private static JsonObject CreateTextureRef(AssetGuid texture) =>
        new() { ["texture"] = new JsonObject { ["asset"] = texture.ToString() } };

    private static void RunCheck(string name, Action check)
    {
        try
        {
            check();
        }
        catch (Exception error)
        {
            s_failures++;
            Log.Error($"Scene checks: '{name}' threw {error.GetType().Name}: {error.Message}");
            Log.Exception(error);
        }
    }

    private static void Check(bool passed, string description)
    {
        if (passed)
        {
            Log.Info($"Scene checks: PASS - {description}");
            return;
        }

        s_failures++;
        Log.Warning($"Scene checks: FAIL - {description}");
    }

    private static GameObject[] Snapshot(SceneInstance scene) => scene.Entities.ToArray();

    private static void LogHierarchy(SceneInstance scene)
    {
        IReadOnlyList<GameObject> entities = scene.Entities;
        for (int index = 0; index < entities.Count; index++)
        {
            GameObject entity = entities[index];
            SceneProbe? probe = entity.GetComponent<SceneProbe>();
            string fields = probe is null
                ? "-"
                : $"index={probe.Index} label={probe.Label} weight={probe.Weight} "
                    + $"offset={probe.Offset} tags=[{string.Join(", ", probe.Tags)}]";

            Log.Info(
                $"Scene checks: entity {index} parent={FindParentIndex(entities, entity)} "
                    + $"active={entity.ActiveInHierarchy} position={entity.Transform.Position} probe={fields}"
            );
        }
    }

    private static int FindParentIndex(IReadOnlyList<GameObject> entities, GameObject entity)
    {
        Transform? parent = entity.Transform.Parent;
        if (parent is null)
            return -1;

        for (int index = 0; index < entities.Count; index++)
        {
            if (ReferenceEquals(entities[index].Transform, parent))
                return index;
        }

        return -2;
    }

    private static GameObject[] SnapshotTree(GameObject root)
    {
        var entities = new List<GameObject>();
        AddTree(root, entities);
        return entities.ToArray();
    }

    private static void AddTree(GameObject entity, List<GameObject> entities)
    {
        entities.Add(entity);
        IReadOnlyList<Transform> children = entity.Transform.Children;
        for (int i = 0; i < children.Count; i++)
            AddTree(children[i].GameObject, entities);
    }

    private static bool AllAlive(GameObject[] entities)
    {
        foreach (GameObject entity in entities)
        {
            if (!ReferenceEquals(GameObject.Find(entity.Id), entity))
                return false;
        }

        return true;
    }

    private static bool AllDestroyed(GameObject[] entities)
    {
        foreach (GameObject entity in entities)
        {
            if (GameObject.Find(entity.Id) is not null)
                return false;
        }

        return true;
    }
}
