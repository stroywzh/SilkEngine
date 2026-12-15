using System;
using System.Threading;

namespace SilkEngine.Runtime;

/// <summary>Lifecycle state of an <see cref="EngineThread"/>; states only move forward.</summary>
public enum EngineThreadState : byte
{
    /// <summary>Constructed, not started yet.</summary>
    Created = 0,

    /// <summary>Start requested; the OS thread may not have entered the loop yet.</summary>
    Starting = 1,

    /// <summary>Loop body is running.</summary>
    Running = 2,

    /// <summary>Stop requested; the loop is winding down.</summary>
    Stopping = 3,

    /// <summary>Disposed; the loop has finished and resources are released.</summary>
    Disposed = 4,
}

/// <summary>
/// Base class for every engine-owned thread (main loop and render thread).
/// </summary>
/// <remarks>
/// State transitions are monotonic and thread-safe; starting twice will throws.
/// </remarks>
public abstract class EngineThread : IDisposable
{
    private Thread? _thread;
    // 全引擎长期Thread 公用的 一个生命周期cts。
    // 不允许重启，崩溃后直接处理错误结束，退出程序。
    // 全生命周期只包含启动->结束（发生无法继续的错误）->退出，不允许重启环。
    // 该 CTS 与进程同寿，任何单个线程的 Dispose 都不得释放它，否则其他线程的 StopToken 与重启检测都会受影响。
    private static readonly CancellationTokenSource _cts = new();
    private int _state = (int)EngineThreadState.Created;

    /// <summary>Whether the owned OS thread is still alive.</summary>
    public bool IsAlive => _thread?.IsAlive ?? false;

    /// <summary>Managed id of the started thread; 0 before start.</summary>
    internal int ManagedThreadId => _thread?.ManagedThreadId ?? 0;

    /// <summary>Current lifecycle state.</summary>
    public EngineThreadState State => (EngineThreadState)Volatile.Read(ref _state);

    /// <summary>Token cancelled when the thread is asked to stop.</summary>
    public CancellationToken StopToken => _cts.Token;

    /// <summary>
    /// Override this to change Thread's name.
    /// </summary>
    public virtual string ThreadName => GetType().Name;

    /// <summary>
    /// Override this to change Thread's background prop.
    /// </summary>
    public virtual bool IsBackground => true;

    /// <summary>
    /// IsThisMainThread
    /// </summary>
    internal virtual bool IsMainThread => false;

    /// <summary>
    /// Start the host thread
    /// </summary>
    /// <exception cref="EngineThreadStateException">
    /// The host has already been started, or the engine lifetime has already stopped; restarting is not supported.
    /// </exception>
    public void Start()
    {
        if (_cts.IsCancellationRequested)
            throw new EngineThreadStateException(
                $"{ThreadName} cannot start: the engine lifetime has already stopped and restarting is not supported."
            );

        if (!TryEnter(EngineThreadState.Starting))
            throw new EngineThreadStateException($"{ThreadName} has already been started.");

        Log.Info("Entering EngineThreadState Starting...");
        var token = StopToken;
        _thread = ThreadFactory.CreateThread(() => RunInternal(token), ThreadName, IsBackground);
        _thread.Start();
        Log.Info($"-Thread:{ThreadName},MID:{_thread.ManagedThreadId} -- Invoke Start()");
    }

    private void RunInternal(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!TryEnter(EngineThreadState.Running))
            {
                token.ThrowIfCancellationRequested();
                throw new EngineThreadStateException(
                    $"{ThreadName} cannot enter EngineThreadState.Running."
                );
            }
            token.ThrowIfCancellationRequested();

            if (IsMainThread)
            {
                Application.IsRunning = true;
            }

            Initialize();

            while (ShouldUpdate(token))
            {
                Run();
            }
        }
        catch (OperationCanceledException error)
            when (token.IsCancellationRequested && error.CancellationToken == token)
        {
            Log.Info($"{ThreadName} normal exit");
        }
        catch (Exception ex)
        {
            Log.Exception(ex);
        }
        finally
        {
            try
            {
                Shutdown();
            }
            catch (Exception ex)
            {
                Log.Exception(ex);
            }
        }
    }

    /// <summary>
    /// Initialization logic, executed once before <see cref="Run"/>.
    /// </summary>
    protected virtual void Initialize() { }

    /// <summary>
    /// Thread workload-loop.
    /// </summary>
    protected abstract void Run();

    /// <summary>
    /// Called on thread shutdown, executed once after <see cref="Run"/>, whether the loop exited normally or
    /// with an exception.
    /// </summary>
    protected virtual void Shutdown() { }

    /// <summary>Whether the loop should keep running.</summary>
    protected virtual bool ShouldUpdate(CancellationToken token)
    {
        return !token.IsCancellationRequested;
    }

    /// <summary>
    /// Requests the thread loop to stop.
    /// </summary>
    public virtual void RequestStop()
    {
        if (!TryEnter(EngineThreadState.Stopping))
            return;
        try
        {
            _cts.Cancel();
            Log.Flush();
        }
        finally
        {
            Log.Info($"{ThreadName} Request stop.");
        }
    }

    /// <summary>Stops the loop, waits for the thread to exit and releases the thread resources.</summary>
    public void Dispose()
    {
        RequestStop();

        if (!TryEnter(EngineThreadState.Disposed))
            return;

        // a render/worker thread being disposed must not report the engine as stopped.
        if (IsMainThread)
        {
            Application.IsRunning = false;
        }

        try
        {
            DisposeCore();
        }
        finally
        {
            // The stop token source is shared by every engine thread and lives for the process lifetime.
            WaitForExit();
        }
        Log.Info($"{ThreadName} Disposed.");
    }

    /// <summary>
    /// Called after RequestStop during Dispose; release owned resources here.
    /// </summary>
    protected virtual void DisposeCore() { }

    private void WaitForExit()
    {
        var thread = _thread;
        if (thread is null || !thread.IsAlive || thread == Thread.CurrentThread)
            return;

        thread.Join();
    }

    /// <summary>
    /// Tries to enter <paramref name="target"/> if available.
    /// <br/>Returns false when the target state is unavailable or already entered.
    /// </summary>
    /// <param name="target">Target state.</param>
    protected bool TryEnter(EngineThreadState target) => TryEnter((int)target);

    /// <summary>
    /// Tries to enter any state if available.
    /// <br/>Returns false when the target state is unavailable or already entered.
    /// </summary>
    /// <param name="target">Target state.</param>
    /// <returns>True when the transition succeeded.</returns>
    protected bool TryEnter(int target)
    {
        if (target <= (int)EngineThreadState.Created || target > (int)EngineThreadState.Disposed)
            return false;

        while (true)
        {
            int current = Volatile.Read(ref _state);
            if (current >= target)
                return false;
            if (Interlocked.CompareExchange(ref _state, target, current) == current)
                return true;
        }
    }
}