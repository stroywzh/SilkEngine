namespace SilkEngine.Asset;

/// <summary>Why an asset load failed.</summary>
public enum AssetLoadFailure : byte
{
    /// <summary>No asset table is loaded; the runtime cannot resolve assets.</summary>
    TableUnavailable = 0,

    /// <summary>The table has no entry for the requested path or identity.</summary>
    EntryMissing = 1,

    /// <summary>The table entry names an artifact file that is missing.</summary>
    ArtifactMissing = 2,

    /// <summary>The artifact or its header cannot be decoded.</summary>
    DeserializeFailed = 3,

    /// <summary>The asset exists but holds a different type than the caller requested.</summary>
    TypeMismatch = 4,
}

/// <summary>Asset load failed; <see cref="Reason"/> distinguishes a missing table from missing or invalid data.</summary>
public sealed class AssetLoadException : InvalidOperationException
{
    /// <summary>Creates the exception for <paramref name="reason"/>.</summary>
    public AssetLoadException(AssetLoadFailure reason, string message)
        : base(message) => Reason = reason;

    /// <summary>Creates the exception for <paramref name="reason"/> with the underlying failure.</summary>
    public AssetLoadException(AssetLoadFailure reason, string message, Exception innerException)
        : base(message, innerException) => Reason = reason;

    /// <summary>Failure category.</summary>
    public AssetLoadFailure Reason { get; }
}
