namespace SilkEngine.Asset;

/// <summary>Why an asset load failed.</summary>
public enum AssetLoadFailure : byte
{
    Unknown = 0,

    /// <summary>No asset table is loaded; the runtime cannot resolve assets.</summary>
    TableUnavailable = 1,

    /// <summary>The table has no entry for the requested path or identity.</summary>
    EntryMissing = 2,

    /// <summary>The table entry names an artifact file that is missing.</summary>
    ArtifactMissing = 3,

    /// <summary>The artifact or its header cannot be decoded.</summary>
    DeserializeFailed = 4,

    /// <summary>The asset exists but holds a different type than the caller requested.</summary>
    TypeMismatch = 5,
}

/// <summary>Asset load failed; <see cref="Reason"/> distinguishes a missing table from missing or invalid data.</summary>
public sealed class AssetLoadException : InvalidOperationException
{
    public AssetLoadException(string message)
        : base(message) => new AssetLoadException(AssetLoadFailure.Unknown, message);

    /// <summary>Creates the exception for <paramref name="reason"/>.</summary>
    public AssetLoadException(AssetLoadFailure reason, string message)
        : base(message) => Reason = reason;

    /// <summary>Creates the exception for <paramref name="reason"/> with the underlying failure.</summary>
    public AssetLoadException(AssetLoadFailure reason, string message, Exception innerException)
        : base(message, innerException) => Reason = reason;

    /// <summary>Failure category.</summary>
    public AssetLoadFailure Reason { get; }
}
