using SilkEngine.Asset;
using SilkEngine.Asset.Internal;
using SilkEngine.Rendering;

namespace SilkEngine.Scenes;

/// <summary>Registers the default scene collectors that publish typed per-frame records.</summary>
/// <remarks>Main thread only; collectors run after LateUpdate so late transforms belong to this frame.</remarks>
internal static class SceneRenderCollector
{
    private static readonly HashSet<Camera> s_reportedInvalidCameras = new();
    internal static void Register(FrameInputLayout layout)
    {
        layout.Register<CameraCandidate>(CaptureCameras);
        layout.Register<MeshFrameRecord>(CaptureMeshes);
        layout.Register<MaterialFrameRecord>(CaptureMaterials);
    }

    private static void CaptureCameras(List<CameraCandidate> output)
    {
        ForEachActiveEntity((instance, entity) =>
        {
            Camera? camera = entity.GetComponent<Camera>();
            if (
                camera is null
                || !camera.IsActiveAndEnabled
                || !TryBuildCamera(camera, out CameraCandidate candidate)
            )
                return;
            output.Add(candidate);
        });
    }

    private static void CaptureMeshes(List<MeshFrameRecord> output)
    {
        ForEachActiveEntity((instance, entity) =>
        {
            MeshRenderer? renderer = entity.GetComponent<MeshRenderer>();
            if (renderer is null || !renderer.IsActiveAndEnabled || !renderer.Mesh.IsValid)
                return;
            output.Add(
                new MeshFrameRecord(
                    renderer.Mesh,
                    renderer.Material.IsValid ? renderer.Material : AssetHandle<Material>.Invalid,
                    WorldMatrix(entity)
                )
            );
        });
    }

    private static void CaptureMaterials(List<MaterialFrameRecord> output)
    {
        ForEachActiveEntity((instance, entity) =>
        {
            MeshRenderer? renderer = entity.GetComponent<MeshRenderer>();
            if (
                renderer is null
                || !renderer.IsActiveAndEnabled
                || !renderer.Material.IsValid
            )
                return;

            AssetHandle<Material> handle = renderer.Material;
            if (!AssetSystemHost.TryGet<Material>(handle, out Material material))
                return;

            output.Add(
                new MaterialFrameRecord(
                    handle,
                    material.Shader,
                    material.MainTexture,
                    material.BaseColor
                )
            );
        });
    }

    private static void ForEachActiveEntity(Action<SceneInstance, GameObject> visit)
    {
        IReadOnlyList<SceneInstance> active = Scene.ActiveInstances;
        for (int instanceIndex = 0; instanceIndex < active.Count; instanceIndex++)
        {
            SceneInstance instance = active[instanceIndex];
            if (!instance.IsActive)
                continue;

            IReadOnlyList<GameObject> entities = instance.Entities;
            for (int entityIndex = 0; entityIndex < entities.Count; entityIndex++)
            {
                GameObject entity = entities[entityIndex];
                if (!ReferenceEquals(GameObject.Find(entity.Id), entity))
                    continue;
                if (!entity.ActiveInHierarchy)
                    continue;
                visit(instance, entity);
            }
        }
    }

    private static Float4x4 WorldMatrix(GameObject entity)
    {
        Transform transform = entity.Transform;
        return Float4x4.FromTRS(transform.Position, transform.Rotation, transform.LossyScale);
    }

    private static bool TryBuildCamera(Camera camera, out CameraCandidate candidate)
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
            candidate = default;
            return false;
        }

        Transform transform = camera.GameObject.Transform;
        Vector3 position = transform.Position;
        candidate = new CameraCandidate(
            Float4x4.LookAt(position, position + transform.Forward, transform.Up),
            fieldOfView,
            nearPlane,
            farPlane,
            camera.Depth
        );
        return true;
    }

    private static void ReportInvalidCamera(Camera camera, float fov, float near, float far)
    {
        if (!s_reportedInvalidCameras.Add(camera))
            return;

        Log.Error(
            $"Camera on entity {camera.GameObject.Id} has invalid parameters "
                + $"(fov={fov}, near={near}, far={far}); it is ignored."
        );
    }
}
