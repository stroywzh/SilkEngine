using System.IO;
using SilkEngine.Asset;
using SilkEngine.Infrastructure.IO;

namespace SilkEngine.Editor.Asset;

/// <summary>Project folders for the asset editor: the project root, its assets folder and the asset library.</summary>
internal sealed class ProjectLayout
{
    private ProjectLayout(string projectRoot, string libraryRoot)
    {
        ProjectRoot = projectRoot;
        AssetsRoot = Path.Combine(projectRoot, AssetConstants.AssetsFolderName);
        Library = AssetLibraryLayout.Create(libraryRoot);
    }

    /// <summary>Absolute project root.</summary>
    public string ProjectRoot { get; }

    /// <summary>Absolute folder that holds the content sources and their sidecars.</summary>
    public string AssetsRoot { get; }

    /// <summary>Asset library the runtime loads from.</summary>
    public AssetLibraryLayout Library { get; }

    /// <summary>Creates the layout; both roots are made absolute.</summary>
    public static ProjectLayout Create(string projectRoot, string? libraryRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        string fullProjectRoot = Path.GetFullPath(projectRoot);
        return new ProjectLayout(
            fullProjectRoot,
            Path.GetFullPath(
                libraryRoot
                    ?? Path.Combine(fullProjectRoot, AssetConstants.LibraryFolderName)
            )
        );
    }

    /// <summary>Tool convenience: derives the layout from a source below its <c>Assets/</c> folder.</summary>
    /// <remarks>Importers invoked directly with a source path (tests, development tools) use this; the import
    /// pass passes an explicit layout instead.</remarks>
    public static ProjectLayout FromSourcePath(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        string directory =
            Path.GetDirectoryName(Path.GetFullPath(sourcePath))
            ?? throw new InvalidDataException($"Source path '{sourcePath}' has no directory.");

        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
        {
            if (!string.Equals(current.Name, AssetConstants.AssetsFolderName, PathUtil.Comparison))
                continue;

            return Create(
                current.Parent?.FullName
                    ?? throw new InvalidDataException(
                        $"Source path '{sourcePath}' has no project root above its '{AssetConstants.AssetsFolderName}' folder."
                    )
            );
        }

        return Create(Path.GetFullPath(Path.Combine(directory, "..")));
    }

    /// <summary>Project root the editor imports: the folder that holds the <c>Assets/</c> folder.</summary>
    /// <remarks>Prefers the build output, then the working directory, and falls back to the build output when
    /// neither has an <c>Assets/</c> folder.</remarks>
    public static string ResolveProjectRoot()
    {
        string assetsFolder = AssetConstants.AssetsFolderName;
        string baseDirectory = AppContext.BaseDirectory;
        if (Directory.Exists(Path.Combine(baseDirectory, assetsFolder)))
            return baseDirectory;

        string workingDirectory = Directory.GetCurrentDirectory();
        if (Directory.Exists(Path.Combine(workingDirectory, assetsFolder)))
            return workingDirectory;

        return baseDirectory;
    }
}
