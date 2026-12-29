namespace SilkEngine.Rendering;

/// <summary>Records logical resources, passes and accesses before they are validated into a graph plan.</summary>
public sealed class RenderGraphBuilder
{
    private static int s_nextGraphId;
    private readonly int _graphId = Interlocked.Increment(ref s_nextGraphId);
    private readonly List<GraphResourceEntry> _resources = new();
    private readonly List<GraphResourceUse> _uses = new();
    private readonly Dictionary<GraphResourceKey, GraphResourceEntry> _byKey = new();
    private readonly SortedDictionary<int, RenderPassId> _passes = new();

    /// <summary>Registers a pass at an order index that is unique within the graph.</summary>
    public void RegisterPass(RenderPassId passId, int orderIndex)
    {
        if (_passes.ContainsKey(orderIndex))
            throw new InvalidOperationException($"Order index {orderIndex} is already occupied.");
        if (_passes.Values.Contains(passId))
            throw new InvalidOperationException($"Pass '{passId}' is already registered.");
        _passes.Add(orderIndex, passId);
    }

    /// <summary>Declares a graph-owned logical resource that must be written before it is read.</summary>
    public void CreateTransient(GraphResourceKey key, GraphResourceDescription description) =>
        AddResource(key, description, imported: null);

    /// <summary>Declares a resource backed by an existing render handle; the graph never owns or releases it.</summary>
    public void Import(GraphResourceKey key, RenderHandle handle, GraphResourceDescription description)
    {
        if (!handle.IsValid)
            throw new ArgumentException("Imported RenderHandle must be valid.", nameof(handle));
        AddResource(key, description, handle);
    }

    /// <summary>Declares that a pass reads a resource described by <paramref name="expectedDescription"/>.</summary>
    public void Read(RenderPassId passId, int orderIndex, GraphResourceKey key,
        GraphResourceDescription expectedDescription) =>
        DeclareAccess(passId, orderIndex, key, GraphAccess.Read, expectedDescription);

    /// <summary>Declares that a pass writes a resource, initializing it with the load action.</summary>
    public void Write(RenderPassId passId, int orderIndex, GraphResourceKey key,
        GraphLoadAction loadAction = GraphLoadAction.DontCare) =>
        DeclareAccess(passId, orderIndex, key, GraphAccess.Write, loadAction: loadAction);

    /// <summary>Declares that a pass reads and writes a resource, initialized by the load action.</summary>
    public void ReadWrite(RenderPassId passId, int orderIndex, GraphResourceKey key,
        GraphResourceDescription expectedDescription, GraphLoadAction loadAction = GraphLoadAction.Load) =>
        DeclareAccess(passId, orderIndex, key, GraphAccess.ReadWrite, expectedDescription, loadAction);

    /// <summary>
    /// Declares that this pass reads the latest color resource written by an earlier-configured pass.
    /// </summary>
    /// <returns>The selected upstream color resource.</returns>
    public GraphResourceKey ReadLatestColor(RenderPassId passId, int orderIndex)
    {
        for (int i = _uses.Count - 1; i >= 0; i--)
        {
            GraphResourceUse use = _uses[i];
            if (use.Access is not (GraphAccess.Write or GraphAccess.ReadWrite))
                continue;
            if (!_byKey.TryGetValue(use.Key, out GraphResourceEntry? resource))
                continue;
            if (resource.Description.Kind is not (GraphResourceKind.ColorTexture or GraphResourceKind.RenderTarget))
                continue;
            Read(passId, orderIndex, use.Key, resource.Description);
            return use.Key;
        }

        throw new InvalidOperationException(
            $"Pass '{passId}' has no earlier color output to read."
        );
    }

    /// <summary>Records one resource access for a pass; compilation validates it against registrations and ordering.</summary>
    public void DeclareAccess(RenderPassId passId, int orderIndex, GraphResourceKey key,
        GraphAccess access, GraphResourceDescription? expectedDescription = null,
        GraphLoadAction? loadAction = null)
    {
        _uses.Add(new GraphResourceUse(passId, orderIndex, key, access, expectedDescription, loadAction));
    }

    /// <summary>Validates the accumulated declarations and returns the ordered pass and resource plan.</summary>
    public RenderGraphPlan Compile() =>
        RenderGraphCompiler.Compile(_graphId, _resources, _byKey, _passes, _uses);

    private void AddResource(GraphResourceKey key, GraphResourceDescription description, RenderHandle? imported)
    {
        if (string.IsNullOrWhiteSpace(key.Owner) || string.IsNullOrWhiteSpace(key.Name))
            throw new ArgumentException("Graph resource key must have an owner and name.", nameof(key));
        bool dynamicRenderTarget =
            imported is null
            && description.Kind == GraphResourceKind.RenderTarget
            && description.Width == 0
            && description.Height == 0;
        bool invalidExtent =
            description.Width < 0
            || description.Height < 0
            || (description.Width == 0) != (description.Height == 0)
            || (!dynamicRenderTarget && (description.Width <= 0 || description.Height <= 0));
        if (invalidExtent || description.SampleCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(description));
        bool formatMatchesKind = description.Kind switch
        {
            GraphResourceKind.ColorTexture => description.Format == GraphPixelFormat.Rgba8,
            GraphResourceKind.DepthTexture => description.Format == GraphPixelFormat.Depth32,
            GraphResourceKind.RenderTarget => description.Format == GraphPixelFormat.Rgba8,
            _ => false,
        };
        if (!formatMatchesKind)
            throw new ArgumentException("Graph resource kind and format are incompatible.", nameof(description));
        if (_byKey.ContainsKey(key))
            throw new InvalidOperationException($"Graph resource '{key.Owner}/{key.Name}' is already defined.");
        var entry = new GraphResourceEntry(key, _resources.Count, description, imported);
        _resources.Add(entry);
        _byKey.Add(key, entry);
    }
}
