namespace SilkEngine.Rendering;

// TODO: route these through AssetSystem handles as real resources.


/// <summary>Intended usage of a buffer allocation.</summary>
public enum BufferUsage : byte
{
    /// <summary>Vertex data bound through <c>BindVertexBuffer</c>.</summary>
    Vertex = 0,

    /// <summary>Index data bound through <c>BindIndexBuffer</c>.</summary>
    Index = 1,

    /// <summary>Uniform (constant) data.</summary>
    Uniform = 2,
}

/// <summary>Element format of an index buffer.</summary>
public enum IndexFormat : byte
{
    /// <summary>16-bit unsigned indices.</summary>
    UInt16 = 0,

    /// <summary>32-bit unsigned indices.</summary>
    UInt32 = 1,
}

/// <summary>Primitive topology of a pipeline state.</summary>
public enum PrimitiveTopology : byte
{
    /// <summary>Independent triangles.</summary>
    TriangleList = 0,

    /// <summary>Independent lines.</summary>
    LineList = 1,
}

/// <summary>Face-culling mode of a pipeline state.</summary>
public enum CullMode : byte
{
    /// <summary>Draw both faces.</summary>
    None = 0,

    /// <summary>Cull back faces.</summary>
    Back = 1,

    /// <summary>Cull front faces.</summary>
    Front = 2,
}

/// <summary>Colour blending mode of a pipeline state.</summary>
public enum BlendMode : byte
{
    /// <summary>Blending disabled.</summary>
    None = 0,

    /// <summary>Standard alpha blending.</summary>
    Alpha = 1,

    /// <summary>Additive blending.</summary>
    Additive = 2,
}

/// <summary>Allocation parameters of <see cref="IRenderDevice.CreateBuffer"/>.</summary>
public readonly struct BufferDesc
{
    /// <summary>Creates a buffer description.</summary>
    public BufferDesc(int sizeBytes, BufferUsage usage = BufferUsage.Vertex)
    {
        SizeBytes = sizeBytes;
        Usage = usage;
    }

    /// <summary>Allocation size in bytes.</summary>
    public int SizeBytes { get; }

    /// <summary>Intended usage of the buffer.</summary>
    public BufferUsage Usage { get; }
}

/// <summary>Creation parameters of <see cref="IRenderDevice.CreateShader"/>.</summary>
public readonly struct ShaderDesc
{
    /// <summary>Creates a shader description.</summary>
    public ShaderDesc(string vertexSource, string fragmentSource)
        : this(vertexSource, fragmentSource, default, "main", "main", string.Empty, string.Empty)
    { }

    /// <summary>Creates a shader description with backend-specific artifacts and interface metadata.</summary>
    public ShaderDesc(
        string vertexSource,
        string fragmentSource,
        ReadOnlyMemory<byte> vulkanSpirV,
        string vertexEntry = "main",
        string fragmentEntry = "main",
        string layoutId = "",
        string artifactFingerprint = ""
    )
    {
        VertexSource = vertexSource;
        FragmentSource = fragmentSource;
        VulkanSpirV = vulkanSpirV;
        VertexEntry = vertexEntry;
        FragmentEntry = fragmentEntry;
        LayoutId = layoutId;
        ArtifactFingerprint = artifactFingerprint;
    }

    /// <summary>Vertex-stage source.</summary>
    public string VertexSource { get; }

    /// <summary>Fragment-stage source.</summary>
    public string FragmentSource { get; }

    /// <summary>Prebuilt Vulkan SPIR-V module; empty when the shader has no Vulkan artifact.</summary>
    public ReadOnlyMemory<byte> VulkanSpirV { get; }

    /// <summary>Vertex entry point name.</summary>
    public string VertexEntry { get; }

    /// <summary>Fragment entry point name.</summary>
    public string FragmentEntry { get; }

    /// <summary>Logical interface layout identifier.</summary>
    public string LayoutId { get; }

    /// <summary>Fingerprint of the imported artifacts.</summary>
    public string ArtifactFingerprint { get; }
}

/// <summary>Creation parameters of <see cref="IRenderDevice.CreatePipelineState"/>.</summary>
public readonly struct PipelineStateDesc
{
    /// <summary>Creates a pipeline-state description.</summary>
    /// <param name="constantBlocks">
    /// Uniform blocks the shader declares; each is validated and bound when the pipeline state is created.
    /// </param>
    public PipelineStateDesc(
        ShaderHandle shader,
        PrimitiveTopology topology = PrimitiveTopology.TriangleList,
        CullMode cull = CullMode.None,
        bool depthTest = false,
        bool depthWrite = false,
        BlendMode blend = BlendMode.None,
        ReadOnlyMemory<ConstantBlockDesc> constantBlocks = default,
        VertexLayout vertexLayout = VertexLayout.None,
        RenderTargetHandle target = default
    )
    {
        Shader = shader;
        Topology = topology;
        Cull = cull;
        DepthTest = depthTest;
        DepthWrite = depthWrite;
        Blend = blend;
        ConstantBlocks = constantBlocks;
        VertexLayout = vertexLayout;
        Target = target;
    }

    /// <summary>Linked shader program to use.</summary>
    public ShaderHandle Shader { get; }

    /// <summary>Primitive topology.</summary>
    public PrimitiveTopology Topology { get; }

    /// <summary>Face-culling mode.</summary>
    public CullMode Cull { get; }

    /// <summary>Whether depth testing is enabled.</summary>
    public bool DepthTest { get; }

    /// <summary>Whether depth writes are enabled.</summary>
    public bool DepthWrite { get; }

    /// <summary>Colour blending mode.</summary>
    public BlendMode Blend { get; }

    /// <summary>Uniform blocks the shader declares; empty when the program reads no constants.</summary>
    public ReadOnlyMemory<ConstantBlockDesc> ConstantBlocks { get; }

    /// <summary>Interleaved vertex buffer layout expected by the vertex stage.</summary>
    public VertexLayout VertexLayout { get; }

    /// <summary>Offscreen target the pipeline records to; zero selects the window target.</summary>
    public RenderTargetHandle Target { get; }
}

/// <summary>Uniform block a shader declares, together with the binding point it is bound to.</summary>
public readonly struct ConstantBlockDesc
{
    /// <summary>Creates the block description.</summary>
    /// <param name="name">Block name exactly as declared in the shader source.</param>
    /// <param name="binding">Constant-binding point used to bind the block.</param>
    /// <param name="sizeBytes">Expected size of the block in bytes.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeBytes"/> is not positive.</exception>
    public ConstantBlockDesc(string name, ushort binding, int sizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sizeBytes, 0);

        Name = name;
        Binding = binding;
        SizeBytes = sizeBytes;
    }

    /// <summary>Block name exactly as declared in the shader source.</summary>
    public string Name { get; }

    /// <summary>Constant-binding point used to bind the block.</summary>
    public ushort Binding { get; }

    /// <summary>Expected size of the block in bytes.</summary>
    public int SizeBytes { get; }
}
