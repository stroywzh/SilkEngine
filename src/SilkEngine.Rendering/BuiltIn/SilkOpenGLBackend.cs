using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering.BuiltIn;

/// <summary>Silk.NET window/context factory and CPU command consumer, driven by one render thread.</summary>
/// <remarks>
/// Window, GL context and presentation are owned by the device created in <see cref="CreateDevice"/>
/// the backend keeps only the factory and the command queue. The device also provides the presentation
/// surface exposed through <see cref="IRenderBackend.Surface"/>.
/// </remarks>
public sealed class SilkOpenGLBackend : RenderBackendBase
{
    /// <summary>Creates the OpenGL backend with an optional project-supplied render resource table.</summary>
    public SilkOpenGLBackend()
        : base(BuiltInRenderAssets.CreateBindingTable()) { }

    /// <inheritdoc />
    public override string Name => "Silk.NET OpenGL";

    // /// <inheritdoc />
    // public override IRenderResourceTable Assets => _assets;

    /// <inheritdoc />
    public override void PrepareAssets() => Assets.Drain(RequireDevice());

    /// <inheritdoc />
    protected override void OnDisposeCore()
    {
        if (Device is { } device)
            Assets.Dispose(device);
        base.OnDisposeCore();
    }

    // Override template (kept as a comment, not code): an implementation assembly that
    // declares [RenderCommand] structs gets a populated RenderCommandTable; before the first command it
    // gets an empty one, so this override always compiles:
    //
    //   protected override bool Dispatch(byte id, ReadOnlySpan<byte> payload, ref CommandContext ctx) =>
    //       RenderCommandTable.TryDispatch(id, payload, ref ctx) || base.Dispatch(id, payload, ref ctx);
    //
    // Recording uses the generated assembly-local RenderCommandRecorder.Record(buffer, in command)
    // (not an extension method, which would collide with the engine's extensions across assemblies).

    /// <summary>Creates the window, its GL context and the device that owns both.</summary>
    /// <returns>The created device; the backend disposes it.</returns>
    protected override IRenderDevice CreateDevice()
    {
        var options = WindowOptions.Default;
        options.Size = Application.WindowInitialSize.ToSilk();
        options.FramesPerSecond = 0;
        options.ShouldSwapAutomatically = false;
        options.VSync = true;

        // The built-in 3D path clears and tests depth every frame, so the window must own a depth buffer.
        options.PreferredDepthBufferBits = 24;

        var window = Window.Create(options);
        try
        {
            window.Initialize();
            window.GLContext!.MakeCurrent();
            var gl = window.CreateOpenGL();
            try
            {
                return new OpenGLDevice(window, gl);
            }
            catch
            {
                gl.Dispose();
                throw;
            }
        }
        catch
        {
            window.Dispose();
            throw;
        }
    }
}

internal static class SilkVector2DConversions
{
    internal static Vector2D<int> ToSilk(this Vector2Int value) => new(value.X, value.Y);

    internal static Vector2Int ToVector2Int(this Vector2D<int> value) => new(value.X, value.Y);
}
