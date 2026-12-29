using System.Runtime.ExceptionServices;
using SilkEngine.Rendering;

namespace SilkEngine.Runtime.Host;

/// <summary>Render thread: owns the pipeline and backend after start and consumes published frames.</summary>
internal sealed class RenderThread : EngineThread
{
    /// <summary>Number of consecutive failed frames after which the render thread stops itself.</summary>
    internal const int MaxConsecutiveFailedFrames = 120;

    private readonly IRenderPipeline _pipeline;
    private readonly IRenderBackend _backend;
    private IRenderSurface? _surface;
    private ulong _publishedFrameId;
    private ulong _completedFrameId;
    private ulong _failedFrameId;
    private FrameInputs? _publishedInputs;
    private int _ready;
    private int _stopping;
    private ExceptionDispatchInfo? _fault;
    private int _consecutiveFailures;
    private int _framebufferWidth = -1;
    private int _framebufferHeight = -1;
    private SpinWait _idleWait;

    internal RenderThread()
        : this(Application.RenderPipeline, Application.RenderBackend)
    { }

    internal RenderThread(IRenderPipeline pipeline, IRenderBackend backend)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public override string ThreadName => "RenderThread";

    protected override void Initialize()
    {
        try
        {
            StopToken.ThrowIfCancellationRequested();

            _backend.Initialize();

            _surface = _backend.Surface;

            _pipeline.Initialize(_backend);

            if (Volatile.Read(ref _stopping) == 0)
                Volatile.Write(ref _ready, 1);
        }
        catch (OperationCanceledException) when (StopToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LatchFault(error);
            throw;
        }

        if (Application.LogSetting.EnableRenderLog)
        {
            Log.Debug("Render Loop initialized.");
        }
    }

    internal void WaitUntilReady(CancellationToken token)
    {
        var wait = new SpinWait();
        while (true)
        {
            CheckAvailable(token);
            if (Volatile.Read(ref _ready) != 0)
                return;
            wait.SpinOnce();
        }
    }

    /// <summary>Publishes the frame announced by <see cref="Time"/> and its scene snapshot into the single slot.</summary>
    /// <remarks>Main thread only; it is the sole writer of <c>_publishedFrameId</c> and <c>_publishedScene</c>. The
    /// snapshot is written before the frame id, so the render thread observes the matching snapshot for the frame.</remarks>
    internal void PublishFrame(FrameInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        CheckAvailable(CancellationToken.None);

        if (Volatile.Read(ref _ready) == 0)
            throw new InvalidOperationException("Render loop is not ready.");

        var published = Volatile.Read(ref _publishedFrameId);
        if (published != Volatile.Read(ref _completedFrameId))
            throw new InvalidOperationException("A frame is still in flight.");

        var frameId = Time.FrameIndex;
        if (frameId != checked(published + 1))
            throw new ArgumentOutOfRangeException(
                nameof(frameId),
                "Frame ids must be consecutive from one."
            );

        _publishedInputs = inputs;
        Volatile.Write(ref _publishedFrameId, frameId);
    }

    /// <summary>Waits for the frame currently published in the single slot to finish.</summary>
    /// <remarks>Only the publishing thread calls this, so the slot holds exactly the frame to wait for.
    /// A stop published after this frame was consumed still counts as completion.</remarks>
    internal void WaitForFrameFinished(CancellationToken token)
    {
        var targetFrameId = Volatile.Read(ref _publishedFrameId);

        var wait = new SpinWait();
        while (Volatile.Read(ref _completedFrameId) < targetFrameId)
        {
            try
            {
                CheckAvailable(token);
            }
            catch (RenderThreadStoppedException)
            {
                // The loop can stop right after consuming the frame we wait for; that is still success.
                if (Volatile.Read(ref _completedFrameId) >= targetFrameId)
                    return;

                throw;
            }

            wait.SpinOnce();
        }
    }

    /// <summary>Gets whether the last completed frame finished without a failure.</summary>
    internal bool LastFrameSucceeded =>
        Volatile.Read(ref _failedFrameId) != Volatile.Read(ref _completedFrameId);

    private void CheckAvailable(CancellationToken token)
    {
        Volatile.Read(ref _fault)?.Throw();

        token.ThrowIfCancellationRequested();

        if (Volatile.Read(ref _stopping) != 0)
        {
            // A fault may have been published between the first fault read and the stop read.
            Volatile.Read(ref _fault)?.Throw();
            throw new RenderThreadStoppedException();
        }
    }

    public override void RequestStop()
    {
        Volatile.Write(ref _stopping, 1);
        base.RequestStop();
    }

    protected override void Run()
    {
        try
        {
            _surface?.PumpEvents();
            if (_surface?.IsClosing == true)
            {
                RequestStop();
                return;
            }

            if (Volatile.Read(ref _stopping) != 0)
                return;

            // Window events are already pumped, so a pending resize is visible here.
            SyncFramebufferSize();

            var frameId = Volatile.Read(ref _publishedFrameId);
            if (frameId == Volatile.Read(ref _completedFrameId))
            {
                _idleWait.SpinOnce();
                return;
            }

            // one read-only snapshot per frame; Time.FrameIndex stays the only writer.
            var inputs = _publishedInputs
                ?? throw new ArgumentNullException("Published frame has no inputs.");
            var frameContext = new FrameContext(_pipeline, frameId, inputs);

            _backend.PrepareAssets();
            _pipeline.RecordFrame(in frameContext);
            _backend.ExecuteFrame(in frameContext);
            _idleWait.Reset();

            // Render thread is the sole writer of _completedFrameId.
            if (Volatile.Read(ref _stopping) == 0 && Volatile.Read(ref _fault) is null)
                Volatile.Write(ref _completedFrameId, frameId);
            Volatile.Write(ref _consecutiveFailures, 0);
        }
        catch (OperationCanceledException) when (StopToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is not ObjectDisposedException and not OperationCanceledException)
        {
            HandleFrameFailure(error);
        }
    }

    /// <summary>Propagates a changed drawable size to the pipeline before the next frame records.</summary>
    /// <remarks>Runs on the render thread, which also owns the pipeline. A zero size is ignored so the
    /// first unknown frame does not resize to nothing; a resize-hook failure is a single-frame failure.</remarks>
    private void SyncFramebufferSize()
    {
        if (_surface is null)
            return;

        var size = _surface.FramebufferSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;
        if (size.Width == _framebufferWidth && size.Height == _framebufferHeight)
            return;

        _framebufferWidth = size.Width;
        _framebufferHeight = size.Height;
        _pipeline.Resize(size.Width, size.Height);
    }

    /// <summary>Records a failed frame as consumed, so the publisher can advance, then keeps running.</summary>
    private void HandleFrameFailure(Exception error)
    {
        Log.Exception(error);

        var frameId = Volatile.Read(ref _publishedFrameId);
        if (Volatile.Read(ref _stopping) != 0)
            return;

        Volatile.Write(ref _failedFrameId, frameId);
        Volatile.Write(ref _completedFrameId, frameId);

        var failures = Interlocked.Increment(ref _consecutiveFailures);
        if (failures < MaxConsecutiveFailedFrames)
            return;

        Log.Error($"Render loop stopped after {failures} consecutive failed frames.");
        RequestStop();
    }

    private void LatchFault(Exception error)
    {
        var existing = Volatile.Read(ref _fault);
        var failure = existing is null
            ? error
            : new AggregateException(
                "Rendering and cleanup failed.",
                existing.SourceException,
                error
            );

        Volatile.Write(ref _fault, ExceptionDispatchInfo.Capture(failure));
        Volatile.Write(ref _stopping, 1);
        base.RequestStop();
    }

    protected override void Shutdown()
    {
        Volatile.Write(ref _stopping, 1);

        var errors = new List<Exception>();
        void Cleanup(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        Cleanup(_pipeline.Dispose);
        Cleanup(_backend.Dispose);

        if (errors.Count > 0)
        {
            var error = new AggregateException("Render shutdown failed.", errors);
            LatchFault(error);
            throw error;
        }
    }
}
