namespace SilkEngine.Rendering;
//TODO: Default实现之后干掉，让Camera组件负责这些东西而不是Rendering硬编码。

/// <summary>Default perspective camera parameters shared by the scene camera and the built-in 3D draw path.</summary>
/// <remarks>Angles are in degrees because camera authoring works in degrees; convert with <see cref="EngineMath.Deg2Rad"/>.</remarks>
public static class CameraDefaults
{
    /// <summary>Vertical field of view in degrees.</summary>
    public const float FieldOfViewDegrees = 60f;

    /// <summary>Near clip distance in world units.</summary>
    public const float NearPlane = 0.1f;

    /// <summary>Far clip distance in world units.</summary>
    public const float FarPlane = 1000f;
}
