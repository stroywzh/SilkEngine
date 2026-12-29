using Silk.NET.Core.Contexts;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using SilkEngine.Asset;


namespace SilkEngine.Rendering.BuiltIn;

/// <summary>GL command implementation: the only place that talks to the GL API for draw/state/resource work.</summary>
/// <remarks>
/// <para>
/// The device owns the initialized window and its GL context, keeps the GL objects it creates and
/// provides the presentation surface; every GL call stays on the device's render thread.
/// </para>
/// <para>
/// Resource scope is the minimum viable set: buffers, 2D RGBA8 textures, linked
/// shader programs and one pipeline state. Samplers, MRT, compute and indirect are out of scope.
/// Capabilities that are not implemented throw <see cref="NotSupportedException"/>.
/// </para>
/// </remarks>
internal sealed unsafe class OpenGLDevice : IRenderDevice, IRenderSurface
{
    // GL enums used for uniform-buffer binding; kept as literals so the device does not depend on
    // optional Silk.NET enum members.
    private const int GlUniformBufferOffsetAlignment = 0x8A34;
    private const int GlUniformBlockDataSize = 0x8A40;

    // Prototype shader: used when a draw happens without a pipeline state. The prototype
    // geometry itself lives in BuiltIn/DebugTriangle.cs and is bound by the pipeline.
    private const string PrototypeVertexShaderSource = """
        #version 330
        layout (location = 0) in vec2 aPosition;
        void main()
        {
            gl_Position = vec4(aPosition, 0.0, 1.0);
        }
        """;

    private const string PrototypeFragmentShaderSource = """
        #version 330
        out vec4 FragColor;
        void main()
        {
            FragColor = vec4(1.0, 1.0, 1.0, 1.0);
        }
        """;

    /// <summary>Allocation record of one buffer: what it is used for and how large it is.</summary>
    private readonly record struct BufferRecord(BufferUsage Usage, int SizeBytes);

    private readonly record struct RenderTargetRecord(
        uint Framebuffer,
        uint ColorTexture,
        uint DepthRenderbuffer,
        int Width,
        int Height
    );

    private readonly GL _gl;
    private readonly Dictionary<uint, BufferRecord> _buffers = new();
    private readonly Dictionary<uint, RenderTargetRecord> _renderTargets = new();
    private readonly HashSet<uint> _targetTextures = new();
    private readonly HashSet<uint> _textures = new();
    private readonly HashSet<uint> _shaders = new();
    private readonly Dictionary<uint, PipelineStateDesc> _pipelines = new();
    private uint _nextPipelineId = 1;
    private uint _nextRenderTargetId = 1;

    private readonly int _uniformBufferOffsetAlignment;

    private uint _userVertexArray;
    private uint _boundVertexBuffer;
    private IndexFormat _indexFormat = IndexFormat.UInt32;
    private PrimitiveType _topology = PrimitiveType.Triangles;
    private bool _depthWrite;

    private uint _prototypeProgram;
    private bool _hasPipelineState;
    private bool _disposed;

    private readonly IWindow _window;
    private readonly IGLContext _context;

    /// <summary>Creates the device around an initialized window and its GL API.</summary>
    /// <param name="window">Initialized window that owns the context.</param>
    /// <param name="gl">GL API entry point created from the same window.</param>
    internal OpenGLDevice(IWindow window, GL gl)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _context =
            window.GLContext
            ?? throw new InvalidOperationException("The window has no GL context.");
        _uniformBufferOffsetAlignment = Math.Max(
            1,
            _gl.GetInteger((GetPName)GlUniformBufferOffsetAlignment)
        );
    }

    // ───────────────────────── state / render target ─────────────────────────

    public RenderTargetHandle CreateRenderTarget(in RenderTargetDesc desc)
    {
        if (desc.Width <= 0)
            throw new ArgumentOutOfRangeException(nameof(desc), desc.Width, "Width must be positive.");
        if (desc.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(desc), desc.Height, "Height must be positive.");
        if (desc.ColorFormat != TextureFormat.RGBA32)
            throw new NotSupportedException($"Render target format {desc.ColorFormat} is not supported.");
        if (desc.SampleCount != 1)
            throw new NotSupportedException(
                $"Render target sample count {desc.SampleCount} is not supported."
            );

        int colorFormat =
            desc.ColorSpace == TextureColorSpace.SRGB
                ? (int)InternalFormat.Srgb8Alpha8
                : desc.ColorSpace == TextureColorSpace.Linear
                    ? (int)InternalFormat.Rgba8
                    : throw new ArgumentOutOfRangeException(
                        nameof(desc),
                        desc.ColorSpace,
                        "Unsupported render target color space."
                    );

        uint framebuffer = 0;
        uint colorTexture = 0;
        uint depthRenderbuffer = 0;
        try
        {
            framebuffer = _gl.GenFramebuffer();
            if (framebuffer == 0)
                throw new RenderDeviceException("glGenFramebuffers failed (id=0).");

            colorTexture = _gl.GenTexture();
            if (colorTexture == 0)
                throw new RenderDeviceException("glGenTextures failed (id=0).");

            _gl.BindTexture(TextureTarget.Texture2D, colorTexture);
            _gl.TexImage2D(
                TextureTarget.Texture2D,
                0,
                colorFormat,
                (uint)desc.Width,
                (uint)desc.Height,
                0,
                PixelFormat.Rgba,
                PixelType.UnsignedByte,
                (void*)0
            );
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureMinFilter,
                (int)GLEnum.Linear
            );
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureMagFilter,
                (int)GLEnum.Linear
            );
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureWrapS,
                (int)GLEnum.ClampToEdge
            );
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureWrapT,
                (int)GLEnum.ClampToEdge
            );

            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            _gl.FramebufferTexture2D(
                FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D,
                colorTexture,
                0
            );

            if (desc.HasDepth)
            {
                depthRenderbuffer = _gl.GenRenderbuffer();
                if (depthRenderbuffer == 0)
                    throw new RenderDeviceException("glGenRenderbuffers failed (id=0).");

                _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depthRenderbuffer);
                _gl.RenderbufferStorage(
                    RenderbufferTarget.Renderbuffer,
                    InternalFormat.DepthComponent24,
                    (uint)desc.Width,
                    (uint)desc.Height
                );
                _gl.FramebufferRenderbuffer(
                    FramebufferTarget.Framebuffer,
                    FramebufferAttachment.DepthAttachment,
                    RenderbufferTarget.Renderbuffer,
                    depthRenderbuffer
                );
            }

            GLEnum status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != GLEnum.FramebufferComplete)
                throw new RenderDeviceException(
                    $"Render target framebuffer is incomplete: {status}."
                );

            uint id = _nextRenderTargetId++;
            _renderTargets.Add(
                id,
                new RenderTargetRecord(
                    framebuffer,
                    colorTexture,
                    depthRenderbuffer,
                    desc.Width,
                    desc.Height
                )
            );
            _targetTextures.Add(colorTexture);
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            return new RenderTargetHandle(id);
        }
        catch
        {
            if (framebuffer != 0)
                _gl.DeleteFramebuffer(framebuffer);
            if (colorTexture != 0)
                _gl.DeleteTexture(colorTexture);
            if (depthRenderbuffer != 0)
                _gl.DeleteRenderbuffer(depthRenderbuffer);
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            throw;
        }
    }

    public void DestroyRenderTarget(RenderTargetHandle target)
    {
        if (!_renderTargets.Remove(target.Id, out RenderTargetRecord record))
            return;

        _targetTextures.Remove(record.ColorTexture);
        _gl.DeleteFramebuffer(record.Framebuffer);
        _gl.DeleteTexture(record.ColorTexture);
        if (record.DepthRenderbuffer != 0)
            _gl.DeleteRenderbuffer(record.DepthRenderbuffer);
    }

    public TextureHandle GetRenderTargetColorTexture(RenderTargetHandle target)
    {
        if (!_renderTargets.TryGetValue(target.Id, out RenderTargetRecord record))
            throw new ArgumentException("Unknown render target handle.", nameof(target));

        return new TextureHandle(record.ColorTexture);
    }

    internal byte[] ReadRenderTargetPixels(RenderTargetHandle target)
    {
        if (!_renderTargets.TryGetValue(target.Id, out RenderTargetRecord record))
            throw new ArgumentException("Unknown render target handle.", nameof(target));
        int width = record.Width;
        int height = record.Height;
        int rowBytes = width * 4;
        byte[] raw = new byte[rowBytes * height];
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, record.Framebuffer);
        _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
        fixed (byte* pixels = raw)
        {
            _gl.ReadPixels(
                0,
                0,
                (uint)width,
                (uint)height,
                (GLEnum)PixelFormat.Rgba,
                (GLEnum)PixelType.UnsignedByte,
                pixels
            );
        }
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        byte[] flipped = new byte[raw.Length];
        for (int y = 0; y < height; y++)
            System.Buffer.BlockCopy(raw, (height - 1 - y) * rowBytes, flipped, y * rowBytes, rowBytes);
        return flipped;
    }

    internal byte[] ReadWindowPixels()
    {
        var size = _window.FramebufferSize;
        int width = size.X;
        int height = size.Y;
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("The window framebuffer has no pixels.");
        int rowBytes = width * 4;
        byte[] raw = new byte[rowBytes * height];
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _gl.ReadBuffer(ReadBufferMode.Front);
        try
        {
            _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
            fixed (byte* pixels = raw)
            {
                _gl.ReadPixels(
                    0,
                    0,
                    (uint)width,
                    (uint)height,
                    (GLEnum)PixelFormat.Rgba,
                    (GLEnum)PixelType.UnsignedByte,
                    pixels
                );
            }
        }
        finally
        {
            _gl.ReadBuffer(ReadBufferMode.Back);
        }
        byte[] flipped = new byte[raw.Length];
        for (int y = 0; y < height; y++)
            System.Buffer.BlockCopy(raw, (height - 1 - y) * rowBytes, flipped, y * rowBytes, rowBytes);
        return flipped;
    }

    internal void ResizeWindow(int width, int height) =>
        _window.Size = new Silk.NET.Maths.Vector2D<int>(width, height);

    public void BindRenderTarget(RenderTargetHandle target)
    {
        uint framebuffer;
        if (target.Id == 0)
            framebuffer = 0;
        else if (_renderTargets.TryGetValue(target.Id, out RenderTargetRecord record))
            framebuffer = record.Framebuffer;
        else
            throw new ArgumentException("Unknown render target handle.", nameof(target));

        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
    }

    public void UnbindRenderTarget() => _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

    public void SetViewport(int x, int y, int width, int height) =>
        _gl.Viewport(x, y, (uint)width, (uint)height);

    public void SetScissor(int x, int y, int w, int h) => _gl.Scissor(x, y, (uint)w, (uint)h);

    public void ClearColor(Color color)
    {
        _gl.ClearColor(color.R, color.G, color.B, color.A);
        _gl.Clear(ClearBufferMask.ColorBufferBit);
    }

    public void ClearDepth(float depth)
    {
        // A depth clear obeys the depth write mask, which belongs to the last applied pipeline state.
        _gl.DepthMask(true);
        _gl.ClearDepth(depth);
        _gl.Clear(ClearBufferMask.DepthBufferBit);
        _gl.DepthMask(_depthWrite);
    }

    // ───────────────────────── resources (MVS) ─────────────────────────

    public BufferHandle CreateBuffer(in BufferDesc desc)
    {
        if (desc.SizeBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(desc),
                desc.SizeBytes,
                "Buffer size must be positive."
            );
        }

        var target = TargetOf(desc.Usage);
        var id = _gl.GenBuffer();
        _gl.BindBuffer(target, id);
        _gl.BufferData(target, (nuint)desc.SizeBytes, null, UsageOf(desc.Usage));
        _buffers.Add(id, new BufferRecord(desc.Usage, desc.SizeBytes));
        return new BufferHandle(id);
    }

    public void UpdateBuffer(BufferHandle buffer, ReadOnlySpan<byte> data, int offsetBytes)
    {
        if (!_buffers.TryGetValue(buffer.Id, out var record))
        {
            throw new ArgumentException("Unknown buffer handle.", nameof(buffer));
        }
        if (offsetBytes < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(offsetBytes),
                offsetBytes,
                "The offset must not be negative."
            );
        }
        if ((long)offsetBytes + data.Length > record.SizeBytes)
        {
            // The documented contract is enforced, not just the negative-offset case.
            throw new ArgumentOutOfRangeException(
                nameof(data),
                data.Length,
                $"Uploading {data.Length} bytes at offset {offsetBytes} exceeds the "
                    + $"{record.SizeBytes}-byte buffer."
            );
        }

        var target = TargetOf(record.Usage);
        _gl.BindBuffer(target, buffer.Id);
        fixed (byte* pointer = data)
        {
            _gl.BufferSubData(target, (nint)offsetBytes, (nuint)data.Length, pointer);
        }
    }

    public void DestroyBuffer(BufferHandle buffer)
    {
        if (!_buffers.Remove(buffer.Id))
        {
            return;
        }

        if (_boundVertexBuffer == buffer.Id)
        {
            _boundVertexBuffer = 0;
        }

        _gl.DeleteBuffer(buffer.Id);
    }

    public void BindVertexBuffer(BufferHandle buffer, uint stride) =>
        BindVertexBuffer(buffer, stride, VertexLayout.Position2);

    public void BindVertexBuffer(BufferHandle buffer, uint stride, VertexLayout layout)
    {
        // Boundary: an unknown or non-vertex handle, or a stride that does not match the layout, is a
        // caller error and must not silently bind the wrong attribute state.
        if (!_buffers.TryGetValue(buffer.Id, out var record) || record.Usage != BufferUsage.Vertex)
        {
            throw new ArgumentException(
                "Unknown vertex buffer handle (expected BufferUsage.Vertex).",
                nameof(buffer)
            );
        }

        EnsureUserVertexArray();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, buffer.Id);

        switch (layout)
        {
            case VertexLayout.Position2:
                RequireStride(stride, VertexLayouts.Position2StrideBytes, layout);
                _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
                _gl.EnableVertexAttribArray(0);
                _gl.DisableVertexAttribArray(1);
                _gl.DisableVertexAttribArray(2);
                break;

            case VertexLayout.Position3Normal3UV2:
                RequireStride(stride, VertexLayouts.Position3Normal3UV2StrideBytes, layout);
                _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
                _gl.EnableVertexAttribArray(0);
                _gl.VertexAttribPointer(
                    1,
                    3,
                    VertexAttribPointerType.Float,
                    false,
                    stride,
                    (void*)(3 * sizeof(float))
                );
                _gl.EnableVertexAttribArray(1);
                _gl.VertexAttribPointer(
                    2,
                    2,
                    VertexAttribPointerType.Float,
                    false,
                    stride,
                    (void*)(6 * sizeof(float))
                );
                _gl.EnableVertexAttribArray(2);
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(layout),
                    layout,
                    "Unknown vertex layout."
                );
        }

        _boundVertexBuffer = buffer.Id;
    }

    private static void RequireStride(uint stride, int expectedBytes, VertexLayout layout)
    {
        if (stride != expectedBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stride),
                stride,
                $"Layout {layout} requires a stride of {expectedBytes} B."
            );
        }
    }

    public void BindConstantBuffer(
        ushort binding,
        BufferHandle buffer,
        uint offsetBytes,
        uint sizeBytes
    )
    {
        if (!_buffers.TryGetValue(buffer.Id, out var record) || record.Usage != BufferUsage.Uniform)
        {
            throw new ArgumentException(
                "Unknown uniform buffer handle (expected BufferUsage.Uniform).",
                nameof(buffer)
            );
        }
        if (sizeBytes == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sizeBytes),
                "The constant range must not be empty."
            );
        }
        if ((ulong)offsetBytes + sizeBytes > (ulong)record.SizeBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sizeBytes),
                $"Constant range {offsetBytes}+{sizeBytes} exceeds the {record.SizeBytes}-byte buffer."
            );
        }
        if ((long)offsetBytes % _uniformBufferOffsetAlignment != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(offsetBytes),
                $"Constant offset {offsetBytes} is not aligned to {_uniformBufferOffsetAlignment}."
            );
        }

        _gl.BindBufferRange(
            BufferTargetARB.UniformBuffer,
            binding,
            buffer.Id,
            (nint)offsetBytes,
            sizeBytes
        );
    }

    public void BindIndexBuffer(BufferHandle buffer, IndexFormat format)
    {
        if (!_buffers.TryGetValue(buffer.Id, out var record) || record.Usage != BufferUsage.Index)
        {
            throw new ArgumentException("Unknown index buffer handle.", nameof(buffer));
        }

        EnsureUserVertexArray();
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, buffer.Id);
        _indexFormat = format;
    }

    public TextureHandle CreateTexture(int width, int height, ReadOnlySpan<byte> rgbaPixels) =>
        CreateTexture(width, height, rgbaPixels, TextureColorSpace.Linear);

    private TextureHandle CreateTexture(
        int width,
        int height,
        ReadOnlySpan<byte> rgbaPixels,
        TextureColorSpace colorSpace
    )
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }
        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        var expected = (long)width * height * 4;
        if (rgbaPixels.Length != expected)
        {
            throw new ArgumentException(
                $"Expected {expected} RGBA bytes for {width}x{height}.",
                nameof(rgbaPixels)
            );
        }

        var id = _gl.GenTexture();
        if (id == 0)
        {
            throw new RenderException("glGenTextures failed (id=0).");
        }

        try
        {
            int internalFormat = colorSpace switch
            {
                TextureColorSpace.SRGB => (int)InternalFormat.Srgb8Alpha8,
                TextureColorSpace.Linear => (int)InternalFormat.Rgba8,
                _ => throw new ArgumentOutOfRangeException(
                    nameof(colorSpace),
                    colorSpace,
                    "Unsupported texture color space."
                ),
            };

            _gl.BindTexture(TextureTarget.Texture2D, id);
            fixed (byte* pointer = rgbaPixels)
            {
                _gl.TexImage2D(
                    TextureTarget.Texture2D,
                    0,
                    internalFormat,
                    (uint)width,
                    (uint)height,
                    0,
                    PixelFormat.Rgba,
                    PixelType.UnsignedByte,
                    pointer
                );
            }
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureMinFilter,
                (int)GLEnum.Linear
            );
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureMagFilter,
                (int)GLEnum.Linear
            );
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureWrapS,
                (int)GLEnum.ClampToEdge
            );
            _gl.TexParameter(
                TextureTarget.Texture2D,
                TextureParameterName.TextureWrapT,
                (int)GLEnum.ClampToEdge
            );

            GLEnum error = _gl.GetError();
            if (error != GLEnum.NoError)
            {
                throw new RenderDeviceException($"Texture upload failed: {error}.");
            }

            // 只有全部成功后才纳入跟踪
            _textures.Add(id);
            return new TextureHandle(id);
        }
        catch
        {
            _gl.DeleteTexture(id);
            throw;
        }
    }

    /// <summary>Creates a texture from a descriptor; only RGBA32 single-mip textures are implemented.</summary>
    /// <exception cref="NotSupportedException">The descriptor's format or mip count is not implemented.</exception>
    public TextureHandle CreateTexture(in TextureDesc desc)
    {
        if (desc.Format != TextureFormat.RGBA32)
        {
            throw new NotSupportedException(
                $"Texture format {desc.Format} is not implemented by the built-in OpenGL device."
            );
        }

        if (desc.MipCount != 1)
        {
            throw new NotSupportedException(
                $"Texture mip count {desc.MipCount} is not implemented by the built-in OpenGL device."
            );
        }

        return CreateTexture(desc.Width, desc.Height, desc.Data.Span, desc.ColorSpace);
    }

    public void BindTexture(uint slot, TextureHandle texture)
    {
        // Unknown handles are rejected like buffer/shader/pipeline handles are.
        if (!_textures.Contains(texture.Id) && !_targetTextures.Contains(texture.Id))
        {
            throw new ArgumentException("Unknown texture handle.", nameof(texture));
        }

        _gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + (int)slot));
        _gl.BindTexture(TextureTarget.Texture2D, texture.Id);
    }

    public ShaderHandle CreateShader(in ShaderDesc desc)
    {
        if (string.IsNullOrEmpty(desc.VertexSource) || string.IsNullOrEmpty(desc.FragmentSource))
        {
            throw new ArgumentException("Shader sources must not be empty.", nameof(desc));
        }

        uint vertex = CompileShader(ShaderType.VertexShader, desc.VertexSource);
        uint fragment = 0;
        uint program = 0;
        try
        {
            fragment = CompileShader(ShaderType.FragmentShader, desc.FragmentSource);
            program = _gl.CreateProgram();
            _gl.AttachShader(program, vertex);
            _gl.AttachShader(program, fragment);
            _gl.LinkProgram(program);

            _gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0)
                throw new ShaderCompileException($"Shader link failed: {_gl.GetProgramInfoLog(program)}");

            _gl.DetachShader(program, vertex);
            _gl.DetachShader(program, fragment);
            _shaders.Add(program);
            return new ShaderHandle(program);
        }
        catch
        {
            if (program != 0)
                _gl.DeleteProgram(program);
            throw;
        }
        finally
        {
            if (fragment != 0)
                _gl.DeleteShader(fragment);
            _gl.DeleteShader(vertex);
        }
    }

    public PipelineStateHandle CreatePipelineState(in PipelineStateDesc desc)
    {
        if (!_shaders.Contains(desc.Shader.Id))
        {
            throw new ArgumentException("Unknown shader handle.", nameof(desc));
        }

        // Bind before registering: a mismatched block must fail creation, not leave a broken state behind.
        foreach (ConstantBlockDesc block in desc.ConstantBlocks.Span)
        {
            BindConstantBlock(desc.Shader.Id, block);
        }

        var id = _nextPipelineId++;
        _pipelines.Add(id, desc);
        return new PipelineStateHandle(id);
    }

    public void SetPipelineState(PipelineStateHandle pipelineState)
    {
        if (!_pipelines.TryGetValue(pipelineState.Id, out var pipeline))
        {
            throw new ArgumentException("Unknown pipeline state handle.", nameof(pipelineState));
        }

        _gl.UseProgram(pipeline.Shader.Id);
        _hasPipelineState = true;

        if (pipeline.Cull == CullMode.None)
        {
            _gl.Disable(EnableCap.CullFace);
        }
        else
        {
            _gl.Enable(EnableCap.CullFace);
            _gl.CullFace(pipeline.Cull == CullMode.Back ? TriangleFace.Back : TriangleFace.Front);
        }

        if (pipeline.DepthTest)
        {
            _gl.Enable(EnableCap.DepthTest);
        }
        else
        {
            _gl.Disable(EnableCap.DepthTest);
        }
        _depthWrite = pipeline.DepthWrite;
        _gl.DepthMask(_depthWrite);
        ApplyBlend(pipeline.Blend);

        _topology =
            pipeline.Topology == PrimitiveTopology.LineList
                ? PrimitiveType.Lines
                : PrimitiveType.Triangles;
    }

    public void DestroyTexture(TextureHandle texture)
    {
        if (!_textures.Remove(texture.Id))
        {
            return;
        }

        _gl.DeleteTexture(texture.Id);
    }

    public void DestroyShader(ShaderHandle shader)
    {
        if (!_shaders.Remove(shader.Id))
        {
            return;
        }

        // Pipelines that referenced this program become invalid; drop them so a later SetPipelineState
        // reports an unknown handle instead of switching to a deleted program.
        var stale = new List<uint>();
        foreach (var pair in _pipelines)
        {
            if (pair.Value.Shader.Id == shader.Id)
            {
                stale.Add(pair.Key);
            }
        }

        foreach (var id in stale)
        {
            _pipelines.Remove(id);
        }

        _gl.DeleteProgram(shader.Id);
    }

    public void DestroyPipelineState(PipelineStateHandle pipelineState) =>
        _pipelines.Remove(pipelineState.Id);

    /// <summary>Binds a uniform block declared by a program and validates its actual size.</summary>
    private void BindConstantBlock(uint program, in ConstantBlockDesc block)
    {
        uint blockIndex = _gl.GetUniformBlockIndex(program, block.Name);
        if (blockIndex == uint.MaxValue)
        {
            throw new RenderDeviceException(
                $"Shader does not declare the uniform block '{block.Name}'."
            );
        }

        int blockSize = _gl.GetActiveUniformBlock(
            program,
            blockIndex,
            (UniformBlockPName)GlUniformBlockDataSize
        );
        if (blockSize != block.SizeBytes)
        {
            throw new RenderDeviceException(
                $"Uniform block '{block.Name}' is {blockSize} B; expected {block.SizeBytes} B."
            );
        }

        _gl.UniformBlockBinding(program, blockIndex, block.Binding);
    }

    // ───────────────────────── drawing ─────────────────────────

    /// <summary>Draws indexed geometry from the bound vertex and index buffers.</summary>
    public void DrawIndexed(int indexCount, int startIndex, int baseVertex)
    {
        if (indexCount <= 0)
        {
            return;
        }
        if (_boundVertexBuffer == 0)
        {
            // Indexed drawing without a bound vertex buffer would silently read the debug triangle's
            // attribute state; fail instead of drawing the wrong geometry.
            throw new InvalidOperationException(
                "DrawIndexed requires a bound vertex buffer (call BindVertexBuffer first)."
            );
        }

        EnsureUserVertexArray();

        var elementSize = _indexFormat == IndexFormat.UInt16 ? sizeof(ushort) : sizeof(uint);
        var type =
            _indexFormat == IndexFormat.UInt16
                ? DrawElementsType.UnsignedShort
                : DrawElementsType.UnsignedInt;
        // The element-buffer argument is a byte offset, so pass it through the pointer overload.
        var offset = (void*)(nint)(startIndex * elementSize);
        _gl.DrawElementsBaseVertex(_topology, (uint)indexCount, type, offset, baseVertex);
    }

    /// <summary>Draws from the currently bound vertex buffer.</summary>
    public void Draw(int vertexCount, int startVertex)
    {
        if (vertexCount <= 0)
        {
            return;
        }
        if (_boundVertexBuffer == 0)
        {
            throw new InvalidOperationException(
                "Draw requires a bound vertex buffer (bind one, or record the prototype triangle "
                    + "through LegacyDemoPipeline)."
            );
        }

        // Prototype shader fallback: without a pipeline state no program is bound, so an untextured
        // prototype draw would render nothing.
        if (!_hasPipelineState)
        {
            _gl.UseProgram(EnsurePrototypeProgram());
        }

        EnsureUserVertexArray();
        _gl.DrawArrays(_topology, startVertex, (uint)vertexCount);
    }

    /// <summary>Compiles the prototype shader lazily; the device owns no prototype geometry.</summary>
    private uint EnsurePrototypeProgram()
    {
        if (_prototypeProgram != 0)
            return _prototypeProgram;

        uint vertex = CompileShader(ShaderType.VertexShader, PrototypeVertexShaderSource);
        uint fragment = 0;
        uint program = 0;
        try
        {
            fragment = CompileShader(ShaderType.FragmentShader, PrototypeFragmentShaderSource);
            program = _gl.CreateProgram();
            _gl.AttachShader(program, vertex);
            _gl.AttachShader(program, fragment);
            _gl.LinkProgram(program);

            _gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0)
            {
                throw new ShaderCompileException(
                    $"Prototype shader link failed: {_gl.GetProgramInfoLog(program)}"
                );
            }

            _gl.DetachShader(program, vertex);
            _gl.DetachShader(program, fragment);
            _prototypeProgram = program;
            return program;
        }
        catch
        {
            if (program != 0)
                _gl.DeleteProgram(program);
            throw;
        }
        finally
        {
            if (fragment != 0)
                _gl.DeleteShader(fragment);
            _gl.DeleteShader(vertex);
        }
    }

    /// <summary>Waits for all submitted GL work to finish.</summary>
    public void Barrier() => _gl.Finish();

    // ───────────────────────── lifecycle ─────────────────────────

    /// <inheritdoc />
    public bool IsClosing => _window.IsClosing;

    /// <inheritdoc />
    public (int Width, int Height) FramebufferSize
    {
        get
        {
            var size = _window.FramebufferSize;
            return (size.X, size.Y);
        }
    }

    /// <inheritdoc />
    public void PumpEvents() => _window.DoEvents();

    /// <inheritdoc />
    public void Present() => _context.SwapBuffers();

    /// <inheritdoc />
    public void WaitIdle() => _gl.Finish();

    /// <summary>Releases GL objects, the GL API and the window; safe to call twice.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        var errors = new List<Exception>();

        void Cleanup(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        Cleanup(DisposeGlObjects);
        Cleanup(_gl.Finish);
        Cleanup(_gl.Dispose);

        // A recording fault can leave prior GL work queued; cleanup must not depend on the context
        // accepting it.
        Cleanup(() => _window.GLContext?.MakeCurrent());
        Cleanup(_window.Dispose);

        if (errors.Count > 0)
            throw new AggregateException("GL device cleanup failed.", errors);
    }

    /// <summary>Deletes the GL objects owned by this device.</summary>
    private void DisposeGlObjects()
    {
        _pipelines.Clear();

        foreach (RenderTargetRecord target in _renderTargets.Values)
        {
            _gl.DeleteFramebuffer(target.Framebuffer);
            _gl.DeleteTexture(target.ColorTexture);
            if (target.DepthRenderbuffer != 0)
                _gl.DeleteRenderbuffer(target.DepthRenderbuffer);
        }
        _renderTargets.Clear();
        _targetTextures.Clear();

        foreach (var program in _shaders)
        {
            _gl.DeleteProgram(program);
        }
        _shaders.Clear();

        foreach (var texture in _textures)
        {
            _gl.DeleteTexture(texture);
        }
        _textures.Clear();

        foreach (var buffer in _buffers.Keys)
        {
            _gl.DeleteBuffer(buffer);
        }
        _buffers.Clear();

        if (_userVertexArray != 0)
        {
            _gl.DeleteVertexArray(_userVertexArray);
            _userVertexArray = 0;
        }

        if (_prototypeProgram != 0)
        {
            _gl.DeleteProgram(_prototypeProgram);
            _prototypeProgram = 0;
        }

        _hasPipelineState = false;
        _boundVertexBuffer = 0;
        _depthWrite = false;
    }

    private void EnsureUserVertexArray()
    {
        if (_userVertexArray == 0)
        {
            _userVertexArray = _gl.GenVertexArray();
        }

        _gl.BindVertexArray(_userVertexArray);
    }

    private uint CompileShader(ShaderType type, string source)
    {
        var shader = _gl.CreateShader(type);
        _gl.ShaderSource(shader, source);
        _gl.CompileShader(shader);

        _gl.GetShader(shader, ShaderParameterName.CompileStatus, out var status);
        if (status == 0)
        {
            var log = _gl.GetShaderInfoLog(shader);
            _gl.DeleteShader(shader);
            throw new ShaderCompileException($"{type} compile failed: {log}");
        }

        return shader;
    }

    private void ApplyBlend(BlendMode mode)
    {
        if (mode == BlendMode.None)
        {
            _gl.Disable(EnableCap.Blend);
            return;
        }

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(
            BlendingFactor.SrcAlpha,
            mode == BlendMode.Additive ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha
        );
    }

    private static BufferTargetARB TargetOf(BufferUsage usage) =>
        usage == BufferUsage.Index
            ? BufferTargetARB.ElementArrayBuffer
            : BufferTargetARB.ArrayBuffer;

    private static BufferUsageARB UsageOf(BufferUsage usage) =>
        usage == BufferUsage.Uniform ? BufferUsageARB.DynamicDraw : BufferUsageARB.StaticDraw;
}
