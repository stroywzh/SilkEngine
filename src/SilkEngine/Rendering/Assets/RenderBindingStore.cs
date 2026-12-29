using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Rendering.Assets;

/// <summary>Slot, free-slot, generation and handle mapping of the render binding table.</summary>
/// <remarks>
/// All state access is guarded by the gate shared with the owning table and its upload scheduler, preserving the
/// table's single-lock concurrency model. Slot retirement is centralized in <see cref="RetireSlot"/>, so every
/// removal path (by asset, by handle, or teardown) advances the generation and returns the slot to the free list
/// exactly once.
/// </remarks>
internal sealed class RenderBindingStore
{
    private readonly object _gate;
    private readonly List<BindingSlot> _slots = new();
    private readonly List<int> _freeSlots = new();
    private readonly Dictionary<AssetHandle, RenderHandle> _handles = new();
    private int _boundCount;

    internal RenderBindingStore(object gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        _gate = gate;
    }

    /// <summary>Number of handles currently bound.</summary>
    internal int BoundCount
    {
        get
        {
            lock (_gate)
                return _boundCount;
        }
    }

    /// <summary>True while <paramref name="handle"/> refers to a live binding.</summary>
    internal bool IsValid(RenderHandle handle)
    {
        lock (_gate)
            return TryGetSlot(handle, out BindingSlot slot) && slot.Binding is not null;
    }

    /// <summary>Gets the live binding behind <paramref name="handle"/>.</summary>
    internal bool TryGetBinding<T>(RenderHandle handle, out T binding)
        where T : class, IRuntimeBinding
    {
        lock (_gate)
        {
            if (TryGetSlot(handle, out BindingSlot slot) && slot.Binding is T typed)
            {
                binding = typed;
                return true;
            }
        }

        binding = null!;
        return false;
    }

    /// <summary>Gets the live binding for <paramref name="assetHandle"/>.</summary>
    internal bool TryGetBinding<T>(AssetHandle assetHandle, out T binding)
        where T : class, IRuntimeBinding
    {
        if (assetHandle is null || !assetHandle.IsValid)
        {
            binding = null!;
            return false;
        }

        lock (_gate)
        {
            if (
                _handles.TryGetValue(assetHandle, out RenderHandle handle)
                && TryGetSlot(handle, out BindingSlot slot)
                && slot.Binding is T typed
            )
            {
                binding = typed;
                return true;
            }
        }

        binding = null!;
        return false;
    }

    /// <summary>Appends every live binding of type <typeparamref name="T"/> to <paramref name="destination"/>.</summary>
    internal int CollectBindings<T>(List<T> destination)
        where T : class, IRuntimeBinding
    {
        ArgumentNullException.ThrowIfNull(destination);

        int collected = 0;
        lock (_gate)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Binding is T typed)
                {
                    destination.Add(typed);
                    collected++;
                }
            }
        }

        return collected;
    }

    /// <summary>True when <paramref name="assetHandle"/> currently has a bound handle.</summary>
    internal bool IsBound(AssetHandle assetHandle)
    {
        lock (_gate)
            return _handles.ContainsKey(assetHandle);
    }

    /// <summary>Allocates a slot (or reuses a free one) and publishes the handle for <paramref name="assetHandle"/>.</summary>
    internal RenderHandle Add(AssetHandle assetHandle, IRuntimeBinding binding, bool owned)
    {
        ArgumentNullException.ThrowIfNull(binding);

        lock (_gate)
        {
            int index;
            if (_freeSlots.Count > 0)
            {
                index = _freeSlots[^1];
                _freeSlots.RemoveAt(_freeSlots.Count - 1);
            }
            else
            {
                index = _slots.Count;
                _slots.Add(new BindingSlot());
            }

            BindingSlot slot = _slots[index];
            slot.Generation = NextGeneration(slot.Generation);
            slot.Binding = binding;
            slot.Owned = owned;
            slot.Asset = assetHandle;

            var handle = new RenderHandle((uint)index, slot.Generation);
            _handles[assetHandle] = handle;
            _boundCount++;
            return handle;
        }
    }

    /// <summary>Retires the handle mapped to <paramref name="assetHandle"/>.</summary>
    internal bool TryRemoveByAsset(
        AssetHandle assetHandle,
        out RenderHandle handle,
        out IRuntimeBinding binding,
        out bool owned
    )
    {
        lock (_gate)
        {
            if (!_handles.Remove(assetHandle, out handle) || !TryGetSlot(handle, out BindingSlot slot))
            {
                binding = null!;
                owned = false;
                return false;
            }

            binding = slot.Binding!;
            owned = slot.Owned;
            RetireSlot((int)handle.Slot, slot);
            return true;
        }
    }

    /// <summary>Retires the binding behind <paramref name="handle"/> and its asset mapping.</summary>
    internal bool TryTakeByHandle(
        RenderHandle handle,
        out AssetHandle assetHandle,
        out IRuntimeBinding binding,
        out bool owned
    )
    {
        lock (_gate)
        {
            if (!TryGetSlot(handle, out BindingSlot slot))
            {
                assetHandle = AssetHandle<IAsset>.Invalid;
                binding = null!;
                owned = false;
                return false;
            }

            assetHandle = slot.Asset;
            binding = slot.Binding!;
            owned = slot.Owned;
            _handles.Remove(assetHandle);
            RetireSlot((int)handle.Slot, slot);
            return true;
        }
    }

    /// <summary>Retires every live slot for teardown and returns the bindings it removed.</summary>
    internal List<(AssetHandle Handle, IRuntimeBinding Binding, bool Owned)> TakeAll()
    {
        lock (_gate)
        {
            var removed = new List<(AssetHandle Handle, IRuntimeBinding Binding, bool Owned)>();
            for (int i = 0; i < _slots.Count; i++)
            {
                BindingSlot slot = _slots[i];
                if (slot.Binding is not { } binding)
                    continue;

                removed.Add((slot.Asset, binding, slot.Owned));
                RetireSlot(i, slot);
            }

            _handles.Clear();
            _boundCount = 0;
            return removed;
        }
    }

    // The single slot retirement entry: clears the slot, advances its generation and returns it to the free list.
    private void RetireSlot(int index, BindingSlot slot)
    {
        slot.Binding = null;
        slot.Owned = false;
        slot.Asset = AssetHandle<IAsset>.Invalid;
        slot.Generation = NextGeneration(slot.Generation);
        _freeSlots.Add(index);
        _boundCount--;
    }

    private bool TryGetSlot(RenderHandle handle, out BindingSlot slot)
    {
        slot = null!;
        if (!handle.IsValid)
            return false;

        int index = (int)handle.Slot;
        if (index < 0 || index >= _slots.Count)
            return false;

        BindingSlot candidate = _slots[index];
        if (candidate.Generation != handle.Generation || candidate.Binding is null)
            return false;

        slot = candidate;
        return true;
    }

    private static uint NextGeneration(uint generation) =>
        generation == uint.MaxValue ? 1u : generation + 1u;

    private sealed class BindingSlot
    {
        internal uint Generation;
        internal IRuntimeBinding? Binding;
        internal bool Owned;
        internal AssetHandle Asset = AssetHandle<IAsset>.Invalid;
    }
}
