namespace SilkEngine.Rendering;

/// <summary>Stable key naming a logical graph resource within a graph plan.</summary>
public readonly record struct GraphResourceKey
{
    /// <summary>Creates a resource key; owner and name must be non-blank.</summary>
    public GraphResourceKey(string owner, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Owner = owner;
        Name = name;
    }

    /// <summary>Gets the namespace that owns the resource key.</summary>
    public string Owner { get; }

    /// <summary>Gets the resource name within its owner.</summary>
    public string Name { get; }
}
