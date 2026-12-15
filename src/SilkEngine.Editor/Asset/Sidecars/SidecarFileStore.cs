using System.Diagnostics.CodeAnalysis;
using System.IO;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Sidecars;

/// <summary>Reads and writes sidecar documents; the optional validator rejects structurally invalid records.</summary>
internal sealed class SidecarFileStore<T>
    where T : class
{
    private readonly Action<T, string> _validate;

    /// <summary>Creates the store; <paramref name="validate"/> runs after every decode.</summary>
    public SidecarFileStore(Action<T, string>? validate = null) =>
        _validate = validate ?? (static (_, _) => { });

    /// <summary>Reads the sidecar at <paramref name="sidecarPath"/>.</summary>
    /// <exception cref="InvalidDataException">The document is malformed or rejected by the validator.</exception>
    public T Read(string sidecarPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarPath);

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(sidecarPath);
        }
        catch (FileNotFoundException)
        {
            throw;
        }
        catch (DirectoryNotFoundException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Cannot read sidecar '{sidecarPath}': {ex.Message}", ex);
        }

        T sidecar = JsonCodec.Decode<T>(bytes, sidecarPath);
        _validate(sidecar, sidecarPath);
        return sidecar;
    }

    /// <summary>Reads the sidecar; false when it is missing or unreadable.</summary>
    public bool TryRead(string sidecarPath, [MaybeNullWhen(false)] out T sidecar)
    {
        try
        {
            if (!File.Exists(sidecarPath))
            {
                sidecar = null;
                return false;
            }

            sidecar = Read(sidecarPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            sidecar = null;
            return false;
        }
    }

    /// <summary>Writes the sidecar atomically.</summary>
    public void Write(string sidecarPath, T sidecar)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarPath);
        ArgumentNullException.ThrowIfNull(sidecar);

        string target = Path.GetFullPath(sidecarPath);
        try
        {
            AtomicFile.WriteAllBytes(
                target,
                JsonCodec.Encode(sidecar, humanReadable: true),
                overwrite: true
            );
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Cannot write sidecar '{sidecarPath}': {ex.Message}", ex);
        }
    }
}
