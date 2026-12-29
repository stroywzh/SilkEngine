using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace SilkEngine.Rendering.Vulkan;

internal sealed record VulkanQueueFamilyInfo(uint QueueCount, bool Graphics, bool PresentCapable)
{
    public uint Flags { get; init; }
}

internal sealed record VulkanDeviceInfo(
    string Name,
    string ApiVersion,
    uint DriverVersion,
    uint VendorId,
    uint DeviceId,
    PhysicalDeviceType Type,
    IReadOnlyList<VulkanQueueFamilyInfo> QueueFamilies
);

/// <summary>Creates a temporary Vulkan instance and reports the real physical devices visible on this machine.</summary>
internal static unsafe class VulkanEnvironmentProbe
{
    internal static IReadOnlyList<VulkanDeviceInfo> Probe()
    {
        using Vk vk = Vk.GetApi();
        ApplicationInfo application = new()
        {
            SType = StructureType.ApplicationInfo,
            ApplicationVersion = Vk.MakeVersion(1, 0, 0),
            EngineVersion = Vk.MakeVersion(1, 0, 0),
            ApiVersion = Vk.MakeVersion(1, 1, 0),
        };
        InstanceCreateInfo createInfo = new()
        {
            SType = StructureType.InstanceCreateInfo,
            PApplicationInfo = &application,
        };
        Result result = vk.CreateInstance(in createInfo, null, out Instance instance);
        if (result != Result.Success)
            throw new RenderDeviceException(
                $"Vulkan instance creation failed: {result}."
            );

        try
        {
            uint deviceCount = 0;
            result = vk.EnumeratePhysicalDevices(instance, ref deviceCount, null);
            if (result != Result.Success)
                throw new RenderDeviceException(
                    $"Vulkan physical device enumeration failed: {result}."
                );
            PhysicalDevice[] devices = new PhysicalDevice[deviceCount];
            if (deviceCount > 0)
            {
                fixed (PhysicalDevice* devicePointer = devices)
                    result = vk.EnumeratePhysicalDevices(instance, ref deviceCount, devicePointer);
                if (result != Result.Success)
                    throw new RenderDeviceException(
                        $"Vulkan physical device read failed: {result}."
                    );
            }

            var output = new List<VulkanDeviceInfo>((int)deviceCount);
            foreach (PhysicalDevice device in devices)
            {
                vk.GetPhysicalDeviceProperties(device, out PhysicalDeviceProperties properties);
                uint familyCount = 0;
                vk.GetPhysicalDeviceQueueFamilyProperties(device, ref familyCount, null);
                QueueFamilyProperties[] families = new QueueFamilyProperties[familyCount];
                if (familyCount > 0)
                {
                    fixed (QueueFamilyProperties* familyPointer = families)
                        vk.GetPhysicalDeviceQueueFamilyProperties(device, ref familyCount, familyPointer);
                }

                var queueFamilies = new List<VulkanQueueFamilyInfo>((int)familyCount);
                foreach (QueueFamilyProperties family in families)
                {
                    queueFamilies.Add(
                        new VulkanQueueFamilyInfo(
                            family.QueueCount,
                            family.QueueFlags.HasFlag(QueueFlags.GraphicsBit),
                            PresentCapable: false
                        )
                        {
                            Flags = (uint)family.QueueFlags,
                        }
                    );
                }
                output.Add(
                    new VulkanDeviceInfo(
                        Marshal.PtrToStringUTF8((nint)properties.DeviceName) ?? string.Empty,
                        properties.ApiVersion.ToString(),
                        properties.DriverVersion,
                        properties.VendorID,
                        properties.DeviceID,
                        properties.DeviceType,
                        queueFamilies
                    )
                );
            }
            return output;
        }
        finally
        {
            vk.DestroyInstance(instance, null);
        }
    }
}
