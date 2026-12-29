namespace SilkEngine.Rendering;

internal static class RenderGraphCompiler
{
    internal static RenderGraphPlan Compile(
        int graphId,
        IReadOnlyList<GraphResourceEntry> resources,
        IReadOnlyDictionary<GraphResourceKey, GraphResourceEntry> byKey,
        IReadOnlyDictionary<int, RenderPassId> passes,
        IReadOnlyList<GraphResourceUse> uses)
    {
        foreach (GraphResourceUse use in uses)
        {
            if (!passes.TryGetValue(use.OrderIndex, out RenderPassId passId) || passId != use.PassId)
                throw new InvalidOperationException($"Pass '{use.PassId}' is not registered at order {use.OrderIndex}.");
            if (!byKey.ContainsKey(use.Key))
                throw new InvalidOperationException($"Graph resource '{use.Key.Owner}/{use.Key.Name}' is undefined.");
            if (use.ExpectedDescription is { } expected && byKey[use.Key].Description != expected)
                throw new InvalidOperationException($"Pass '{use.PassId}' expects an incompatible resource description.");
        }

        var initialized = new HashSet<GraphResourceKey>(
            resources.Where(static resource => resource.ImportedHandle is not null)
                     .Select(static resource => resource.Key));

        foreach (GraphResourceUse use in uses.OrderBy(static item => item.OrderIndex))
        {
            if (
                use.Access == GraphAccess.Read
                && use.LoadAction is GraphLoadAction.Clear or GraphLoadAction.DontCare
            )
                throw new InvalidOperationException(
                    $"Pass '{use.PassId.Owner}/{use.PassId.Name}' cannot use {use.LoadAction} "
                        + $"when reading '{use.Key.Owner}/{use.Key.Name}'."
                );
            if (use.LoadAction == GraphLoadAction.Load && !initialized.Contains(use.Key))
                throw new InvalidOperationException($"Pass '{use.PassId}' loads '{use.Key.Owner}/{use.Key.Name}' before initialization.");
            if (use.LoadAction is GraphLoadAction.Clear or GraphLoadAction.DontCare)
                initialized.Add(use.Key);

            bool reads = use.Access is GraphAccess.Read or GraphAccess.ReadWrite;
            bool writes = use.Access is GraphAccess.Write or GraphAccess.ReadWrite;
            if (reads && !initialized.Contains(use.Key))
                throw new InvalidOperationException($"Pass '{use.PassId}' reads '{use.Key.Owner}/{use.Key.Name}' before a write.");
            if (writes)
            {
                initialized.Add(use.Key);
            }
        }

        RenderPassId[] order = passes.OrderBy(static pair => pair.Key).Select(static pair => pair.Value).ToArray();
        RenderHandle[] imports = resources.Where(static resource => resource.ImportedHandle.HasValue)
            .Select(static resource => resource.ImportedHandle!.Value).ToArray();
        GraphResourceKey[] transients = resources.Where(static resource => !resource.ImportedHandle.HasValue)
            .Select(static resource => resource.Key).ToArray();
        Dictionary<GraphResourceKey, int> indexes = resources.ToDictionary(
            static resource => resource.Key, static resource => resource.Index);
        Dictionary<GraphResourceKey, RenderHandle> imported = resources
            .Where(static resource => resource.ImportedHandle.HasValue)
            .ToDictionary(static resource => resource.Key, static resource => resource.ImportedHandle!.Value);
        Dictionary<GraphResourceKey, GraphResourceDescription> descriptions = resources.ToDictionary(
            static resource => resource.Key,
            static resource => resource.Description
        );
        return new RenderGraphPlan(graphId, order, imports, transients, indexes, imported, descriptions);
    }
}
