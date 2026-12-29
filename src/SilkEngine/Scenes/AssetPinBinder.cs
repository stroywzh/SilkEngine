using System.Collections.Concurrent;
using System.Reflection;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Internal;

namespace SilkEngine.Scenes;

/// <summary>Pins the assets referenced by component fields and by the materials those components reference.</summary>
internal static class AssetPinBinder
{
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> s_assetHandleFields = new();

    /// <summary>Loads and pins every asset referenced by <paramref name="created"/>; pins are added to <paramref name="pins"/>.</summary>
    internal static void Apply(
        List<GameObject> created,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins
    )
    {
        foreach (GameObject gameObject in created)
        {
            foreach (Component component in EnumerateComponents(gameObject))
            {
                foreach (FieldInfo field in AssetHandleFields(component.GetType()))
                {
                    if (
                        field.GetValue(component) is not AssetHandle assetHandle
                        || !assetHandle.IsValid
                    )
                        continue;

                    Type? expected = HandleAssetType(field.FieldType);

                    if (pins.TryGetValue(assetHandle, out AssetHandle<IAsset>? existing))
                    {
                        EnsurePinType(existing, expected, component, field);
                        continue;
                    }

                    AssetHandle<IAsset> pin = AssetSystemHost.LoadHandle(assetHandle);
                    try
                    {
                        EnsurePinType(pin, expected, component, field);
                    }
                    catch
                    {
                        pin.Dispose();
                        throw;
                    }

                    pins.Add(assetHandle, pin);
                    PinMaterialDependencies(pin, pins);
                }
            }
        }
    }

    // Material references are resolved eagerly like component references: the scene owns one pin per GUID, so a
    // shader or texture shared by several materials is loaded and released once.
    private static void PinMaterialDependencies(
        AssetHandle<IAsset> pin,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins
    )
    {
        if (pin.Asset is not Material material)
            return;

        PinDependency(material.Shader, typeof(Shader), pins, material);
        PinDependency(material.MainTexture, typeof(Texture), pins, material);
    }

    private static void PinDependency(
        AssetHandle assetHandle,
        Type expected,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins,
        Material owner
    )
    {
        if (!assetHandle.IsValid)
            return;

        if (pins.TryGetValue(assetHandle, out AssetHandle<IAsset>? existing))
        {
            EnsureDependencyType(existing, expected, owner);
            return;
        }

        AssetHandle<IAsset> pin;
        try
        {
            pin = AssetSystemHost.LoadHandle(assetHandle);
        }
        catch (AssetLoadException error)
        {
            throw new AssetLoadException(
                error.Reason,
                $"Material '{owner.AssetHandle}' references a missing or unreadable {expected.Name} asset "
                    + $"'{assetHandle}': {error.Message}",
                error
            );
        }

        try
        {
            EnsureDependencyType(pin, expected, owner);
        }
        catch
        {
            pin.Dispose();
            throw;
        }

        pins.Add(assetHandle, pin);
    }

    private static void EnsureDependencyType(
        AssetHandle<IAsset> pin,
        Type expected,
        Material owner
    )
    {
        if (expected.IsInstanceOfType(pin.Asset))
            return;

        throw new InvalidDataException(
            $"Material '{owner.AssetHandle}' references asset '{pin}' as {expected.Name}, "
                + $"but it is a '{pin.Asset.GetType().Name}'."
        );
    }

    // AssetHandle<T> declares the asset type its field expects; the non-generic base carries no type to check.
    private static Type? HandleAssetType(Type fieldType)
    {
        if (
            fieldType.IsGenericType
            && fieldType.GetGenericTypeDefinition() == typeof(AssetHandle<>)
        )
            return fieldType.GetGenericArguments()[0];

        return null;
    }

    private static void EnsurePinType(
        AssetHandle<IAsset> pin,
        Type? expected,
        Component component,
        FieldInfo field
    )
    {
        if (expected is null || expected.IsInstanceOfType(pin.Asset))
            return;

        throw new InvalidDataException(
            $"Asset {pin} referenced by {component.GetType().Name}.{field.Name} "
                + $"must be a '{expected.Name}'."
        );
    }

    private static IEnumerable<Component> EnumerateComponents(GameObject gameObject)
    {
        yield return gameObject.Transform;

        IReadOnlyList<Component> components = gameObject.Components;
        for (int i = 0; i < components.Count; i++)
            yield return components[i];
    }

    private static FieldInfo[] AssetHandleFields(Type type) =>
        s_assetHandleFields.GetOrAdd(
            type,
            static componentType =>
                componentType
                    .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(static field =>
                        typeof(AssetHandle).IsAssignableFrom(field.FieldType)
                    )
                    .ToArray()
        );
}
