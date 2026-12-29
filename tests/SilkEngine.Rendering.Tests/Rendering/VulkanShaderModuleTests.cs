using System.Runtime.InteropServices;
using SilkEngine.Editor.Shaders;
using SilkEngine.Asset;
using SilkEngine.Rendering;
using SilkEngine.Rendering.Vulkan;
using SilkEngine.Rendering.Tests.Shaders;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class VulkanShaderModuleTests
{
    private const string DepthShaderTemplate = """
        using YotsubaShader.GlslSyntax;
        using YotsubaShader.GlslSyntax.Types;
        using YotsubaShader.Language;

        public struct DepthVertex
        {
            [location(0)] public vec3 Position;
            [location(1)] public vec3 Normal;
            [location(2)] public vec2 Uv;
        }
        public struct DepthVertexOutput
        {
            [gl_Position] public vec4 Position;
        }
        public class DepthProbe
        {
            [ShaderStage(Stage.Vertex)]
            public DepthVertexOutput Vertex(DepthVertex input)
            {
                DepthVertexOutput output;
                output.Position = new vec4(input.Position, 1f);
                return output;
            }

            [ShaderStage(Stage.Fragment)]
            [return: location(0)]
            public vec4 Fragment()
            {
                return new vec4(RED, GREEN, BLUE, ALPHA);
            }
        }
        """;

    private const string SampleTextureShaderSource = """
        using YotsubaShader.GlslSyntax;
        using YotsubaShader.GlslSyntax.Resources;
        using YotsubaShader.GlslSyntax.Resources.Types;
        using YotsubaShader.GlslSyntax.Types;
        using YotsubaShader.Language;
        using static YotsubaShader.GlslSyntax.Methods.Intrinsic;

        public struct VertexInput
        {
            [location(0)] public vec3 Position;
            [location(1)] public vec3 Normal;
            [location(2)] public vec2 Uv;
        }
        public struct VertexOutput
        {
            [gl_Position] public vec4 Position;
            [location(0)] public vec2 Uv;
        }
        public struct PixelInput { [location(0)] public vec2 Uv; }
        public struct CameraFrame { public mat4 ViewProjection; }

        public class SampleTextureProbe
        {
            [uniform, layout(0, 0)]
            public CameraFrame Camera;

            [layout(0, 1)]
            public sampler2D MainTexture;

            [ShaderStage(Stage.Vertex)]
            public VertexOutput Vertex(VertexInput input)
            {
                VertexOutput output;
                output.Position = Camera.ViewProjection * new vec4(input.Position, 1f);
                output.Uv = input.Uv;
                return output;
            }

            [ShaderStage(Stage.Fragment)]
            [return: location(0)]
            public vec4 Fragment(PixelInput input)
            {
                return texture(MainTexture, input.Uv);
            }
        }
        """;

    private const string TriangleSource = """
        using YotsubaShader.GlslSyntax;
        using YotsubaShader.GlslSyntax.Types;
        using YotsubaShader.Language;

        public struct VertexInput { [location(0)] public vec2 Position; }
        public struct VertexOutput
        {
            [gl_Position] public vec4 Position;
            [location(0)] public vec2 Uv;
        }
        public struct PixelInput { [location(0)] public vec2 Uv; }

        public class TriangleProbe
        {
            [ShaderStage(Stage.Vertex)]
            public VertexOutput Vertex(VertexInput input)
            {
                VertexOutput output;
                output.Position = new vec4(input.Position, 0f, 1f);
                output.Uv = input.Position * 0.5f + new vec2(0.5f);
                return output;
            }

            [ShaderStage(Stage.Fragment)]
            [return: location(0)]
            public vec4 Fragment(PixelInput input)
            {
                return new vec4(input.Uv.X, input.Uv.Y, 0.5f, 1f);
            }
        }
        """;

    [Fact]
    public void Vulkan_backend_creates_shader_module_from_yotsuba_spirv()
    {
        CompiledShader compiled = YotsubaShaderCompiler.Compile(YotsubaShaderCompilerTests.Source);
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        var desc = new ShaderDesc(
            compiled.VertexGlsl,
            compiled.FragmentGlsl,
            compiled.SpirV,
            compiled.VertexEntry,
            compiled.FragmentEntry,
            "yotsuba.mesh.pos3n3uv2.v1",
            "probe"
        );
        ShaderHandle handle = device.CreateShader(in desc);
        Assert.NotEqual(0u, handle.Id);
        device.DestroyShader(handle);
    }

    [Fact]
    public void Vulkan_backend_rejects_missing_spirv_artifact()
    {
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        var desc = new ShaderDesc(
            "#version 330\nvoid main(){}",
            "#version 330\nvoid main(){}"
        );
        Assert.Throws<ShaderCompileException>(() => device.CreateShader(in desc));
    }

    [Fact]
    public void Vulkan_backend_allocates_and_updates_buffers()
    {
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        foreach (BufferUsage usage in new[] { BufferUsage.Vertex, BufferUsage.Index, BufferUsage.Uniform })
        {
            BufferHandle buffer = device.CreateBuffer(new BufferDesc(64, usage));
            device.UpdateBuffer(buffer, new byte[] { 1, 2, 3, 4 }, 8);
            device.DestroyBuffer(buffer);
        }
    }

    [Fact]
    public void Vulkan_backend_creates_graphics_pipeline_for_vertex_shader()
    {
        CompiledShader compiled = YotsubaShaderCompiler.Compile(TriangleSource);
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        var shaderDesc = new ShaderDesc(
            compiled.VertexGlsl,
            compiled.FragmentGlsl,
            compiled.SpirV,
            compiled.VertexEntry,
            compiled.FragmentEntry,
            "yotsuba.triangle.pos2.v1",
            "probe"
        );
        ShaderHandle shader = device.CreateShader(in shaderDesc);
        try
        {
            var pipelineDesc = new PipelineStateDesc(
                shader,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: false,
                depthWrite: false,
                blend: BlendMode.None,
                constantBlocks: default,
                vertexLayout: VertexLayout.Position2
            );
            PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
            Assert.NotEqual(0u, pipeline.Id);
            device.DestroyPipelineState(pipeline);
        }
        finally
        {
            device.DestroyShader(shader);
        }
    }

    [Fact]
    public void Vulkan_backend_creates_and_uploads_sampled_texture()
    {
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        byte[] pixels = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255];
        var desc = new TextureDesc(
            2,
            2,
            TextureFormat.RGBA32,
            TextureColorSpace.SRGB,
            1,
            pixels
        );
        TextureHandle texture = device.CreateTexture(in desc);
        Assert.NotEqual(0u, texture.Id);
        device.DestroyTexture(texture);
    }

    [Fact]
    public void Vulkan_backend_creates_depth_tested_pipeline()
    {
        CompiledShader compiled = YotsubaShaderCompiler.Compile(TriangleSource);
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        var shaderDesc = new ShaderDesc(
            compiled.VertexGlsl,
            compiled.FragmentGlsl,
            compiled.SpirV,
            compiled.VertexEntry,
            compiled.FragmentEntry,
            "yotsuba.triangle.pos2.v1",
            "probe"
        );
        ShaderHandle shader = device.CreateShader(in shaderDesc);
        try
        {
            var pipelineDesc = new PipelineStateDesc(
                shader,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: true,
                depthWrite: true,
                blend: BlendMode.None,
                constantBlocks: default,
                vertexLayout: VertexLayout.Position2
            );
            PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
            Assert.NotEqual(0u, pipeline.Id);
            device.DestroyPipelineState(pipeline);
        }
        finally
        {
            device.DestroyShader(shader);
        }
    }

    [Fact]
    public void Vulkan_backend_creates_offscreen_target_and_target_pipeline()
    {
        CompiledShader compiled = YotsubaShaderCompiler.Compile(TriangleSource);
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        var targetDesc = new RenderTargetDesc(
            32,
            32,
            TextureFormat.RGBA32,
            TextureColorSpace.Linear,
            HasDepth: true,
            SampleCount: 1
        );
        RenderTargetHandle target = device.CreateRenderTarget(in targetDesc);
        TextureHandle sampledColor = device.GetRenderTargetColorTexture(target);
        Assert.NotEqual(0u, sampledColor.Id);
        var shaderDesc = new ShaderDesc(
            compiled.VertexGlsl,
            compiled.FragmentGlsl,
            compiled.SpirV,
            compiled.VertexEntry,
            compiled.FragmentEntry,
            "yotsuba.triangle.pos2.v1",
            "probe"
        );
        ShaderHandle shader = device.CreateShader(in shaderDesc);
        try
        {
            var pipelineDesc = new PipelineStateDesc(
                shader,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: true,
                depthWrite: true,
                blend: BlendMode.None,
                constantBlocks: default,
                vertexLayout: VertexLayout.Position2,
                target: target
            );
            PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
            Assert.NotEqual(0u, pipeline.Id);
            device.DestroyPipelineState(pipeline);
        }
        finally
        {
            device.DestroyShader(shader);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_offscreen_draw_writes_center_pixel()
    {
        CompiledShader compiled = YotsubaShaderCompiler.Compile(TriangleSource);
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: true,
                SampleCount: 1
            )
        );
        float[] vertices = [-0.8f, -0.8f, 0.8f, -0.8f, 0f, 0.8f];
        ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes(vertices.AsSpan());
        BufferHandle verticesBuffer = device.CreateBuffer(new BufferDesc(vertexBytes.Length, BufferUsage.Vertex));
        device.UpdateBuffer(verticesBuffer, vertexBytes);
        byte[] indices = [0, 0, 1, 0, 2, 0];
        BufferHandle indicesBuffer = device.CreateBuffer(new BufferDesc(indices.Length, BufferUsage.Index));
        device.UpdateBuffer(indicesBuffer, indices);
        var shaderDesc = new ShaderDesc(
            compiled.VertexGlsl,
            compiled.FragmentGlsl,
            compiled.SpirV,
            compiled.VertexEntry,
            compiled.FragmentEntry,
            "yotsuba.triangle.pos2.v1",
            "probe"
        );
        ShaderHandle shader = device.CreateShader(in shaderDesc);
        var pipelineDesc = new PipelineStateDesc(
            shader,
            PrimitiveTopology.TriangleList,
            CullMode.None,
            depthTest: true,
            depthWrite: true,
            blend: BlendMode.None,
            constantBlocks: default,
            vertexLayout: VertexLayout.Position2,
            target: target
        );
        PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
        try
        {
            device.BindRenderTarget(target);
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.ClearDepth(1f);
            device.SetPipelineState(pipeline);
            device.BindVertexBuffer(
                verticesBuffer,
                VertexLayouts.Position2StrideBytes,
                VertexLayout.Position2
            );
            device.BindIndexBuffer(indicesBuffer, IndexFormat.UInt16);
            device.DrawIndexed(3, 0, 0);
            device.BindRenderTarget(new RenderTargetHandle(0));
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.Present();

            byte[] pixels = device.ReadRenderTargetPixels(target);
            int center = ((8 * 16) + 8) * 4;
            Assert.True(
                pixels[center] > 0 || pixels[center + 1] > 0,
                $"Center pixel was ({pixels[center]}, {pixels[center + 1]}, {pixels[center + 2]}, {pixels[center + 3]})."
            );
            Assert.Equal(255, pixels[center + 3]);
            Assert.InRange(pixels[center], 110, 150);
            Assert.InRange(pixels[center + 1], 110, 150);
            Assert.InRange(pixels[center + 2], 120, 136);
        }
        finally
        {
            device.DestroyPipelineState(pipeline);
            device.DestroyShader(shader);
            device.DestroyBuffer(indicesBuffer);
            device.DestroyBuffer(verticesBuffer);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_offscreen_depth_test_keeps_near_triangle_when_far_drawn_later()
    {
        CompiledShader red = YotsubaShaderCompiler.Compile(
            DepthShaderTemplate.Replace("RED", "1f").Replace("GREEN", "0f").Replace("BLUE", "0f").Replace("ALPHA", "1f")
        );
        CompiledShader green = YotsubaShaderCompiler.Compile(
            DepthShaderTemplate.Replace("RED", "0f").Replace("GREEN", "1f").Replace("BLUE", "0f").Replace("ALPHA", "1f")
        );
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: true,
                SampleCount: 1
            )
        );
        float[] nearTriangle =
        [
            -0.8f, -0.8f, 0.2f, 0f, 1f, 0f, 0f, 0f,
            0.8f, -0.8f, 0.2f, 0f, 1f, 0f, 1f, 0f,
            0f, 0.8f, 0.2f, 0f, 1f, 0f, 0.5f, 1f,
        ];
        float[] farTriangle =
        [
            -0.8f, -0.8f, 0.8f, 0f, 1f, 0f, 0f, 0f,
            0.8f, -0.8f, 0.8f, 0f, 1f, 0f, 1f, 0f,
            0f, 0.8f, 0.8f, 0f, 1f, 0f, 0.5f, 1f,
        ];
        ReadOnlySpan<byte> nearBytes = MemoryMarshal.AsBytes(nearTriangle.AsSpan());
        ReadOnlySpan<byte> farBytes = MemoryMarshal.AsBytes(farTriangle.AsSpan());
        BufferHandle nearBuffer = device.CreateBuffer(new BufferDesc(nearBytes.Length, BufferUsage.Vertex));
        BufferHandle farBuffer = device.CreateBuffer(new BufferDesc(farBytes.Length, BufferUsage.Vertex));
        device.UpdateBuffer(nearBuffer, nearBytes);
        device.UpdateBuffer(farBuffer, farBytes);
        ShaderHandle redShader = device.CreateShader(
            new ShaderDesc(red.VertexGlsl, red.FragmentGlsl, red.SpirV, red.VertexEntry, red.FragmentEntry)
        );
        ShaderHandle greenShader = device.CreateShader(
            new ShaderDesc(green.VertexGlsl, green.FragmentGlsl, green.SpirV, green.VertexEntry, green.FragmentEntry)
        );
        var pipelineDesc = new PipelineStateDesc(
            redShader,
            PrimitiveTopology.TriangleList,
            CullMode.None,
            depthTest: true,
            depthWrite: true,
            blend: BlendMode.None,
            constantBlocks: default,
            vertexLayout: VertexLayout.Position3Normal3UV2,
            target: target
        );
        PipelineStateHandle redPipeline = device.CreatePipelineState(in pipelineDesc);
        pipelineDesc = new PipelineStateDesc(
            greenShader,
            PrimitiveTopology.TriangleList,
            CullMode.None,
            depthTest: true,
            depthWrite: true,
            blend: BlendMode.None,
            constantBlocks: default,
            vertexLayout: VertexLayout.Position3Normal3UV2,
            target: target
        );
        PipelineStateHandle greenPipeline = device.CreatePipelineState(in pipelineDesc);
        try
        {
            device.BindRenderTarget(target);
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.ClearDepth(1f);
            device.SetPipelineState(redPipeline);
            device.BindVertexBuffer(nearBuffer, VertexLayouts.Position3Normal3UV2StrideBytes, VertexLayout.Position3Normal3UV2);
            device.Draw(3, 0);
            device.SetPipelineState(greenPipeline);
            device.BindVertexBuffer(farBuffer, VertexLayouts.Position3Normal3UV2StrideBytes, VertexLayout.Position3Normal3UV2);
            device.Draw(3, 0);
            device.BindRenderTarget(new RenderTargetHandle(0));
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.Present();

            byte[] pixels = device.ReadRenderTargetPixels(target);
            int center = ((8 * 16) + 8) * 4;
            Assert.True(pixels[center] > 200 && pixels[center + 1] < 50);
        }
        finally
        {
            device.DestroyPipelineState(greenPipeline);
            device.DestroyPipelineState(redPipeline);
            device.DestroyShader(greenShader);
            device.DestroyShader(redShader);
            device.DestroyBuffer(farBuffer);
            device.DestroyBuffer(nearBuffer);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_back_face_culling_keeps_front_and_drops_reversed_winding()
    {
        CompiledShader compiled = YotsubaShaderCompiler.Compile(TriangleSource);
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: false,
                SampleCount: 1
            )
        );
        float[] vertices = [-0.8f, -0.8f, 0.8f, -0.8f, 0f, 0.8f];
        ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes(vertices.AsSpan());
        BufferHandle vertexBuffer = device.CreateBuffer(new BufferDesc(vertexBytes.Length, BufferUsage.Vertex));
        device.UpdateBuffer(vertexBuffer, vertexBytes);
        byte[] frontIndices = [0, 0, 1, 0, 2, 0];
        byte[] backIndices = [2, 0, 1, 0, 0, 0];
        BufferHandle frontBuffer = device.CreateBuffer(new BufferDesc(frontIndices.Length, BufferUsage.Index));
        BufferHandle backBuffer = device.CreateBuffer(new BufferDesc(backIndices.Length, BufferUsage.Index));
        device.UpdateBuffer(frontBuffer, frontIndices);
        device.UpdateBuffer(backBuffer, backIndices);
        ShaderHandle shader = device.CreateShader(
            new ShaderDesc(
                compiled.VertexGlsl,
                compiled.FragmentGlsl,
                compiled.SpirV,
                compiled.VertexEntry,
                compiled.FragmentEntry
            )
        );
        var pipelineDesc = new PipelineStateDesc(
            shader,
            PrimitiveTopology.TriangleList,
            CullMode.Back,
            depthTest: false,
            depthWrite: false,
            blend: BlendMode.None,
            constantBlocks: default,
            vertexLayout: VertexLayout.Position2,
            target: target
        );
        PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
        try
        {
            byte[] DrawWith(BufferHandle indexBuffer)
            {
                device.BindRenderTarget(target);
                device.SetViewport(0, 0, 16, 16);
                device.ClearColor(new Color(0f, 0f, 0f, 1f));
                device.SetPipelineState(pipeline);
                device.BindVertexBuffer(
                    vertexBuffer,
                    VertexLayouts.Position2StrideBytes,
                    VertexLayout.Position2
                );
                device.BindIndexBuffer(indexBuffer, IndexFormat.UInt16);
                device.DrawIndexed(3, 0, 0);
                device.BindRenderTarget(new RenderTargetHandle(0));
                device.SetViewport(0, 0, 16, 16);
                device.ClearColor(new Color(0f, 0f, 0f, 1f));
                device.Present();
                return device.ReadRenderTargetPixels(target);
            }

            byte[] front = DrawWith(frontBuffer);
            int center = ((8 * 16) + 8) * 4;
            Assert.True(front[center] > 0 || front[center + 1] > 0);
            byte[] back = DrawWith(backBuffer);
            Assert.Equal(0, back[center]);
            Assert.Equal(0, back[center + 1]);
        }
        finally
        {
            device.DestroyPipelineState(pipeline);
            device.DestroyShader(shader);
            device.DestroyBuffer(backBuffer);
            device.DestroyBuffer(frontBuffer);
            device.DestroyBuffer(vertexBuffer);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_swapchain_rebuilds_to_new_window_pixels()
    {
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        device.ResizeWindow(320, 200);
        device.PumpEvents();
        device.SetViewport(0, 0, 320, 200);
        device.ClearColor(new Color(0.2f, 0.3f, 0.4f, 1f));
        device.Present();
        Assert.Equal((320u, 200u), device.SwapchainExtent);
        device.ClearColor(new Color(0.4f, 0.5f, 0.6f, 1f));
        device.Present();
        Assert.Equal((320u, 200u), device.SwapchainExtent);
    }

    [Fact]
    public void Vulkan_srgb_offscreen_target_encodes_linear_half_once()
    {
        CompiledShader gray = YotsubaShaderCompiler.Compile(
            DepthShaderTemplate
                .Replace("RED", "0.5f")
                .Replace("GREEN", "0.5f")
                .Replace("BLUE", "0.5f")
                .Replace("ALPHA", "1f")
        );
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA32,
                TextureColorSpace.SRGB,
                HasDepth: false,
                SampleCount: 1
            )
        );
        float[] triangle =
        [
            -1f, -1f, 0f, 0f, 1f, 0f, 0f, 0f,
            3f, -1f, 0f, 0f, 1f, 0f, 1f, 0f,
            -1f, 3f, 0f, 0f, 1f, 0f, 0f, 1f,
        ];
        ReadOnlySpan<byte> triangleBytes = MemoryMarshal.AsBytes(triangle.AsSpan());
        BufferHandle vertexBuffer = device.CreateBuffer(
            new BufferDesc(triangleBytes.Length, BufferUsage.Vertex)
        );
        device.UpdateBuffer(vertexBuffer, triangleBytes);
        ShaderHandle shader = device.CreateShader(
            new ShaderDesc(
                gray.VertexGlsl,
                gray.FragmentGlsl,
                gray.SpirV,
                gray.VertexEntry,
                gray.FragmentEntry
            )
        );
        var pipelineDesc = new PipelineStateDesc(
            shader,
            PrimitiveTopology.TriangleList,
            CullMode.None,
            depthTest: false,
            depthWrite: false,
            blend: BlendMode.None,
            constantBlocks: default,
            vertexLayout: VertexLayout.Position3Normal3UV2,
            target: target
        );
        PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
        try
        {
            device.BindRenderTarget(target);
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.SetPipelineState(pipeline);
            device.BindVertexBuffer(
                vertexBuffer,
                VertexLayouts.Position3Normal3UV2StrideBytes,
                VertexLayout.Position3Normal3UV2
            );
            device.Draw(3, 0);
            device.BindRenderTarget(new RenderTargetHandle(0));
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.Present();

            byte[] pixels = device.ReadRenderTargetPixels(target);
            int center = ((8 * 16) + 8) * 4;
            Assert.InRange(pixels[center], 184, 191);
            Assert.InRange(pixels[center + 1], 184, 191);
            Assert.InRange(pixels[center + 2], 184, 191);
            Assert.Equal(255, pixels[center + 3]);
        }
        finally
        {
            device.DestroyPipelineState(pipeline);
            device.DestroyShader(shader);
            device.DestroyBuffer(vertexBuffer);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_creates_linear_rgba16f_hdr_render_target()
    {
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                8,
                8,
                TextureFormat.RGBA16F,
                TextureColorSpace.Linear,
                HasDepth: true,
                SampleCount: 1
            )
        );
        Assert.NotEqual(0u, target.Id);
        device.DestroyRenderTarget(target);
    }

    [Fact]
    public void Vulkan_rgba16f_target_preserves_hdr_values_above_one()
    {
        CompiledShader hdr = YotsubaShaderCompiler.Compile(
            DepthShaderTemplate
                .Replace("RED", "2f")
                .Replace("GREEN", "4f")
                .Replace("BLUE", "0f")
                .Replace("ALPHA", "1f")
        );
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA16F,
                TextureColorSpace.Linear,
                HasDepth: false,
                SampleCount: 1
            )
        );
        float[] triangle =
        [
            -1f, -1f, 0f, 0f, 1f, 0f, 0f, 0f,
            3f, -1f, 0f, 0f, 1f, 0f, 1f, 0f,
            -1f, 3f, 0f, 0f, 1f, 0f, 0f, 1f,
        ];
        ReadOnlySpan<byte> triangleBytes = MemoryMarshal.AsBytes(triangle.AsSpan());
        BufferHandle vertexBuffer = device.CreateBuffer(
            new BufferDesc(triangleBytes.Length, BufferUsage.Vertex)
        );
        device.UpdateBuffer(vertexBuffer, triangleBytes);
        ShaderHandle shader = device.CreateShader(
            new ShaderDesc(
                hdr.VertexGlsl,
                hdr.FragmentGlsl,
                hdr.SpirV,
                hdr.VertexEntry,
                hdr.FragmentEntry
            )
        );
        var pipelineDesc = new PipelineStateDesc(
            shader,
            PrimitiveTopology.TriangleList,
            CullMode.None,
            depthTest: false,
            depthWrite: false,
            blend: BlendMode.None,
            constantBlocks: default,
            vertexLayout: VertexLayout.Position3Normal3UV2,
            target: target
        );
        PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
        try
        {
            device.BindRenderTarget(target);
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.SetPipelineState(pipeline);
            device.BindVertexBuffer(
                vertexBuffer,
                VertexLayouts.Position3Normal3UV2StrideBytes,
                VertexLayout.Position3Normal3UV2
            );
            device.Draw(3, 0);
            device.BindRenderTarget(new RenderTargetHandle(0));
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.Present();

            byte[] pixels = device.ReadRenderTargetPixels(target);
            int center = ((8 * 16) + 8) * 8;
            float red = (float)BitConverter.ToHalf(pixels, center);
            float green = (float)BitConverter.ToHalf(pixels, center + 2);
            Assert.InRange(red, 1.95f, 2.05f);
            Assert.InRange(green, 3.95f, 4.05f);
        }
        finally
        {
            device.DestroyPipelineState(pipeline);
            device.DestroyShader(shader);
            device.DestroyBuffer(vertexBuffer);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_hdr_alpha_blend_matches_linear_source_over()
    {
        CompiledShader blue = YotsubaShaderCompiler.Compile(
            DepthShaderTemplate
                .Replace("RED", "0f")
                .Replace("GREEN", "0f")
                .Replace("BLUE", "1f")
                .Replace("ALPHA", "0.5f")
        );
        CompiledShader red = YotsubaShaderCompiler.Compile(
            DepthShaderTemplate
                .Replace("RED", "1f")
                .Replace("GREEN", "0f")
                .Replace("BLUE", "0f")
                .Replace("ALPHA", "0.5f")
        );
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA16F,
                TextureColorSpace.Linear,
                HasDepth: false,
                SampleCount: 1
            )
        );
        float[] triangle =
        [
            -1f, -1f, 0f, 0f, 1f, 0f, 0f, 0f,
            3f, -1f, 0f, 0f, 1f, 0f, 1f, 0f,
            -1f, 3f, 0f, 0f, 1f, 0f, 0f, 1f,
        ];
        ReadOnlySpan<byte> triangleBytes = MemoryMarshal.AsBytes(triangle.AsSpan());
        BufferHandle vertexBuffer = device.CreateBuffer(
            new BufferDesc(triangleBytes.Length, BufferUsage.Vertex)
        );
        device.UpdateBuffer(vertexBuffer, triangleBytes);
        ShaderHandle blueShader = device.CreateShader(
            new ShaderDesc(blue.VertexGlsl, blue.FragmentGlsl, blue.SpirV, blue.VertexEntry, blue.FragmentEntry)
        );
        ShaderHandle redShader = device.CreateShader(
            new ShaderDesc(red.VertexGlsl, red.FragmentGlsl, red.SpirV, red.VertexEntry, red.FragmentEntry)
        );
        PipelineStateHandle CreateBlendPipeline(ShaderHandle shader) =>
            device.CreatePipelineState(
                new PipelineStateDesc(
                    shader,
                    PrimitiveTopology.TriangleList,
                    CullMode.None,
                    depthTest: false,
                    depthWrite: false,
                    blend: BlendMode.Alpha,
                    constantBlocks: default,
                    vertexLayout: VertexLayout.Position3Normal3UV2,
                    target: target
                )
            );
        PipelineStateHandle bluePipeline = CreateBlendPipeline(blueShader);
        PipelineStateHandle redPipeline = CreateBlendPipeline(redShader);
        try
        {
            device.BindRenderTarget(target);
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.BindVertexBuffer(
                vertexBuffer,
                VertexLayouts.Position3Normal3UV2StrideBytes,
                VertexLayout.Position3Normal3UV2
            );
            device.SetPipelineState(bluePipeline);
            device.Draw(3, 0);
            device.SetPipelineState(redPipeline);
            device.Draw(3, 0);
            device.BindRenderTarget(new RenderTargetHandle(0));
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.Present();

            byte[] pixels = device.ReadRenderTargetPixels(target);
            int center = ((8 * 16) + 8) * 8;
            float r = (float)BitConverter.ToHalf(pixels, center);
            float g = (float)BitConverter.ToHalf(pixels, center + 2);
            float b = (float)BitConverter.ToHalf(pixels, center + 4);
            Assert.InRange(r, 0.45f, 0.55f);
            Assert.InRange(g, 0f, 0.01f);
            Assert.InRange(b, 0.20f, 0.30f);
        }
        finally
        {
            device.DestroyPipelineState(redPipeline);
            device.DestroyPipelineState(bluePipeline);
            device.DestroyShader(redShader);
            device.DestroyShader(blueShader);
            device.DestroyBuffer(vertexBuffer);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_rejects_rgba16f_srgb_render_target()
    {
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        IRenderDevice device = backend.Device!;
        var desc = new RenderTargetDesc(
            8,
            8,
            TextureFormat.RGBA16F,
            TextureColorSpace.SRGB,
            HasDepth: false,
            SampleCount: 1
        );
        Assert.Throws<NotSupportedException>(() => device.CreateRenderTarget(in desc));
    }

    [Fact]
    public void Vulkan_scissor_clips_fullscreen_draw_to_left_half()
    {
        CompiledShader red = YotsubaShaderCompiler.Compile(
            DepthShaderTemplate
                .Replace("RED", "1f")
                .Replace("GREEN", "0f")
                .Replace("BLUE", "0f")
                .Replace("ALPHA", "1f")
        );
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: false,
                SampleCount: 1
            )
        );
        float[] triangle =
        [
            -1f, -1f, 0f, 0f, 1f, 0f, 0f, 0f,
            3f, -1f, 0f, 0f, 1f, 0f, 1f, 0f,
            -1f, 3f, 0f, 0f, 1f, 0f, 0f, 1f,
        ];
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(triangle.AsSpan());
        BufferHandle vertexBuffer = device.CreateBuffer(new BufferDesc(bytes.Length, BufferUsage.Vertex));
        device.UpdateBuffer(vertexBuffer, bytes);
        ShaderHandle shader = device.CreateShader(
            new ShaderDesc(red.VertexGlsl, red.FragmentGlsl, red.SpirV, red.VertexEntry, red.FragmentEntry)
        );
        PipelineStateHandle pipeline = device.CreatePipelineState(
            new PipelineStateDesc(
                shader,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: false,
                depthWrite: false,
                blend: BlendMode.None,
                constantBlocks: default,
                vertexLayout: VertexLayout.Position3Normal3UV2,
                target: target
            )
        );
        try
        {
            device.BindRenderTarget(target);
            device.SetViewport(0, 0, 16, 16);
            device.SetScissor(0, 0, 8, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.SetPipelineState(pipeline);
            device.BindVertexBuffer(
                vertexBuffer,
                VertexLayouts.Position3Normal3UV2StrideBytes,
                VertexLayout.Position3Normal3UV2
            );
            device.Draw(3, 0);
            device.BindRenderTarget(new RenderTargetHandle(0));
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.Present();

            byte[] pixels = device.ReadRenderTargetPixels(target);
            int left = ((8 * 16) + 4) * 4;
            int right = ((8 * 16) + 12) * 4;
            Assert.True(pixels[left] > 200 && pixels[left + 1] < 50);
            Assert.Equal(0, pixels[right]);
            Assert.Equal(0, pixels[right + 1]);
        }
        finally
        {
            device.DestroyPipelineState(pipeline);
            device.DestroyShader(shader);
            device.DestroyBuffer(vertexBuffer);
            device.DestroyRenderTarget(target);
        }
    }

    [Fact]
    public void Vulkan_srgb_texture_sampling_decodes_to_linear_target()
    {
        CompiledShader compiled = YotsubaShaderCompiler.Compile(SampleTextureShaderSource);
        using var backend = new SilkVulkanBackend();
        backend.Initialize();
        var device = (VulkanClearDevice)backend.Device!;
        RenderTargetHandle target = device.CreateRenderTarget(
            new RenderTargetDesc(
                16,
                16,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: false,
                SampleCount: 1
            )
        );
        float[] triangle =
        [
            -1f, -1f, 0f, 0f, 0f, 1f, 0f, 0f,
            3f, -1f, 0f, 0f, 0f, 1f, 2f, 0f,
            -1f, 3f, 0f, 0f, 0f, 1f, 0f, 2f,
        ];
        ReadOnlySpan<byte> triangleBytes = MemoryMarshal.AsBytes(triangle.AsSpan());
        BufferHandle vertexBuffer = device.CreateBuffer(
            new BufferDesc(triangleBytes.Length, BufferUsage.Vertex)
        );
        device.UpdateBuffer(vertexBuffer, triangleBytes);
        var camera = new CameraFrameConstants(Float4x4.Identity);
        byte[] cameraBytes = new byte[CameraFrameConstants.SizeBytes];
        MemoryMarshal.Write(cameraBytes, in camera);
        BufferHandle cameraBuffer = device.CreateBuffer(
            new BufferDesc(cameraBytes.Length, BufferUsage.Uniform)
        );
        device.UpdateBuffer(cameraBuffer, cameraBytes);
        byte[] texturePixels = [188, 188, 188, 255, 188, 188, 188, 255, 188, 188, 188, 255, 188, 188, 188, 255];
        TextureHandle texture = device.CreateTexture(
            new TextureDesc(2, 2, TextureFormat.RGBA32, TextureColorSpace.SRGB, 1, texturePixels)
        );
        ShaderHandle shader = device.CreateShader(
            new ShaderDesc(
                compiled.VertexGlsl,
                compiled.FragmentGlsl,
                compiled.SpirV,
                compiled.VertexEntry,
                compiled.FragmentEntry
            )
        );
        var pipelineDesc = new PipelineStateDesc(
            shader,
            PrimitiveTopology.TriangleList,
            CullMode.None,
            depthTest: false,
            depthWrite: false,
            blend: BlendMode.None,
            constantBlocks: new[] { new ConstantBlockDesc("CameraFrame", 0, 64) },
            vertexLayout: VertexLayout.Position3Normal3UV2,
            target: target
        );
        PipelineStateHandle pipeline = device.CreatePipelineState(in pipelineDesc);
        try
        {
            device.BindRenderTarget(target);
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.SetPipelineState(pipeline);
            device.BindVertexBuffer(
                vertexBuffer,
                VertexLayouts.Position3Normal3UV2StrideBytes,
                VertexLayout.Position3Normal3UV2
            );
            device.BindConstantBuffer(0, cameraBuffer, 0, 64);
            device.BindTexture(0, texture);
            device.Draw(3, 0);
            device.BindRenderTarget(new RenderTargetHandle(0));
            device.SetViewport(0, 0, 16, 16);
            device.ClearColor(new Color(0f, 0f, 0f, 1f));
            device.Present();

            byte[] pixels = device.ReadRenderTargetPixels(target);
            int center = ((8 * 16) + 8) * 4;
            Assert.InRange(pixels[center], 124, 132);
            Assert.InRange(pixels[center + 1], 124, 132);
            Assert.InRange(pixels[center + 2], 124, 132);
            Assert.Equal(255, pixels[center + 3]);
        }
        finally
        {
            device.DestroyPipelineState(pipeline);
            device.DestroyShader(shader);
            device.DestroyTexture(texture);
            device.DestroyBuffer(cameraBuffer);
            device.DestroyBuffer(vertexBuffer);
            device.DestroyRenderTarget(target);
        }
    }
}
