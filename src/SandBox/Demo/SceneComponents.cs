using SilkEngine;
using SilkEngine.Asset;

namespace SandBox;

/// <summary>Scene demo probe that covers integer, string, float, vector and list document fields.</summary>
[ComponentType("sandbox.scene-probe")]
public sealed class SceneProbe : Component
{
    public int Index;

    public string Label = string.Empty;

    public float Weight;

    public Vector3 Offset;

    public List<string> Tags = new();

    public SceneProbe(GameObject owner)
        : base(owner) { }

    /// <summary>Probes destroyed so far; the scene demo uses it to observe unload and rollback.</summary>
    internal static int DestroyedCount { get; private set; }

    internal static void ResetDestroyedCount() => DestroyedCount = 0;

    /// <inheritdoc/>
    protected override void OnDestroy() => DestroyedCount++;
}

/// <summary>Shared reference target; other components can point at one instance by entity id and component name.</summary>
[ComponentType("sandbox.shared-target")]
public sealed class SharedTarget : Component
{
    public string Name = string.Empty;

    public SharedTarget(GameObject owner)
        : base(owner) { }
}

/// <summary>Reference component pointing at a <see cref="SharedTarget"/>; several entities can share one target.</summary>
/// <remarks>The document form of <see cref="Target"/> is <c>{"entity": 1, "component": "SharedTarget"}</c>.</remarks>
[ComponentType("sandbox.shared-link")]
public sealed class SharedLink : Component
{
    public SharedTarget? Target;

    public SharedLink(GameObject owner)
        : base(owner) { }
}

/// <summary>Texture reference component; the owning scene instance pins the referenced asset.</summary>
[ComponentType("sandbox.texture-ref")]
public sealed class TextureRefProbe : Component
{
    public AssetHandle<Texture> Texture = AssetHandle<Texture>.Invalid;

    public TextureRefProbe(GameObject owner)
        : base(owner) { }
}
