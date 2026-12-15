using SilkEngine.Asset;
using SilkEngine.Asset.Internal;
using SilkEngine.Rendering;

namespace SilkEngine.Scenes;

/// <summary>Captures the active scene instances into the per-frame snapshot the render thread consumes.</summary>
/// <remarks>Main thread only; runs after LateUpdate so late camera and transform changes belong to this frame.</remarks>
internal static class SceneRenderCollector
{
    private static readonly List<SceneMeshDraw> s_draws = new();
    private static SceneMeshDraw[] s_drawBuffer = Array.Empty<SceneMeshDraw>();
    private static Camera? s_reportedInvalidCamera;

    /// <summary>Builds the snapshot of every active scene; <c>null</c> when no scene instance is loaded.</summary>
    internal static SceneFrameSnapshot? Capture()
    {
        IReadOnlyList<SceneInstance> active = Scene.ActiveInstances;
        if (active.Count == 0)
            return null;

        s_draws.Clear();
        SceneCameraSnapshot camera = default;
        int cameraDepth = int.MinValue;

        for (int instanceIndex = 0; instanceIndex < active.Count; instanceIndex++)
            CaptureInstance(active[instanceIndex], ref camera, ref cameraDepth);

        return new SceneFrameSnapshot(camera, CopyDraws());
    }

    private static void CaptureInstance(
        SceneInstance instance,
        ref SceneCameraSnapshot camera,
        ref int cameraDepth
    )
    {
        if (!instance.IsActive)
            return;

        IReadOnlyList<GameObject> entities = instance.Entities;
        for (int entityIndex = 0; entityIndex < entities.Count; entityIndex++)
        {
            GameObject entity = entities[entityIndex];

            // Game code may destroy an entity during play; the instance list keeps the reference, the store does not.
            if (!ReferenceEquals(GameObject.Find(entity.Id), entity))
                continue;

            if (!entity.ActiveInHierarchy)
                continue;

            Camera? candidate = entity.GetComponent<Camera>();
            if (
                candidate is not null
                && candidate.IsActiveAndEnabled
                && candidate.Depth > cameraDepth
                && TryBuildCamera(candidate, out SceneCameraSnapshot candidateCamera)
            )
            {
                camera = candidateCamera;
                cameraDepth = candidate.Depth;
            }

            MeshRenderer? renderer = entity.GetComponent<MeshRenderer>();
            if (renderer is not null && renderer.IsActiveAndEnabled && renderer.Mesh.IsValid)
            {
                s_draws.Add(
                    new SceneMeshDraw(
                        renderer.Mesh.AssetId,
                        WorldMatrix(entity),
                        BuildMaterial(renderer)
                    )
                );
            }
        }
    }

    // Copies the material values on the main thread; the scene pins the material and its dependencies.
    private static SceneMaterialSnapshot BuildMaterial(MeshRenderer renderer)
    {
        AssetGuid materialId = renderer.Material.AssetId;
        if (
            !materialId.IsValid
            || !AssetSystemHost.TryGet<Material>(materialId, out Material material)
        )
            return SceneMaterialSnapshot.Default;

        return new SceneMaterialSnapshot(
            materialId,
            material.Shader.AssetId,
            material.MainTexture.AssetId,
            material.BaseColor
        );
    }

    private static ReadOnlyMemory<SceneMeshDraw> CopyDraws()
    {
        int count = s_draws.Count;
        if (s_drawBuffer.Length < count)
            s_drawBuffer = new SceneMeshDraw[Math.Max(count, 4)];

        for (int i = 0; i < count; i++)
            s_drawBuffer[i] = s_draws[i];

        return new ReadOnlyMemory<SceneMeshDraw>(s_drawBuffer, 0, count);
    }

    private static Float4x4 WorldMatrix(GameObject entity)
    {
        Transform transform = entity.Transform;
        return Float4x4.FromTRS(transform.Position, transform.Rotation, transform.LossyScale);
    }

    private static bool TryBuildCamera(Camera camera, out SceneCameraSnapshot snapshot)
    {
        float fieldOfView = camera.FieldOfViewDegrees;
        float nearPlane = camera.NearPlane;
        float farPlane = camera.FarPlane;

        if (
            !(fieldOfView > 0f && fieldOfView < 180f)
            || !(nearPlane > 0f)
            || !(farPlane > nearPlane)
        )
        {
            ReportInvalidCamera(camera, fieldOfView, nearPlane, farPlane);
            snapshot = default;
            return false;
        }

        Transform transform = camera.GameObject.Transform;
        Vector3 position = transform.Position;
        Vector3 forward = transform.Forward;
        Vector3 up = transform.Up;

        snapshot = new SceneCameraSnapshot(
            Float4x4.LookAt(position, position + forward, up),
            fieldOfView,
            nearPlane,
            farPlane
        );
        return true;
    }

    private static void ReportInvalidCamera(Camera camera, float fov, float near, float far)
    {
        if (ReferenceEquals(s_reportedInvalidCamera, camera))
            return;

        s_reportedInvalidCamera = camera;
        Log.Error(
            $"Camera on entity {camera.GameObject.Id} has invalid parameters "
                + $"(fov={fov}, near={near}, far={far}); it is ignored."
        );
    }
}
