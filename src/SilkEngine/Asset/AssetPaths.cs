using System.IO;

namespace SilkEngine.Asset;

/// <summary>Project-relative logical path rules shared by the asset editor and the runtime table.</summary>
internal static class AssetPaths
{
    /// <summary>Normalizes <paramref name="input"/> to a <c>/</c>-separated project-relative path.</summary>
    /// <remarks><c>\</c> is accepted as a separator, <c>.</c> segments are dropped, rooted paths and <c>..</c>
    /// segments are rejected. Returns false for empty or invalid input.</remarks>
    public static bool TryNormalizeLogical(string? input, out string logical)
    {
        logical = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        string text = input.Replace('\\', '/');
        if (Path.IsPathRooted(text))
            return false;

        var segments = new List<string>();
        foreach (string segment in text.Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
                continue;

            if (segment == "..")
                return false;

            segments.Add(segment);
        }

        if (segments.Count == 0)
            return false;

        logical = string.Join('/', segments);
        return true;
    }

    /// <summary>Converts an absolute path under <paramref name="projectRoot"/> to a logical path.</summary>
    /// <exception cref="InvalidDataException">The path is outside the project root.</exception>
    public static string ToProjectRelative(string projectRoot, string fullPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);

        string relative = Path.GetRelativePath(projectRoot, fullPath).Replace('\\', '/');
        if (
            relative == ".."
            || relative.StartsWith("../", StringComparison.Ordinal)
            || Path.IsPathRooted(relative)
        )
            throw new InvalidDataException(
                $"Path '{fullPath}' is outside the project root '{projectRoot}'."
            );

        return TryNormalizeLogical(relative, out string logical)
            ? logical
            : throw new InvalidDataException(
                $"Path '{fullPath}' cannot be expressed as a project-relative path."
            );
    }
}
