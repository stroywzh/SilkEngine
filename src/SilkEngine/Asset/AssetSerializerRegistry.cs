using System.Diagnostics.CodeAnalysis;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Internal.Serializer;

namespace SilkEngine.Asset;

/// <summary>Maps asset type ids to serializers; registration is startup-only.</summary>
internal static class AssetSerializerRegistry
{
    private static readonly Lock s_lock = new();

    /// <summary>Registers <paramref name="serializer"/> for its type id; a later registration replaces the earlier one.</summary>
    public static void Register(IAssetSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(serializer);

        lock (s_lock)
            Application.AssetSerializers[serializer.Type] = serializer;
    }

    /// <summary>Finds the serializer registered for <paramref name="type"/>.</summary>
    public static bool TryGet(
        AssetTypeId type,
        [MaybeNullWhen(false)] out IAssetSerializer serializer
    )
    {
        lock (s_lock)
            return Application.AssetSerializers.TryGetValue(type, out serializer!);
    }

    /// <summary>Registers the built-in serializers (texture, mesh, shader, material, scene and prefab today).</summary>
    public static void RegisterDefaults()
    {
        Register(new TextureSerializer());
        Register(new MeshSerializer());
        Register(new ShaderSerializer());
        Register(new MaterialSerializer());
        Register(new SceneSerializer());
        Register(new PrefabSerializer());
    }
}
