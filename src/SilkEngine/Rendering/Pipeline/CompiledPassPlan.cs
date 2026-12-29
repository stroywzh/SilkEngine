using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Executable plan that records the configured passes in order for one frame.</summary>
public sealed class CompiledPassPlan : IDisposable
{
    private readonly PassEntry<IRenderPass>[] _passes;
    private readonly FrameParameters _parameters;
    private readonly RenderGraphPlan _graphPlan;

    internal CompiledPassPlan(PassEntry<IRenderPass>[] passes,
        FrameParameters parameters, RenderGraphPlan graphPlan)
    {
        _passes = passes;
        _parameters = parameters;
        _graphPlan = graphPlan;
    }

    internal RenderGraphPlan GraphPlan => _graphPlan;

    /// <summary>Releases resources owned by disposable passes in reverse execution order.</summary>
    public void Dispose()
    {
        for (int i = _passes.Length - 1; i >= 0; i--)
        {
            if (_passes[i].Value is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    /// <summary>Records one frame: clears frame parameters, executes passes in order, and invalidates graph handles when done.</summary>
    public void Record(
        in FrameContext frame,
        ICommandBuffer commands,
        IRenderResourceTable assetBindings,
        IRenderGraphResourceResolver? resourceResolver = null
    )
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(assetBindings);
        _parameters.ResetFrame();
        using RenderGraphFrameScope frameScope = _graphPlan.BeginFrame(frame.FrameIndex);
        try
        {
            var context = new RenderPassContext(
                frame,
                commands,
                _parameters,
                frameScope,
                assetBindings,
                resourceResolver
            );
            foreach (PassEntry<IRenderPass> entry in _passes)
                entry.Value.Execute(context);
        }
        finally
        {
            _parameters.ResetFrame();
        }
    }
}
