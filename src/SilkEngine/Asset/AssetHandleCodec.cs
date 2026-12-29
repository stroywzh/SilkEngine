using System.Collections.Concurrent;
using System.Reflection;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset;

/// <summary>Keeps persistent asset identity text and runtime handles on the asset-system side of the boundary.</summary>
internal static class AssetHandleCodec
{
    private static readonly ConcurrentDictionary<Type, Func<AssetGuid, AssetHandle>> s_factories =
        new();

    internal static AssetHandle<T> CreateReference<T>(AssetGuid id)
        where T : IAsset => new(id);

    internal static bool TryParseReference(string? text, out AssetHandle handle)
    {
        if (AssetGuid.TryParse(text, out AssetGuid id) && id.IsValid)
        {
            handle = new AssetIdentityHandle(id);
            return true;
        }

        handle = AssetHandle.Invalid;
        return false;
    }

    internal static bool TryParseReference(
        Type declaredType,
        string? text,
        out AssetHandle handle
    )
    {
        handle = AssetHandle.Invalid;
        if (!AssetGuid.TryParse(text, out AssetGuid id) || !id.IsValid)
            return false;

        if (declaredType == typeof(AssetHandle))
        {
            handle = new AssetIdentityHandle(id);
            return true;
        }

        if (
            declaredType.IsGenericType
            && declaredType.GetGenericTypeDefinition() == typeof(AssetHandle<>)
        )
        {
            Func<AssetGuid, AssetHandle> factory = s_factories.GetOrAdd(
                declaredType,
                static type =>
                {
                    MethodInfo method = typeof(AssetHandleCodec)
                        .GetMethod(
                            nameof(CreateTypedReference),
                            BindingFlags.NonPublic | BindingFlags.Static
                        )!
                        .MakeGenericMethod(type.GetGenericArguments()[0]);
                    return (Func<AssetGuid, AssetHandle>)
                        method.CreateDelegate(typeof(Func<AssetGuid, AssetHandle>));
                }
            );
            handle = factory(id);
            return true;
        }

        return false;
    }

    internal static string Format(AssetHandle handle) => handle.Id.ToString();

    private static AssetHandle CreateTypedReference<T>(AssetGuid id)
        where T : IAsset => new AssetHandle<T>(id);
}
