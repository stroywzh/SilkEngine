namespace SilkEngine.Rendering;

/// <summary>Declares the typed frame parameters and graph resources used by one configured pass.</summary>
public sealed class PassConfigurationBuilder
{
    private readonly RenderPassId _passId;
    private readonly int _orderIndex;
    private readonly PassParameterSchemaBuilder _parameters;
    private readonly RenderGraphBuilder? _graph;

    internal PassConfigurationBuilder(RenderPassId passId, int orderIndex,
        PassParameterSchemaBuilder parameters)
    {
        _passId = passId;
        _orderIndex = orderIndex;
        _parameters = parameters;
    }

    internal PassConfigurationBuilder(RenderPassId id, int order,
        PassParameterSchemaBuilder parameters, RenderGraphBuilder graph)
        : this(id, order, parameters)
    {
        _graph = graph;
        graph.RegisterPass(id, order);
    }

    /// <summary>Declares that this pass writes the parameter every frame.</summary>
    public void Produces<T>(FrameParameterKey<T> key) =>
        _parameters.Produces(_passId, _orderIndex, key);

    /// <summary>Declares that this pass reads the parameter after its single producer.</summary>
    public void Consumes<T>(FrameParameterKey<T> key) =>
        _parameters.Consumes(_passId, _orderIndex, key);

    /// <summary>Declares a graph-owned logical resource that must be written before any pass reads it.</summary>
    public void CreateTransient(GraphResourceKey key, GraphResourceDescription description) =>
        RequireGraph().CreateTransient(key, description);

    /// <summary>Declares a resource backed by an existing render handle; the graph never owns or releases it.</summary>
    public void Import(GraphResourceKey key, RenderHandle handle, GraphResourceDescription description) =>
        RequireGraph().Import(key, handle, description);

    /// <summary>Declares that this pass reads the resource described by <paramref name="expected"/>.</summary>
    public void Read(GraphResourceKey key, GraphResourceDescription expected) =>
        RequireGraph().Read(_passId, _orderIndex, key, expected);

    /// <summary>Declares a read of the latest earlier color output and returns its resource key.</summary>
    public GraphResourceKey ReadLatestColor() =>
        RequireGraph().ReadLatestColor(_passId, _orderIndex);

    /// <summary>Declares that this pass writes the resource, initializing it with the load action.</summary>
    public void Write(GraphResourceKey key, GraphLoadAction loadAction = GraphLoadAction.DontCare) =>
        RequireGraph().Write(_passId, _orderIndex, key, loadAction);

    /// <summary>Declares that this pass reads and writes the resource, initialized by the load action.</summary>
    public void ReadWrite(GraphResourceKey key, GraphResourceDescription expected,
        GraphLoadAction loadAction = GraphLoadAction.Load) =>
        RequireGraph().ReadWrite(_passId, _orderIndex, key, expected, loadAction);

    private RenderGraphBuilder RequireGraph() => _graph
        ?? throw new InvalidOperationException("This builder has no RenderGraph configuration.");
}
