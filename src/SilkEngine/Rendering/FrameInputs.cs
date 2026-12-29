namespace SilkEngine.Rendering;

/// <summary>Registration scope for typed per-frame inputs; frozen once capture starts.</summary>
public sealed class FrameInputRegistration
{
    private readonly FrameInputLayout _layout;

    internal FrameInputRegistration(FrameInputLayout layout) => _layout = layout;

    /// <summary>Registers the producer for an input type; a second producer for the same type is rejected.</summary>
    public void Register<T>(Action<List<T>> capture) where T : struct => _layout.Register(capture);

    /// <summary>Declares that a consumer needs an input type; missing producers fail at startup.</summary>
    public void Require<T>(string consumer) where T : struct => _layout.Require<T>(consumer);
}

internal sealed class FrameInputLayout
{
    private readonly Dictionary<Type, Func<Array>> _sources = new();
    private readonly HashSet<Type> _required = new();
    private bool _capturing;

    internal void Register<T>(Action<List<T>> capture) where T : struct
    {
        if (_capturing)
            throw new InvalidOperationException("Frame input sources cannot be registered after capture starts.");
        ArgumentNullException.ThrowIfNull(capture);
        if (!_sources.TryAdd(typeof(T), () =>
        {
            var output = new List<T>();
            capture(output);
            return output.ToArray();
        }))
            throw new InvalidOperationException($"An input source for {typeof(T)} is already registered.");
    }

    internal void Require<T>(string consumer) where T : struct
    {
        if (_capturing)
            throw new InvalidOperationException("Frame input requirements must be declared before capture starts.");
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        if (_sources.ContainsKey(typeof(T)))
        {
            _required.Add(typeof(T));
            return;
        }

        throw new InvalidOperationException($"{consumer} requires an input source for {typeof(T)}.");
    }

    internal FrameInputs Capture()
    {
        _capturing = true;
        var channels = new Dictionary<Type, Array>(_sources.Count);
        foreach (var source in _sources)
            channels.Add(source.Key, source.Value());
        return new FrameInputs(channels);
    }
}

/// <summary>Read-only typed records captured for one frame; valid only while that frame is consumed.</summary>
public sealed class FrameInputs
{
    internal static FrameInputs Empty { get; } = new(new Dictionary<Type, Array>());

    private readonly Dictionary<Type, Array> _channels;

    internal FrameInputs(Dictionary<Type, Array> channels) => _channels = channels;

    /// <summary>Reads the records of a registered input for this frame only.</summary>
    public ReadOnlySpan<T> Read<T>() where T : struct =>
        _channels.TryGetValue(typeof(T), out Array? channel)
            ? (T[])channel
            : ReadOnlySpan<T>.Empty;
}
