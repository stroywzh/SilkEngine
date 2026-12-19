namespace SilkEngine.Rendering;

/// <summary>Stable identity of a render pass, formed by its owner and name.</summary>
public readonly record struct RenderPassId
{
    /// <summary>Creates a pass identity; owner and name must be non-blank.</summary>
    public RenderPassId(string owner, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Owner = owner;
        Name = name;
    }

    /// <summary>Gets the namespace that owns the pass identity.</summary>
    public string Owner { get; }

    /// <summary>Gets the pass name within its owner.</summary>
    public string Name { get; }
}
