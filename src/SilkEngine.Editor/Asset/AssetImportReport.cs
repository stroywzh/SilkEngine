namespace SilkEngine.Editor.Asset;

/// <summary>Result of one editor import run.</summary>
public sealed class AssetImportReport
{
    /// <summary>Sources found under <c>Assets/</c>.</summary>
    public int Scanned { get; init; }

    /// <summary>Sources imported or reimported by this run.</summary>
    public int Imported { get; init; }

    /// <summary>Sources whose sidecar and artifact were already current.</summary>
    public int UpToDate { get; init; }

    /// <summary>Sources that failed to import.</summary>
    public int Failed => Failures.Count;

    /// <summary>Absolute project root this run imported.</summary>
    public string ProjectRoot { get; init; } = string.Empty;

    /// <summary>Absolute asset library root the runtime loads from.</summary>
    public string LibraryPath { get; init; } = string.Empty;

    /// <summary>Absolute path of the asset table this run owns.</summary>
    public string TablePath { get; init; } = string.Empty;

    /// <summary>Whether the asset table was written; false in strict mode with failures, when <c>Assets/</c> is missing, or on a write error.</summary>
    public bool TableWritten { get; init; }

    /// <summary>Wall-clock duration of the run.</summary>
    public TimeSpan Elapsed { get; init; }

    /// <summary>Sources that failed to import, in scan order.</summary>
    public IReadOnlyList<AssetImportFailure> Failures { get; init; } = [];

    public override string ToString() =>
        $"{Scanned} scanned, {Imported} imported, {UpToDate} up to date, {Failed} failed; "
        + $"table {(TableWritten ? "written" : "not written")} at '{TablePath}' in {Elapsed.TotalMilliseconds:0.0} ms.";
}
