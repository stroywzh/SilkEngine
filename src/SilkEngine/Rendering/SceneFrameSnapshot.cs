using SilkEngine.Asset;
//TODO :给这个东西抽一个基类，实在不行直接统一成SceneSnapshot，里面按照ICamera，IRenderableObject来拆分。
// ICamera是Rendering暴露的Camera功能接口，IRenderableObject用于自场景中上传Material，Position，RenderMode(overlay或者其他)，Mesh?，TextureDesc等之后都通过这个传进来。

namespace SilkEngine.Rendering;

/// <summary>Camera selected from the active scenes for one frame.</summary>
public readonly struct SceneCameraSnapshot
{
    /// <summary>Whether a usable scene camera was selected; <c>false</c> for the default value.</summary>
    public bool IsValid { get; }

    /// <summary>World-to-view matrix of the selected camera.</summary>
    public Float4x4 View { get; }

    /// <summary>Vertical field of view in degrees; the render side converts it for the projection.</summary>
    public float FieldOfViewDegrees { get; }

    /// <summary>Near clip distance in view space.</summary>
    public float NearPlane { get; }

    /// <summary>Far clip distance in view space.</summary>
    public float FarPlane { get; }

    internal SceneCameraSnapshot(
        Float4x4 view,
        float fieldOfViewDegrees,
        float nearPlane,
        float farPlane
    )
    {
        IsValid = true;
        View = view;
        FieldOfViewDegrees = fieldOfViewDegrees;
        NearPlane = nearPlane;
        FarPlane = farPlane;
    }
}

/// <summary>Material values attached to one scene mesh draw.</summary>
/// <remarks>Value data copied on the main thread; the render thread never reads a material asset.
/// <see cref="IsValid"/> is false for the built-in default material, whose <see cref="BaseColor"/> is still the
/// tint to draw with.</remarks>
public readonly struct SceneMaterialSnapshot
{
    /// <summary>sRGB display-space RGBA base color of the built-in default material.</summary>
    public static readonly Color DefaultBaseColor = new(0.85f, 0.85f, 0.95f, 1f);

    /// <summary>The built-in default material: invalid identities and <see cref="DefaultBaseColor"/>.</summary>
    public static SceneMaterialSnapshot Default =>
        new(AssetGuid.Invalid, AssetGuid.Invalid, AssetGuid.Invalid, DefaultBaseColor, isValid: false);

    /// <summary>Whether an assigned material produced these values; false for the built-in default material.</summary>
    public bool IsValid { get; }

    /// <summary>Identity of the material asset.</summary>
    public AssetGuid Material { get; }

    /// <summary>Identity of the shader asset; invalid for the built-in default material.</summary>
    public AssetGuid Shader { get; }

    /// <summary>Identity of the main texture asset; invalid when untextured or for the built-in default material.</summary>
    public AssetGuid MainTexture { get; }

    /// <summary>sRGB display-space RGBA base color tint.</summary>
    public Color BaseColor { get; }

    internal SceneMaterialSnapshot(
        AssetGuid material,
        AssetGuid shader,
        AssetGuid mainTexture,
        Color baseColor
    )
        : this(material, shader, mainTexture, baseColor, isValid: true) { }

    private SceneMaterialSnapshot(
        AssetGuid material,
        AssetGuid shader,
        AssetGuid mainTexture,
        Color baseColor,
        bool isValid
    )
    {
        IsValid = isValid;
        Material = material;
        Shader = shader;
        MainTexture = mainTexture;
        BaseColor = baseColor;
    }
}

/// <summary>One mesh instance captured from the active scenes.</summary>
public readonly struct SceneMeshDraw
{
    /// <summary>Asset identity of the mesh.</summary>
    public AssetGuid Mesh { get; }

    /// <summary>Local-to-world matrix of the renderer entity.</summary>
    public Float4x4 World { get; }

    /// <summary>Material values for this draw; the built-in default material when the renderer has no material.</summary>
    public SceneMaterialSnapshot Material { get; }

    internal SceneMeshDraw(AssetGuid mesh, in Float4x4 world, in SceneMaterialSnapshot material)
    {
        Mesh = mesh;
        World = world;
        Material = material;
    }
}

/// <summary>Scene data captured on the main thread for one frame.</summary>
/// <remarks>
/// <para>Captured after LateUpdate and consumed by <see cref="IRenderPipeline.RecordFrame"/>; the render thread
/// never reads scene objects. A snapshot is only valid for the frame that delivered it and must not be cached.</para>
/// <para>The render thread owns the framebuffer size, the aspect ratio and the projection; the snapshot carries the
/// camera view and its field of view/clip planes only.</para>
/// </remarks>
public readonly struct SceneFrameSnapshot
{
    /// <summary>Camera selected for this frame; <see cref="SceneCameraSnapshot.IsValid"/> is false when none is usable.</summary>
    public SceneCameraSnapshot Camera { get; }

    /// <summary>Mesh draws of active entities, in scene entity order.</summary>
    public ReadOnlyMemory<SceneMeshDraw> Draws { get; }

    internal SceneFrameSnapshot(SceneCameraSnapshot camera, ReadOnlyMemory<SceneMeshDraw> draws)
    {
        Camera = camera;
        Draws = draws;
    }
}
