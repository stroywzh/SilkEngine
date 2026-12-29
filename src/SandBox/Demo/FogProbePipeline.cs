using SilkEngine;
using SilkEngine.Rendering;

namespace SandBox;

/// <summary>Project-owned frame input used only by the fog probe.</summary>
internal readonly record struct FogProbeInput(float Density);

/// <summary>Project pipeline consuming a custom typed frame input without changing the engine.</summary>
internal sealed class FogProbePipeline : RenderPipelineBase
{
    private int _width;
    private int _height;

    public override string Name => "Fog Probe Pipeline";

    public void DeclareInputs(FrameInputRegistration inputs) =>
        inputs.Require<FogProbeInput>(Name);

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
        ReadOnlySpan<FogProbeInput> fog = context.Inputs.Read<FogProbeInput>();
        float density = fog.Length == 0 ? 0f : fog[0].Density;
        var window = new RenderTargetHandle(0);
        var bind = new BindRenderTargetCommand(window);
        commands.Record(in bind);
        var viewport = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in viewport);
        var clear = new ClearColorCommand(window, new Color(density, density * 0.5f, 0.25f, 1f));
        commands.Record(in clear);
    }
}
