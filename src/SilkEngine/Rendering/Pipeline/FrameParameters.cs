namespace SilkEngine.Rendering;

internal interface IFrameParameterSlot
{
    Type ValueType { get; }
    bool HasValue { get; }
    IFrameParameterSlot CreateEmpty();
    void Reset();
}

internal sealed class FrameParameterSlot<T> : IFrameParameterSlot
{
    internal T Value = default!;
    public Type ValueType => typeof(T);
    public bool HasValue { get; private set; }

    internal void Set(T value)
    {
        Value = value;
        HasValue = true;
    }

    public IFrameParameterSlot CreateEmpty() => new FrameParameterSlot<T>();

    public void Reset()
    {
        Value = default!;
        HasValue = false;
    }
}

internal sealed class FrameParameterSchema(
    Dictionary<FrameParameterIdentity, int> indexes,
    IFrameParameterSlot[] slots)
{
    internal FrameParameters CreateStore() => new(
        new Dictionary<FrameParameterIdentity, int>(indexes),
        slots.Select(static slot => slot.CreateEmpty()).ToArray());
}

internal sealed class PassParameterSchemaBuilder
{
    private readonly List<FrameParameterUse> _uses = new();

    internal void Produces<T>(RenderPassId passId, int orderIndex, FrameParameterKey<T> key)
    {
        ValidateKey(key);
        _uses.Add(new FrameParameterUse(passId, orderIndex, key.Identity, typeof(T),
            Produces: true, Slot: new FrameParameterSlot<T>()));
    }

    internal void Consumes<T>(RenderPassId passId, int orderIndex, FrameParameterKey<T> key)
    {
        ValidateKey(key);
        _uses.Add(new FrameParameterUse(passId, orderIndex, key.Identity, typeof(T),
            Produces: false, Slot: null));
    }

    private static void ValidateKey<T>(FrameParameterKey<T> key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key.Owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.Name);
    }

    internal FrameParameterSchema Build()
    {
        var indexes = new Dictionary<FrameParameterIdentity, int>();
        var slots = new List<IFrameParameterSlot>();
        foreach (var group in _uses.GroupBy(static use => use.Identity))
        {
            FrameParameterUse[] uses = group.ToArray();
            if (uses.Select(static use => use.ValueType).Distinct().Count() != 1)
                throw new InvalidOperationException($"Parameter key '{group.Key}' was registered with multiple types.");

            FrameParameterUse[] producers = uses.Where(static use => use.Produces).ToArray();
            if (producers.Length != 1)
                throw new InvalidOperationException($"Parameter key '{group.Key}' requires exactly one producer.");

            FrameParameterUse producer = producers[0];
            foreach (FrameParameterUse consumer in uses.Where(static use => !use.Produces))
                if (producer.OrderIndex >= consumer.OrderIndex)
                    throw new InvalidOperationException($"Producer for '{group.Key}' must precede its consumer.");

            indexes.Add(group.Key, slots.Count);
            slots.Add(producer.Slot!);
        }
        return new FrameParameterSchema(indexes, slots.ToArray());
    }
}

internal readonly record struct FrameParameterUse(
    RenderPassId PassId,
    int OrderIndex,
    FrameParameterIdentity Identity,
    Type ValueType,
    bool Produces,
    IFrameParameterSlot? Slot);

/// <summary>Per-frame storage for declared typed parameters; values are cleared at frame boundaries.</summary>
public sealed class FrameParameters
{
    private readonly Dictionary<FrameParameterIdentity, int> _indexes;
    private readonly IFrameParameterSlot[] _slots;

    internal FrameParameters(Dictionary<FrameParameterIdentity, int> indexes, IFrameParameterSlot[] slots)
    {
        _indexes = indexes;
        _slots = slots;
    }

    /// <summary>Stores the value of a declared parameter for the current frame.</summary>
    public void Set<T>(FrameParameterKey<T> key, T value)
    {
        FrameParameterSlot<T> slot = GetSlot<T>(key);
        slot.Set(value);
    }

    /// <summary>Reads the value written for a declared parameter this frame; throws <see cref="InvalidOperationException"/> when unwritten.</summary>
    public T Get<T>(FrameParameterKey<T> key)
    {
        FrameParameterSlot<T> slot = GetSlot<T>(key);
        if (!slot.HasValue)
            throw new InvalidOperationException($"Frame parameter '{key.Owner}/{key.Name}' has no value this frame.");
        return slot.Value;
    }

    /// <summary>Clears every stored value, marking all parameters as unwritten.</summary>
    public void ResetFrame()
    {
        foreach (IFrameParameterSlot slot in _slots)
            slot.Reset();
    }

    private FrameParameterSlot<T> GetSlot<T>(FrameParameterKey<T> key)
    {
        if (!_indexes.TryGetValue(key.Identity, out int index))
            throw new KeyNotFoundException($"Frame parameter '{key.Owner}/{key.Name}' is not in this schema.");
        return _slots[index] as FrameParameterSlot<T>
            ?? throw new InvalidOperationException($"Frame parameter '{key.Owner}/{key.Name}' has a type mismatch.");
    }
}
