namespace SilkEngine.Rendering;

/// <summary>Frame-scoped view of a compiled graph; handles are value identities, not issuance tokens.</summary>
/// <remarks>Disposing makes <see cref="IsValid"/> return false for every handle and later queries throw <see cref="ObjectDisposedException"/>. A live scope accepts any handle whose graph id, frame index and resource index match its own declared resources, regardless of who constructed it; a recreated scope for the same plan and frame index therefore matches earlier handle values again.</remarks>
public sealed class RenderGraphFrameScope : IDisposable
{
    private readonly int _graphId;
    private readonly ulong _frameIndex;
    private readonly Dictionary<GraphResourceKey, int> _indexes;
    private readonly Dictionary<GraphResourceKey, RenderHandle> _imported;
    private bool _disposed;

    internal RenderGraphFrameScope(int graphId, ulong frameIndex,
        Dictionary<GraphResourceKey, int> indexes,
        Dictionary<GraphResourceKey, RenderHandle> imported)
    {
        _graphId = graphId;
        _frameIndex = frameIndex;
        _indexes = indexes;
        _imported = imported;
    }

    /// <summary>Gets the logical handle for a declared resource in this frame.</summary>
    public GraphResourceHandle GetResource(GraphResourceKey key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_indexes.TryGetValue(key, out int index))
            throw new KeyNotFoundException($"Graph resource '{key.Owner}/{key.Name}' is not declared.");
        return new GraphResourceHandle(_graphId, _frameIndex, index);
    }

    /// <summary>Gets the external render handle imported for a resource, when one exists.</summary>
    public bool TryGetImportedHandle(GraphResourceKey key, out RenderHandle handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _imported.TryGetValue(key, out handle);
    }

    /// <summary>Returns true when this scope is live and the handle's graph id, frame index and resource index match a declared resource; the handle's origin is not tracked.</summary>
    public bool IsValid(GraphResourceHandle handle) =>
        !_disposed && handle.GraphId == _graphId && handle.FrameIndex == _frameIndex
        && _indexes.Values.Contains(handle.Index);

    /// <summary>Ends this scope; <see cref="IsValid"/> then returns false and further queries throw <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose() => _disposed = true;
}
