using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Internal;
using SilkEngine.Asset.Payload;
using SilkEngine.Rendering;
using SilkEngine.Rendering.Assets;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class AssetLifecycleTests
{
    [Fact]
    public void Render_pins_require_the_store_retention_to_still_be_held()
    {
        var lifetime = new AssetLifetime();
        Assert.True(lifetime.TryAddRenderTicket());
        lifetime.ReleaseTicket();
        Assert.True(lifetime.ReleaseRetention());
        Assert.False(lifetime.TryAddRenderTicket());
    }

    [Fact]
    public void Unload_of_an_unknown_asset_does_not_report_success_from_another_thread()
    {
        var handle = new AssetHandle<IAsset>(new AssetGuid(Guid.NewGuid()));
        Assert.False(global::SilkEngine.Assets.Unload(handle));
    }

    [Fact]
    public void Ready_queued_before_unload_does_not_reacquire_a_pin_or_upload()
    {
        AssetRecordStore store = AssetSystemHost.Store;
        AssetGuid guid = new(Guid.NewGuid());
        DrainNotifications();
        try
        {
            RegisterTestAsset(store, guid);
            Assert.True(store.Unload(guid, Environment.TickCount64, defer: true, TimeSpan.FromMinutes(1)));
            store.Commit();

            var uploader = new CountingUploader();
            var table = new RenderAssetBindingTable(new IAssetUploader[] { uploader });
            var device = new TestDevice();
            try
            {
                table.Drain(device);

                Assert.Equal(0, uploader.Attempts);
                Assert.Equal(0, table.BoundCount);
                Assert.Equal(0, table.PendingCount);
            }
            finally
            {
                store.Advance(120);
                store.Commit();
                table.Drain(device);
                table.Dispose(device);
            }
        }
        finally
        {
            CleanupRecord(store, guid);
        }
    }

    [Fact]
    public void Ready_for_a_retained_asset_still_adopts_and_uploads_it()
    {
        AssetRecordStore store = AssetSystemHost.Store;
        AssetGuid guid = new(Guid.NewGuid());
        DrainNotifications();
        try
        {
            RegisterTestAsset(store, guid);
            var uploader = new CountingUploader();
            var table = new RenderAssetBindingTable(new IAssetUploader[] { uploader });
            var device = new TestDevice();
            try
            {
                table.Drain(device);

                Assert.Equal(1, uploader.Attempts);
                Assert.Equal(1, table.BoundCount);
            }
            finally
            {
                store.Unload(guid, Environment.TickCount64, defer: true, TimeSpan.Zero);
                store.Commit();
                table.Drain(device);
                store.Advance(1);
                store.Commit();
                table.Drain(device);
                table.Dispose(device);
            }
        }
        finally
        {
            CleanupRecord(store, guid);
        }
    }

    private static void RegisterTestAsset(AssetRecordStore store, AssetGuid guid)
    {
        var draft = new AssetDraft(new EmptyPayload())
        {
            AssetFactory = handle => new LifecycleAsset(handle),
        };
        store.Register(guid, draft, out bool added);
        Assert.True(added);
        store.Commit();
    }

    private static void CleanupRecord(AssetRecordStore store, AssetGuid guid)
    {
        store.Unload(guid, Environment.TickCount64, defer: false, TimeSpan.Zero);
        store.Advance(3600);
        store.Commit();
        DrainNotifications();
    }

    private static void DrainNotifications()
    {
        while (AssetNotificationStore.TryTakeReady(out _)) { }
        while (AssetNotificationStore.TryTakeRetentionReleased(out _)) { }
        while (AssetNotificationStore.TryTakeRemoved(out _)) { }
    }

    private sealed class LifecycleAsset : AssetBase
    {
        public LifecycleAsset(AssetHandle retention)
            : base(retention) { }

        public override string AssetTypeName => "test.lifecycle";
    }

    private sealed class CountingUploader : IAssetUploader
    {
        internal int Attempts { get; private set; }
        public Type AssetType => typeof(LifecycleAsset);

        public AssetUploadResult TryUpload(
            in AssetUploadContext context,
            out IRuntimeBinding binding
        )
        {
            Attempts++;
            binding = new LifecycleBinding();
            return AssetUploadResult.Uploaded;
        }
    }

    private sealed class LifecycleBinding : IRuntimeBinding
    {
        public void Destroy(IRenderDevice device) { }
    }
}
