using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Rendering;
using SilkEngine.Rendering.Assets;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class AssetUploadSchedulerTests
{
    [Fact]
    public void Successful_upload_keeps_the_record_payload_for_a_later_reupload()
    {
        AssetGuid guid = new(Guid.NewGuid());
        var payload = new CountingPayload();
        var lease = new PayloadLease(payload);
        var view = new AssetView(guid, new TestAsset(guid), lease, new AssetLifetime());
        var host = new TestHost(view);
        var uploader = new TestUploader();
        var scheduler = new AssetUploadScheduler(new object(), new IAssetUploader[] { uploader });
        scheduler.AddPending(guid);

        try
        {
            scheduler.UploadPending(new TestDevice(), host);

            Assert.Equal(0, scheduler.PendingCount);
            Assert.Single(host.Bindings);
            Assert.True(lease.TryBorrow<CountingPayload>(out _));
            Assert.Equal(0, payload.DisposeCount);
        }
        finally
        {
            lease.Consume();
        }
    }

    [Fact]
    public void Throwing_upload_keeps_pending_pin_and_payload_for_the_next_frame()
    {
        AssetGuid guid = new(Guid.NewGuid());
        var payload = new CountingPayload();
        var lease = new PayloadLease(payload);
        var view = new AssetView(guid, new TestAsset(guid), lease, new AssetLifetime());
        var host = new TestHost(view);
        var uploader = new TestUploader { ThrowOnUpload = true };
        var scheduler = new AssetUploadScheduler(new object(), new IAssetUploader[] { uploader });
        scheduler.AddPending(guid);

        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                scheduler.UploadPending(new TestDevice(), host)
            );
            Assert.Equal(1, scheduler.PendingCount);
            Assert.Equal(0, host.DropPinCount);
            Assert.True(lease.TryBorrow<CountingPayload>(out _));

            uploader.ThrowOnUpload = false;
            scheduler.UploadPending(new TestDevice(), host);

            Assert.Equal(0, scheduler.PendingCount);
            Assert.Single(host.Bindings);
            Assert.True(lease.TryBorrow<CountingPayload>(out _));
        }
        finally
        {
            lease.Consume();
        }
    }

    private sealed class TestUploader : IAssetUploader
    {
        public bool ThrowOnUpload { get; set; }
        public Type AssetType => typeof(TestAsset);

        public AssetUploadResult TryUpload(
            in AssetUploadContext context,
            out IRuntimeBinding binding
        )
        {
            if (ThrowOnUpload)
                throw new InvalidOperationException("Injected upload failure.");

            binding = new TestBinding();
            return AssetUploadResult.Uploaded;
        }
    }

    private sealed class TestHost(AssetView view) : IAssetUploadHost
    {
        internal List<IRuntimeBinding> Bindings { get; } = new();
        internal int DropPinCount { get; private set; }

        bool IAssetUploadHost.TryGetView(AssetGuid assetId, out AssetView value)
        {
            value = view;
            return assetId == view.Guid;
        }

        bool IAssetUploadHost.IsBound(AssetGuid assetId) => false;

        void IAssetUploadHost.DropPin(AssetGuid assetId) => DropPinCount++;

        void IAssetUploadHost.CountDropped() { }

        void IAssetUploadHost.AddUploadedBinding(AssetGuid assetId, IRuntimeBinding binding) =>
            Bindings.Add(binding);

        void IAssetUploadHost.ReportUploadFailure(
            IRenderDevice device,
            AssetGuid assetId,
            IAsset asset,
            IAssetUploader uploader
        ) { }
    }

    private sealed class TestAsset(AssetGuid guid) : IAsset
    {
        public AssetGuid Guid { get; } = guid;
    }

    private sealed class TestBinding : IRuntimeBinding
    {
        public void Destroy(IRenderDevice device) { }
    }

    private sealed class CountingPayload : IAssetPayload
    {
        internal int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }
}
