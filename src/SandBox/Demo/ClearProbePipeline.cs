using SilkEngine;
using SilkEngine.Rendering;

namespace SandBox;

/// <summary>Project-side clear-only pipeline used to compare the OpenGL and Vulkan present paths.</summary>
internal sealed class ClearProbePipeline : RenderPipelineBase
{
    private int _width;
    private int _height;

    public override string Name => "Clear Probe Pipeline";

    protected override void OnInitializeCore() { }

    protected override void OnResize(int width, int height)
    {
        _width = width;
        _height = height;
    }

    protected override void RecordCommands(ICommandBuffer commands, FrameContext context)
    {
        if (_width <= 0 || _height <= 0)
            return;
        var window = new RenderTargetHandle(0);
        var bind = new BindRenderTargetCommand(window);
        commands.Record(in bind);
        var viewport = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in viewport);
        var clear = new ClearColorCommand(window, new Color(0.25f, 0.5f, 0.75f, 1f));
        commands.Record(in clear);
    }
}
