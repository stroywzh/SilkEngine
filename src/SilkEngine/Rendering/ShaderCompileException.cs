namespace SilkEngine.Rendering;

/// <summary>Thrown when shader source fails to compile or link on the device.</summary>
/// <remarks>
/// A content failure of the shader source rather than a device contract violation, so callers may keep running
/// with another program; device contract failures stay <see cref="RenderDeviceException"/>.
/// </remarks>
public sealed class ShaderCompileException : EngineException
{
    /// <summary>Creates the exception with a message.</summary>
    public ShaderCompileException(string message)
        : base(message) { }

    /// <summary>Creates the exception with a message and the underlying failure.</summary>
    public ShaderCompileException(string message, Exception innerException)
        : base(message, innerException) { }
}
