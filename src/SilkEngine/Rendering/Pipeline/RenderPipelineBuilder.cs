namespace SilkEngine.Rendering;

/// <summary>Collects render passes and builds an executable plan from their declarations.</summary>
public sealed class RenderPipelineBuilder
{
    private readonly PassRegistry<IRenderPass> _passes = new();

    /// <summary>Adds a pass at an order index unique within the builder; optional passes may be removed later.</summary>
    public void AddPass(RenderPassId id, int orderIndex, IRenderPass pass, bool canRemove = false) =>
        _passes.Add(id, orderIndex, pass, canRemove);

    /// <summary>Replaces the pass registered under an existing identity without changing its order index.</summary>
    public void ReplacePass(RenderPassId id, IRenderPass replacement) =>
        _passes.Replace(id, replacement);

    /// <summary>Moves a registered pass to an unoccupied order index.</summary>
    public void MovePass(RenderPassId id, int orderIndex) => _passes.Move(id, orderIndex);

    /// <summary>Removes an optional pass; returns false when the identity is not registered.</summary>
    public bool RemovePass(RenderPassId id) => _passes.Remove(id);

    /// <summary>Configures passes in order, validates parameters and graph resources, and returns the compiled plan.</summary>
    public CompiledPassPlan Build()
    {
        var schemaBuilder = new PassParameterSchemaBuilder();
        var graphBuilder = new RenderGraphBuilder();
        foreach (PassEntry<IRenderPass> entry in _passes.Ordered)
        {
            var configure = new PassConfigurationBuilder(entry.Id, entry.OrderIndex, schemaBuilder, graphBuilder);
            entry.Value.Configure(configure);
        }

        FrameParameterSchema schema = schemaBuilder.Build();
        RenderGraphPlan graphPlan = graphBuilder.Compile();
        return new CompiledPassPlan(_passes.Ordered.ToArray(), schema.CreateStore(), graphPlan);
    }
}
