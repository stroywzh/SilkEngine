namespace SilkEngine.Editor.Asset;

/// <summary>Creates persistent asset identities for the editor side.</summary>
internal static class AssetGuidFactory
{
    /// <summary>New identity in the <c>N</c> format the sidecar and the table store.</summary>
    public static string NewText() => Guid.NewGuid().ToString("N");
}
