using SilkEngine.Rendering;

namespace SilkEngine;

/// <summary>Perspective camera of a scene entity.</summary>
/// <remarks>The effective camera is the enabled camera with the highest <see cref="Depth"/>; ties keep the first one
/// captured. Its world pose comes from the owning entity's transform.</remarks>
[ComponentType("silkengine.camera")]
public sealed class Camera : Component
{
    /// <summary>Vertical field of view in degrees.</summary>
    public float FieldOfViewDegrees = CameraDefaults.FieldOfViewDegrees;

    /// <summary>Near clip distance in world units.</summary>
    public float NearPlane = CameraDefaults.NearPlane;

    /// <summary>Far clip distance in world units.</summary>
    public float FarPlane = CameraDefaults.FarPlane;

    /// <summary>Selection priority; a higher value wins over other active cameras.</summary>
    public int Depth;

    public Camera(GameObject owner)
        : base(owner) { }
}
