using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class PassRegistryTests
{
    private sealed record Token(string Name);

    [Fact]
    public void Add_rejects_an_occupied_order_index()
    {
        var registry = new PassRegistry<Token>();
        var first = new RenderPassId("engine", "first");
        var second = new RenderPassId("app", "second");
        registry.Add(first, 100, new Token("first"));

        Assert.Throws<InvalidOperationException>(() => registry.Add(second, 100, new Token("second")));
        Assert.Single(registry.Ordered);
    }

    [Fact]
    public void Add_rejects_a_duplicate_pass_id()
    {
        var registry = new PassRegistry<Token>();
        var id = new RenderPassId("engine", "opaque");
        registry.Add(id, 100, new Token("first"));

        Assert.Throws<InvalidOperationException>(() => registry.Add(id, 200, new Token("second")));
        Assert.Single(registry.Ordered);
    }

    [Fact]
    public void Replace_preserves_the_id_and_order_index()
    {
        var registry = new PassRegistry<Token>();
        var id = new RenderPassId("engine", "opaque");
        registry.Add(id, 300, new Token("original"));

        registry.Replace(id, new Token("replacement"));

        var entry = Assert.Single(registry.Ordered);
        Assert.Equal(id, entry.Id);
        Assert.Equal(300, entry.OrderIndex);
        Assert.Equal("replacement", entry.Value.Name);
    }

    [Fact]
    public void Replace_rejects_an_unknown_id()
    {
        var registry = new PassRegistry<Token>();
        Assert.Throws<KeyNotFoundException>(() =>
            registry.Replace(new RenderPassId("app", "missing"), new Token("replacement")));
    }

    [Fact]
    public void Move_rejects_an_occupied_order_index()
    {
        var registry = new PassRegistry<Token>();
        var first = new RenderPassId("app", "first");
        var second = new RenderPassId("app", "second");
        registry.Add(first, 100, new Token("first"));
        registry.Add(second, 200, new Token("second"));

        Assert.Throws<InvalidOperationException>(() => registry.Move(first, 200));
        Assert.Equal(new[] { 100, 200 }, registry.Ordered.Select(static entry => entry.OrderIndex));
    }

    [Fact]
    public void Remove_rejects_a_required_pass_and_releases_an_optional_slot()
    {
        var registry = new PassRegistry<Token>();
        var required = new RenderPassId("engine", "opaque");
        var optional = new RenderPassId("app", "debug");
        registry.Add(required, 100, new Token("opaque"));
        registry.Add(optional, 200, new Token("debug"), canRemove: true);

        Assert.Throws<InvalidOperationException>(() => registry.Remove(required));
        Assert.True(registry.Remove(optional));
        registry.Add(new RenderPassId("app", "replacement"), 200, new Token("replacement"));
    }
}
