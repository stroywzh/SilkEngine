namespace SilkEngine.Rendering;

internal sealed record PassEntry<T>(RenderPassId Id, int OrderIndex, T Value, bool CanRemove)
    where T : class;

internal sealed class PassRegistry<T>
    where T : class
{
    private readonly Dictionary<RenderPassId, PassEntry<T>> _byId = new();
    private readonly SortedDictionary<int, PassEntry<T>> _byOrder = new();

    internal IEnumerable<PassEntry<T>> Ordered => _byOrder.Values;

    internal void Add(RenderPassId id, int orderIndex, T value, bool canRemove = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (_byId.ContainsKey(id))
            throw new InvalidOperationException($"Pass '{id}' is already registered.");
        if (_byOrder.ContainsKey(orderIndex))
            throw new InvalidOperationException($"Order index {orderIndex} is already occupied.");

        var entry = new PassEntry<T>(id, orderIndex, value, canRemove);
        _byId.Add(id, entry);
        _byOrder.Add(orderIndex, entry);
    }

    internal void Replace(RenderPassId id, T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!_byId.TryGetValue(id, out var old))
            throw new KeyNotFoundException($"Pass '{id}' is not registered.");

        var replacement = old with { Value = value };
        _byId[id] = replacement;
        _byOrder[old.OrderIndex] = replacement;
    }

    internal void Move(RenderPassId id, int newOrderIndex)
    {
        if (!_byId.TryGetValue(id, out var old))
            throw new KeyNotFoundException($"Pass '{id}' is not registered.");
        if (_byOrder.ContainsKey(newOrderIndex))
            throw new InvalidOperationException($"Order index {newOrderIndex} is already occupied.");

        _byOrder.Remove(old.OrderIndex);
        var moved = old with { OrderIndex = newOrderIndex };
        _byId[id] = moved;
        _byOrder.Add(newOrderIndex, moved);
    }

    internal bool Remove(RenderPassId id)
    {
        if (!_byId.TryGetValue(id, out var entry))
            return false;
        if (!entry.CanRemove)
            throw new InvalidOperationException($"Pass '{id}' is required and cannot be removed.");
        _byId.Remove(id);
        _byOrder.Remove(entry.OrderIndex);
        return true;
    }
}
