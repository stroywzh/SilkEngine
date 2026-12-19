using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class PassConfigurationTests
{
    private readonly record struct VisibilityData(int Count);

    [Fact]
    public void Configure_registers_a_typed_producer_and_consumer()
    {
        var key = new FrameParameterKey<VisibilityData>("engine", "visibility");
        var producerId = new RenderPassId("engine", "cull");
        var consumerId = new RenderPassId("engine", "opaque");
        var schema = new PassParameterSchemaBuilder();
        var producer = new ProbePass(builder => builder.Produces(key), _ => { });
        var consumer = new ProbePass(builder => builder.Consumes(key), _ => { });

        producer.Configure(new PassConfigurationBuilder(producerId, 100, schema));
        consumer.Configure(new PassConfigurationBuilder(consumerId, 200, schema));
        FrameParameters values = schema.Build().CreateStore();
        values.Set(key, new VisibilityData(3));

        Assert.Equal(3, values.Get(key).Count);
    }

    [Fact]
    public void Configure_rejects_a_consumer_without_a_producer()
    {
        var key = new FrameParameterKey<VisibilityData>("engine", "visibility");
        var schema = new PassParameterSchemaBuilder();
        schema.Consumes(new RenderPassId("engine", "opaque"), 200, key);

        Assert.Throws<InvalidOperationException>(() => schema.Build());
    }

    [Fact]
    public void Configure_rejects_two_producers_for_the_same_key()
    {
        var key = new FrameParameterKey<VisibilityData>("engine", "visibility");
        var schema = new PassParameterSchemaBuilder();
        schema.Produces(new RenderPassId("engine", "producer-a"), 100, key);
        schema.Produces(new RenderPassId("engine", "producer-b"), 200, key);
        Assert.Throws<InvalidOperationException>(() => schema.Build());
    }

    [Fact]
    public void Configure_rejects_consumer_ordered_before_its_producer()
    {
        var key = new FrameParameterKey<VisibilityData>("engine", "visibility");
        var schema = new PassParameterSchemaBuilder();
        schema.Consumes(new RenderPassId("engine", "consumer"), 100, key);
        schema.Produces(new RenderPassId("engine", "producer"), 200, key);
        Assert.Throws<InvalidOperationException>(() => schema.Build());
    }

    [Fact]
    public void Configure_rejects_same_identity_with_different_value_types()
    {
        var intKey = new FrameParameterKey<int>("engine", "shared");
        var textKey = new FrameParameterKey<string>("engine", "shared");
        var schema = new PassParameterSchemaBuilder();
        schema.Produces(new RenderPassId("engine", "int"), 100, intKey);
        schema.Consumes(new RenderPassId("engine", "text"), 200, textKey);
        Assert.Throws<InvalidOperationException>(() => schema.Build());
    }

    private sealed class ProbePass(
        Action<PassConfigurationBuilder> configure,
        Action<RenderPassContext> execute) : IRenderPass
    {
        public void Configure(PassConfigurationBuilder builder) => configure(builder);
        public void Execute(RenderPassContext context) => execute(context);
    }
}
