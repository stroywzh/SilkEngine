
using SilkEngine.Asset;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering.BuiltIn;

/// <summary>
/// Legacy 2D demo pipeline: a texture carousel over the animated clear color with a debug triangle and a pulsing
/// debug viewport.
/// </summary>
/// <remarks>
/// This pipeline owns every demo-only resource and clock. It is selected explicitly by the sample host for its
/// legacy mode; <see cref="BuiltInPipeline"/> never creates these resources on the production scene path.
/// </remarks>
public sealed class LegacyDemoPipeline : RenderPipelineBase
{
    // PPT-style timing: 3 s display and a 0.5 s cross-fade per slide; adjust here for the demo.
    private const double SlideSeconds = 3.0;
    private const double FadeSeconds = 0.5;

    private double _elapsedSeconds;
    private double _carouselSeconds;
    private int _width;
    private int _height;
    private bool _fullViewport;
    private DebugTriangle.Resources _triangle;
    private bool _triangleReady;
    private TexturedQuad.Resources _quad;
    private bool _quadReady;
    private SrgbPresentProgram? _presentProgram;
    private RenderTargetHandle _renderTarget;
    private int _renderTargetWidth;
    private int _renderTargetHeight;
    private ConstantArena? _constants;
    private readonly RenderAssetBindingTable _bindings = BuiltInRenderAssets.CreateBindingTable();

    // Reused every frame so collecting bindings does not allocate.
    private readonly List<ITextureBinding> _textures = new();

    public override string Name => "Legacy 2D Demo Pipeline";

    // Resources are resolved through the table; the pipeline holds no asset objects.
    private IRenderResourceTable Table => _bindings;

    protected override void OnInitializeCore()
    {
        IRenderDevice device =
            Backend.Device
            ?? throw new InvalidOperationException($"{Name}: the backend has no device.");

        _triangle = DebugTriangle.Create(device);
        _triangleReady = true;

        _constants = new ConstantArena(device);
        _quad = TexturedQuad.Create(device);
        _presentProgram = SrgbPresentProgram.Create(device);
        _quadReady = true;
    }

    protected override void OnDisposeCore()
    {
        if (Backend.Device is not { } device)
            return;

        _bindings.Dispose(device);
        _presentProgram?.Dispose();
        _presentProgram = null;
        if (_renderTarget.Id != 0)
        {
            device.DestroyRenderTarget(_renderTarget);
            _renderTarget = default;
            _renderTargetWidth = 0;
            _renderTargetHeight = 0;
        }

        if (_constants is not null)
        {
            _constants.Dispose();
            _constants = null;
        }

        if (_quadReady)
        {
            _quadReady = false;
            TexturedQuad.Destroy(device, in _quad);
        }

        if (_triangleReady)
        {
            _triangleReady = false;
            DebugTriangle.Destroy(device, in _triangle);
        }
    }

    protected override void OnResize(int width, int height)
    {
        _width = width;
        _height = height;
        _fullViewport = false; // Size changed; the previous full-screen viewport no longer matches the framebuffer.

        if (Application.LogSetting.EnableRenderLog)
        {
            Log.Debug($"DEBUG pipeline resize -> {width}x{height}");
        }
    }

    protected override void RecordCommands(ICommandBuffer commands, FrameContext context)
    {
        if (_width <= 0 || _height <= 0)
            return;
        IRenderDevice device = Device;
        EnsureRenderTarget(device);
        _bindings.Drain(device);

        // One shared clock for every DEBUG consumer, advanced once per recorded frame.
        _elapsedSeconds = (_elapsedSeconds + Time.DeltaSeconds) % (EngineMath.PI * 2);
        _carouselSeconds += Time.DeltaSeconds;

        EnsureFullViewport(commands);

        RecordDebugClearColor(commands);

        _textures.Clear();
        Table.CollectBindings<ITextureBinding>(_textures);

        ConstantArena constants =
            _constants
            ?? throw new InvalidOperationException($"{Name} has no constant arena.");
        constants.BeginFrame(context.FrameIndex);
        RecordCarousel(commands);
        constants.Upload();

        RecordDebugViewport(commands);
        RecordWhiteTriangle(commands);
        RecordPresent(commands, device);
    }

    private void EnsureRenderTarget(IRenderDevice device)
    {
        if (
            _renderTarget.Id != 0
            && _renderTargetWidth == _width
            && _renderTargetHeight == _height
        )
            return;

        if (_renderTarget.Id != 0)
        {
            device.DestroyRenderTarget(_renderTarget);
            _renderTarget = default;
            _renderTargetWidth = 0;
            _renderTargetHeight = 0;
        }

        _renderTarget = device.CreateRenderTarget(
            new RenderTargetDesc(
                _width,
                _height,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: true,
                SampleCount: 1
            )
        );
        _renderTargetWidth = _width;
        _renderTargetHeight = _height;
    }

    private void RecordPresent(ICommandBuffer commands, IRenderDevice device)
    {
        var bindTarget = new BindRenderTargetCommand(
            new RenderTargetHandle(BuiltInRenderTargets.Window)
        );
        commands.Record(in bindTarget);
        var viewport = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in viewport);
        SrgbPresentProgram program =
            _presentProgram
            ?? throw new InvalidOperationException($"{Name} has no present program.");
        program.Record(commands, device.GetRenderTargetColorTexture(_renderTarget));
    }

    private void RecordCarousel(ICommandBuffer commands)
    {
        int count = _textures.Count;
        if (count == 0)
            return; // Nothing uploaded yet: the DEBUG triangle remains the only visible fallback.

        TexturedQuad.BindState(commands, in _quad);

        if (count == 1)
        {
            RecordSlide(commands, 0, 1f);
            return;
        }

        double period = SlideSeconds + FadeSeconds;
        double time = _carouselSeconds % (period * count);
        int index = (int)(time / period);
        double local = time - index * period;

        if (local < FadeSeconds)
        {
            float fade = (float)(local / FadeSeconds);
            RecordSlide(commands, (index + count - 1) % count, 1f - fade);
            RecordSlide(commands, index, fade);
            return;
        }

        RecordSlide(commands, index, 1f);
    }

    private void RecordSlide(ICommandBuffer commands, int index, float alpha)
    {
        if (_constants is null || index < 0 || index >= _textures.Count)
            return;

        ITextureBinding binding = _textures[index];
        DrawConstants2D constants = BuildContainConstants(binding.Width, binding.Height, alpha);
        ConstantRange range = _constants.Write(in constants);
        TexturedQuad.RecordDraw(commands, binding.Handle, range.Buffer, range.OffsetBytes);
    }

    private DrawConstants2D BuildContainConstants(int texWidth, int texHeight, float alpha)
    {
        if (_width <= 0 || _height <= 0 || texWidth <= 0 || texHeight <= 0)
            return new DrawConstants2D(1f, 1f, 0f, 0f, alpha, 1f, 1f, 1f);

        float viewAspect = (float)_width / _height;
        float textureAspect = (float)texWidth / texHeight;
        float halfX = MathF.Min(1f, textureAspect / viewAspect);
        float halfY = MathF.Min(1f, viewAspect / textureAspect);
        return new DrawConstants2D(halfX, halfY, 0f, 0f, alpha, 1f, 1f, 1f);
    }

    private void RecordWhiteTriangle(ICommandBuffer commands)
    {
        if (!_triangleReady)
            return;

        DebugTriangle.Record(commands, in _triangle);
    }

    private void EnsureFullViewport(ICommandBuffer commands)
    {
        if (_fullViewport || _width <= 0 || _height <= 0)
            return;

        var command = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in command);
        _fullViewport = true;
    }

    //DEBUG_Only
    private void RecordDebugViewport(ICommandBuffer commands)
    {
        if (_width <= 0 || _height <= 0)
            return;

        var scale = 0.5 + 0.5 * EngineMath.Sin((float)_elapsedSeconds); // 0.5 .. 1.0, always positive
        var viewWidth = EngineMath.Max(1, (int)(_width * scale));
        var viewHeight = EngineMath.Max(1, (int)(_height * scale));
        var x = (_width - viewWidth) / 2;
        var y = (_height - viewHeight) / 2;

        var command = new SetViewportCommand(x, y, viewWidth, viewHeight);
        commands.Record(in command);
        _fullViewport = false;
    }

    //DEBUG_Only
    private void RecordDebugClearColor(ICommandBuffer commands)
    {
        float t = (float)_elapsedSeconds;
        var color = ColorSpaceConversion.SrgbToLinear(
            new Color(
                0.5f + 0.5f * EngineMath.Sin(t),
                0.5f + 0.5f * EngineMath.Sin(t + 2f),
                0.5f + 0.5f * EngineMath.Sin(t + 4f),
                1f
            )
        );

        var command = new ClearColorCommand(_renderTarget, color);
        commands.Record(in command);
    }
}
