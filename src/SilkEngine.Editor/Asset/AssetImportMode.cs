namespace SilkEngine.Editor.Asset;

/// <summary>How an import run treats sources that fail.</summary>
public enum AssetImportMode
{
    /// <summary>Log failures, keep the successful entries and write the table.</summary>
    BestEffort = 0,

    /// <summary>Abort without writing the table when any source fails.</summary>
    Strict = 1,
}
