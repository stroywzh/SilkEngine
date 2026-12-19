namespace SilkEngine.Rendering;

internal readonly record struct FrameParameterIdentity(string Owner, string Name);

/// <summary>Typed key for one frame-local parameter, identified by its owner and name.</summary>
public readonly record struct FrameParameterKey<T>
{
    /// <summary>Creates a parameter key; owner and name must be non-blank.</summary>
    public FrameParameterKey(string owner, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Owner = owner;
        Name = name;
    }

    /// <summary>Gets the namespace that owns the parameter key.</summary>
    public string Owner { get; }

    /// <summary>Gets the parameter name within its owner.</summary>
    public string Name { get; }

    internal FrameParameterIdentity Identity => new(Owner, Name);
}
