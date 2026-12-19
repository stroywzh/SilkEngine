using SilkEngine.Asset;

namespace SilkEngine.Rendering;

/// <summary>Owns the device render targets materialized for transient graph resources.</summary>
internal sealed class RenderGraphRenderTargetPool : IRenderGraphResourceResolver, IDisposable
{
    private readonly IRenderDevice _device;
    private readonly Dictionary<GraphResourceKey, Entry> _targets = new();
    private bool _disposed;

    internal RenderGraphRenderTargetPool(IRenderDevice device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
    }

    internal void BeginFrame(CompiledPassPlan plan, int drawableWidth, int drawableHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(plan);
        if (drawableWidth <= 0 || drawableHeight <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(drawableWidth),
                "A positive drawable size is required to materialize graph render targets."
            );

        var active = new HashSet<GraphResourceKey>();
        foreach (GraphResourceKey key in plan.GraphPlan.TransientResources)
        {
            if (
                !plan.GraphPlan.TryGetResourceDescription(key, out GraphResourceDescription description)
                || description.Kind != GraphResourceKind.RenderTarget
            )
                continue;

            active.Add(key);
            EnsureTarget(key, description, drawableWidth, drawableHeight);
        }

        List<GraphResourceKey>? stale = null;
        foreach (GraphResourceKey key in _targets.Keys)
            if (!active.Contains(key))
                (stale ??= new List<GraphResourceKey>()).Add(key);

        if (stale is not null)
        {
            foreach (GraphResourceKey key in stale)
            {
                _device.DestroyRenderTarget(_targets[key].Handle);
                _targets.Remove(key);
            }
        }
    }

    public RenderTargetHandle GetRenderTarget(GraphResourceKey key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _targets.TryGetValue(key, out Entry entry)
            ? entry.Handle
            : throw new InvalidOperationException(
                $"Graph resource '{key.Owner}/{key.Name}' has no materialized render target."
            );
    }

    public TextureHandle GetTexture(GraphResourceKey key) =>
        _device.GetRenderTargetColorTexture(GetRenderTarget(key));

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (Entry entry in _targets.Values)
            _device.DestroyRenderTarget(entry.Handle);
        _targets.Clear();
    }

    private void EnsureTarget(
        GraphResourceKey key,
        GraphResourceDescription description,
        int drawableWidth,
        int drawableHeight
    )
    {
        if (description.SampleCount != 1)
            throw new NotSupportedException(
                $"Graph render target '{key.Owner}/{key.Name}' uses sample count {description.SampleCount}; only single-sample targets are implemented."
            );

        int width = description.Width == 0 ? drawableWidth : description.Width;
        int height = description.Height == 0 ? drawableHeight : description.Height;
        var targetDescription = new RenderTargetDesc(
            width,
            height,
            TextureFormat.RGBA32,
            TextureColorSpace.Linear,
            HasDepth: true,
            SampleCount: 1
        );

        if (_targets.TryGetValue(key, out Entry existing))
        {
            if (existing.Description == targetDescription)
                return;
            _device.DestroyRenderTarget(existing.Handle);
            _targets.Remove(key);
        }

        RenderTargetHandle handle = _device.CreateRenderTarget(targetDescription);
        _targets.Add(key, new Entry(targetDescription, handle));
    }

    private readonly record struct Entry(RenderTargetDesc Description, RenderTargetHandle Handle);
}
