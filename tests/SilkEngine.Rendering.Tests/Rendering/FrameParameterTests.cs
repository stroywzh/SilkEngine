using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class FrameParameterTests
{
    private readonly record struct CameraData(int FrameIndex);

    [Fact]
    public void Struct_value_round_trips_through_a_typed_key()
    {
        var key = new FrameParameterKey<CameraData>("test", "camera");
        var schema = new PassParameterSchemaBuilder();
        var producer = new RenderPassId("test", "producer");
        var consumer = new RenderPassId("test", "consumer");
        schema.Produces(producer, 100, key);
        schema.Consumes(consumer, 200, key);
        FrameParameters parameters = schema.Build().CreateStore();

        parameters.Set(key, new CameraData(42));

        Assert.Equal(new CameraData(42), parameters.Get(key));
    }

    [Fact]
    public void Get_throws_when_the_producer_did_not_write_this_frame()
    {
        var key = new FrameParameterKey<CameraData>("test", "camera");
        var schema = new PassParameterSchemaBuilder();
        schema.Produces(new RenderPassId("test", "producer"), 100, key);
        schema.Consumes(new RenderPassId("test", "consumer"), 200, key);
        FrameParameters parameters = schema.Build().CreateStore();

        Assert.Throws<InvalidOperationException>(() => parameters.Get(key));
    }

    [Fact]
    public void Reset_clears_the_value_between_frames()
    {
        var key = new FrameParameterKey<CameraData>("test", "camera");
        var schema = new PassParameterSchemaBuilder();
        schema.Produces(new RenderPassId("test", "producer"), 100, key);
        schema.Consumes(new RenderPassId("test", "consumer"), 200, key);
        FrameParameters parameters = schema.Build().CreateStore();
        parameters.Set(key, new CameraData(1));

        parameters.ResetFrame();

        Assert.Throws<InvalidOperationException>(() => parameters.Get(key));
    }

    [Fact]
    public void Struct_set_and_get_do_not_allocate_after_schema_creation()
    {
        var key = new FrameParameterKey<CameraData>("test", "camera");
        var schema = new PassParameterSchemaBuilder();
        schema.Produces(new RenderPassId("test", "producer"), 100, key);
        schema.Consumes(new RenderPassId("test", "consumer"), 200, key);
        FrameParameters parameters = schema.Build().CreateStore();
        for (int i = 0; i < 32; i++)
        {
            parameters.ResetFrame();
            parameters.Set(key, new CameraData(i));
            _ = parameters.Get(key);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 512; i++)
        {
            parameters.ResetFrame();
            parameters.Set(key, new CameraData(i));
            _ = parameters.Get(key);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }
}
