using System.Collections.Concurrent;
using System.Diagnostics;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Core.AssetSystem.Runtime;

/// <summary>Owner-thread asset work driven once per main-loop frame.</summary>
/// <remarks>The engine main loop owns the store: this pump drains commands and decoded drafts, registers,
/// advances the store clock, publishes one snapshot per frame and scans reference counts for deferred releases.
/// Decoding itself stays on the thread pool. Blocking load waiters are completed on the owner thread directly and
/// never depend on the async completion queue.</remarks>
internal sealed class AssetPump
{
    private const int MaxCommandsPerPump = 64;
    private const int MaxDecodedPerPump = 128;

    private readonly SemaphoreSlim _decodeSlots;
    private readonly ConcurrentQueue<DecodeResult> _decoded = new();
    private readonly Queue<AssetLoadRequest> _waiting = new();
    private readonly Dictionary<AssetGuid, List<AssetLoadRequest>> _inFlight = new();
    private readonly HashSet<AssetLoadRequest> _inFlightRequests = new();
    private readonly CancellationTokenSource _decodeCancellation = new();
    private readonly object _decodeGate = new();

    private int _inFlightCount;
    private int _stopped;
    private int _pumping;

    // The store clock advances once per frame; a blocking owner-thread load may pump several times in one frame.
    private ulong _lastAdvanceFrame;

    internal AssetPump()
    {
        _decodeSlots = new SemaphoreSlim(Math.Max(1, Application.AssetSetting.DecodeConcurrency));
    }

    internal bool IsPumping => Volatile.Read(ref _pumping) != 0;

    internal bool IsStopped => Volatile.Read(ref _stopped) != 0;

    /// <summary>Attaches the owner identity, loads the asset table and freezes the serializer registry.</summary>
    internal void Start()
    {
        AssetSystemHost.AttachPump(this);
        try
        {
            AssetSystemHost.Initialize();
        }
        catch
        {
            Shutdown();
            throw;
        }
    }

    /// <summary>Runs one frame of owner-thread asset work.</summary>
    /// <remarks>Re-entrant calls return immediately; a blocking owner-thread load drives this method directly
    /// and must not nest a second pump inside it.</remarks>
    internal void Pump()
    {
        if (Interlocked.Exchange(ref _pumping, 1) != 0)
            return;

        try
        {
            if (Volatile.Read(ref _stopped) != 0)
                return;

            DrainDecoded();
            DrainCommands();

            ulong frameIndex = Time.FrameIndex;
            if (frameIndex != _lastAdvanceFrame)
            {
                AssetSystemHost.Store.Advance(Time.DeltaSeconds);
                _lastAdvanceFrame = frameIndex;
            }

            AssetSystemHost.Store.Commit();
        }
        finally
        {
            Volatile.Write(ref _pumping, 0);
        }
    }

    internal void DrainCompletions(int count)
    {
        AssetSystemHost.Dispatcher.DrainCompletions(count);
    }

    /// <summary>Stop accepting work, fail in-flight requests after the shutdown timeout and detach the owner.</summary>
    internal void Shutdown()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
            return;

        AssetSystemHost.RequestStop();
        _decodeCancellation.Cancel();

        CancelQueuedAndWaiting();

        var stopwatch = Stopwatch.StartNew();
        while (
            Volatile.Read(ref _inFlightCount) > 0
            && stopwatch.Elapsed < Application.AssetSetting.ShutdownTimeout
        )
        {
            DrainDecoded();
            Thread.Sleep(5);
        }

        // Late decodes see Abandoned and dispose their draft instead of enqueueing it; callers already failed.
        lock (_decodeGate)
        {
            foreach (AssetLoadRequest request in _inFlightRequests.ToArray())
            {
                request.Abandoned = true;
                request.Completion.TrySetException(
                    new OperationCanceledException(
                        "The asset pipeline stopped before the request completed."
                    )
                );

                // Abandoned requests leave the pump without a normal completion path.
                AssetSystemHost.Dispatcher.ReleaseAdmission(request);
            }
        }

        DrainDecoded();

        AssetSystemHost.StopCore();

        // Shutdown diagnostics only: the ordering above is unchanged, the counts explain what is still alive.
        int remainingRecords = AssetSystemHost.Store.RecordCount;
        int liveTickets = AssetSystemHost.Store.LiveTicketCount;
        Log.Info(
            $"Asset pump stopped: {remainingRecords} record(s), {liveTickets} live ticket(s), "
                + $"{AssetSystemHost.Store.DeferredCount} deferred release(s), "
                + $"{Volatile.Read(ref _inFlightCount)} in-flight decode(s), "
                + $"{AssetSystemHost.Dispatcher.PendingCount} pending request(s) remain."
        );

        // The pump is one-shot: once no decode is running, the gate and its cancellation source are released.
        int inFlight = Volatile.Read(ref _inFlightCount);
        if (inFlight == 0)
        {
            _decodeCancellation.Dispose();
            _decodeSlots.Dispose();
        }
        else
        {
            // A decode still holds the semaphore or its token; disposing now would fault that task.
            Log.Warning(
                $"Asset pump stopped with {inFlight} decode(s) still running; decode resources are left undisposed."
            );
        }
    }

    private void CancelQueuedAndWaiting()
    {
        while (_waiting.Count > 0)
            AssetSystemHost.Dispatcher.CompleteCanceled(_waiting.Dequeue());

        while (AssetSystemHost.Dispatcher.TryDequeueCommand(out AssetCommand command))
        {
            switch (command.Kind)
            {
                case AssetCommandKind.Load when command.Request is { } request:
                    AssetSystemHost.Dispatcher.CompleteCanceled(request);
                    break;

                case AssetCommandKind.Unload:
                    AssetSystemHost.Store.Unload(
                        command.Guid,
                        Environment.TickCount64,
                        defer: false,
                        Application.AssetSetting.DeferredReleaseWindow
                    );
                    break;
            }
        }
    }

    private void DrainCommands()
    {
        // Requests that found no decode slot are retried before new commands; a cache hit or another in-flight
        // decode for the same path still completes them without touching the pool.
        while (_waiting.Count > 0 && _decodeSlots.CurrentCount > 0)
        {
            TryDispatch(_waiting.Dequeue());
        }

        int processed = 0;
        while (
            processed < MaxCommandsPerPump
            && AssetSystemHost.Dispatcher.TryDequeueCommand(out AssetCommand command)
        )
        {
            processed++;

            switch (command.Kind)
            {
                case AssetCommandKind.Unload:
                    AssetSystemHost.Store.Unload(
                        command.Guid,
                        Environment.TickCount64,
                        defer: true,
                        Application.AssetSetting.DeferredReleaseWindow
                    );
                    break;

                case AssetCommandKind.Load when command.Request is { } request:
                    TryDispatch(request);
                    break;
            }
        }
    }

    private bool TryDispatch(AssetLoadRequest request)
    {
        if (request.Abandoned || request.CancellationToken.IsCancellationRequested)
        {
            AssetSystemHost.Dispatcher.CompleteCanceled(request);
            return false;
        }

        AssetGuid guid = request.Guid;

        if (_inFlight.TryGetValue(guid, out List<AssetLoadRequest>? waiters))
        {
            waiters.Add(request);
            _inFlightRequests.Add(request);
            return false;
        }

        if (AssetSystemHost.Store.TryReuse(guid, out IAsset? cached))
        {
            AssetSystemHost.Dispatcher.CompleteLoaded(request, cached!);
            return false;
        }

        if (_decodeSlots.CurrentCount <= 0)
        {
            _waiting.Enqueue(request);
            return false;
        }

        StartDecode(request, guid);
        return true;
    }

    private void StartDecode(AssetLoadRequest request, AssetGuid guid)
    {
        _decodeSlots.Wait();
        Interlocked.Increment(ref _inFlightCount);
        _inFlight[guid] = new List<AssetLoadRequest> { request };
        _inFlightRequests.Add(request);

        IAssetSerializer serializer = request.Serializer;
        AssetLoadSource source = request.Source;
        CancellationToken engineCancellation = _decodeCancellation.Token;

        _ = Task.Run(() =>
        {
            AssetDraft? draft = null;
            Exception? error = null;
            var canceled = false;

            try
            {
                engineCancellation.ThrowIfCancellationRequested();

                draft = serializer.Deserialize(source);

                // A caller's cancellation token is applied when the group completes: the shared decode may
                // have other waiters that did not cancel, so it must not be aborted on behalf of one caller.
                engineCancellation.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (engineCancellation.IsCancellationRequested)
            {
                canceled = true;
            }
            catch (Exception caught)
            {
                error = caught;
            }
            finally
            {
                _decodeSlots.Release();

                bool abandoned;
                lock (_decodeGate)
                {
                    abandoned = request.Abandoned;
                    if (abandoned)
                    {
                        draft?.Dispose();
                        draft = null;
                    }
                    else
                    {
                        _decoded.Enqueue(new DecodeResult(request, draft, error, canceled));
                    }
                }

                if (abandoned)
                {
                    Interlocked.Decrement(ref _inFlightCount);
                }
            }
        });
    }

    private void DrainDecoded()
    {
        int processed = 0;
        var completed = new List<(AssetGuid Guid, IAsset Asset, AssetLoadRequest Request)>();

        while (processed < MaxDecodedPerPump && _decoded.TryDequeue(out DecodeResult result))
        {
            processed++;
            Interlocked.Decrement(ref _inFlightCount);
            _inFlightRequests.Remove(result.Request);

            AssetGuid guid = result.Request.Guid;

            if (result.Request.Abandoned)
            {
                result.Draft?.Dispose();
                CompleteGroupCanceled(guid, result.Request);
                continue;
            }

            if (result.Canceled)
            {
                result.Draft?.Dispose();
                CompleteGroupCanceled(guid, result.Request);
                continue;
            }

            if (result.Error is not null)
            {
                result.Draft?.Dispose();
                CompleteGroupFailed(guid, result.Request, result.Error);
                continue;
            }

            AssetDraft draft =
                result.Draft
                ?? throw new InvalidOperationException(
                    "The decode result carried neither a draft nor an error."
                );
            try
            {
                IAsset asset = AssetSystemHost.Store.Register(guid, draft, out _);
                completed.Add((guid, asset, result.Request));
            }
            catch (Exception error)
            {
                draft.Dispose();
                CompleteGroupFailed(guid, result.Request, error);
            }
        }

        // One snapshot per pump: ready ids are flushed after every registration in this batch.
        if (completed.Count > 0)
        {
            AssetSystemHost.Store.Commit();
        }

        foreach ((AssetGuid guid, IAsset asset, AssetLoadRequest request) in completed)
        {
            CompleteGroupLoaded(guid, request, asset);
        }
    }

    private void CompleteGroupLoaded(AssetGuid guid, AssetLoadRequest origin, IAsset asset)
    {
        foreach (AssetLoadRequest request in TakeGroup(guid, origin))
        {
            if (request.Abandoned || request.CancellationToken.IsCancellationRequested)
            {
                AssetSystemHost.Dispatcher.CompleteCanceled(request);
            }
            else
            {
                AssetSystemHost.Dispatcher.CompleteLoaded(request, asset);
            }
        }
    }

    private void CompleteGroupFailed(AssetGuid guid, AssetLoadRequest origin, Exception error)
    {
        foreach (AssetLoadRequest request in TakeGroup(guid, origin))
        {
            if (request.Abandoned || request.CancellationToken.IsCancellationRequested)
            {
                AssetSystemHost.Dispatcher.CompleteCanceled(request);
            }
            else
            {
                AssetSystemHost.Dispatcher.CompleteFailed(request, error);
            }
        }
    }

    private void CompleteGroupCanceled(AssetGuid guid, AssetLoadRequest origin)
    {
        foreach (AssetLoadRequest request in TakeGroup(guid, origin))
        {
            AssetSystemHost.Dispatcher.CompleteCanceled(request);
        }
    }

    private List<AssetLoadRequest> TakeGroup(AssetGuid guid, AssetLoadRequest origin)
    {
        if (!_inFlight.Remove(guid, out List<AssetLoadRequest>? waiters))
            return new List<AssetLoadRequest> { origin };

        foreach (AssetLoadRequest waiter in waiters)
        {
            _inFlightRequests.Remove(waiter);
        }

        return waiters;
    }
}
