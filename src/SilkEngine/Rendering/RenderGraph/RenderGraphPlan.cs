namespace SilkEngine.Rendering;

/// <summary>Immutable compiled graph plan: pass order, imported handles and transient resource keys.</summary>
public sealed class RenderGraphPlan
{
    internal RenderGraphPlan(int graphId, RenderPassId[] passOrder,
        RenderHandle[] importedHandles, GraphResourceKey[] transientResources,
        Dictionary<GraphResourceKey, int> resourceIndexes,
        Dictionary<GraphResourceKey, RenderHandle> importedByKey,
        Dictionary<GraphResourceKey, GraphResourceDescription> descriptions)
    {
        GraphId = graphId;
        PassOrder = passOrder;
        ImportedHandles = importedHandles;
        TransientResources = transientResources;
        _resourceIndexes = resourceIndexes;
        _importedByKey = importedByKey;
        _descriptions = descriptions;
    }

    private readonly Dictionary<GraphResourceKey, int> _resourceIndexes;
    private readonly Dictionary<GraphResourceKey, RenderHandle> _importedByKey;
    private readonly Dictionary<GraphResourceKey, GraphResourceDescription> _descriptions;

    /// <summary>Gets the identifier of the builder that produced this plan.</summary>
    public int GraphId { get; }

    /// <summary>Gets pass identities in ascending order index.</summary>
    public IReadOnlyList<RenderPassId> PassOrder { get; }

    /// <summary>Gets externally owned render handles imported into the graph; the graph never releases them.</summary>
    public IReadOnlyList<RenderHandle> ImportedHandles { get; }

    /// <summary>Gets keys of logical graph resources that have no external handle.</summary>
    public IReadOnlyList<GraphResourceKey> TransientResources { get; }

    /// <summary>Starts a frame scope that issues logical handles for the given frame index.</summary>
    public RenderGraphFrameScope BeginFrame(ulong frameIndex) =>
        new(GraphId, frameIndex, _resourceIndexes, _importedByKey);

    internal bool TryGetResourceDescription(
        GraphResourceKey key,
        out GraphResourceDescription description
    ) => _descriptions.TryGetValue(key, out description);
}
