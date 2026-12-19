using System.Diagnostics;
using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Importing;
using SilkEngine.Editor.Asset.Table;

namespace SilkEngine.Editor.Asset;

/// <summary>Editor-side asset pipeline: scans <c>Assets/</c>, imports sources and writes the runtime asset table.</summary>
/// <remarks>The runtime only reads the table; importing and decoding belong to the editor, so game builds carry
/// neither importers nor decoders.</remarks>
public static class AssetEditor
{
    /// <summary>Imports the project found from the build output or working directory, best-effort.</summary>
    public static AssetImportReport Import() => Import(ProjectLayout.ResolveProjectRoot());

    /// <summary>Imports the project best-effort with the default settings.</summary>
    public static AssetImportReport Import(string projectRoot) =>
        Import(new AssetImportRequest { ProjectRoot = projectRoot });

    /// <summary>Imports the project and writes the asset table.</summary>
    /// <remarks>A missing <c>Assets/</c> folder is a failure: the existing table is never replaced with an empty one.</remarks>
    /// <exception cref="AggregateException">Strict mode and at least one source failed; the table is not written.</exception>
    public static AssetImportReport Import(AssetImportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stopwatch = Stopwatch.StartNew();
        AssetImporterRegistry.RegisterDefaults();

        ProjectLayout layout = ProjectLayout.Create(request.ProjectRoot, request.LibraryRoot);
        var failures = new List<AssetImportFailure>();

        if (!Directory.Exists(layout.AssetsRoot))
        {
            var error = new DirectoryNotFoundException(
                $"Assets folder '{layout.AssetsRoot}' does not exist; the existing asset table is left untouched."
            );
            Log.Exception(error);
            failures.Add(new AssetImportFailure(layout.AssetsRoot, error));
            stopwatch.Stop();

            if (request.Mode == AssetImportMode.Strict)
            {
                throw new AggregateException(
                    $"Asset import failed for {failures.Count} source(s) under '{layout.ProjectRoot}'.",
                    failures.Select(static failure => failure.Error)
                );
            }

            return CreateReport(
                0,
                0,
                0,
                layout,
                tableWritten: false,
                stopwatch.Elapsed,
                failures
            );
        }

        IReadOnlyList<DiscoveredAsset> discovered;
        try
        {
            discovered = AssetScanner.Scan(layout);
        }
        catch (Exception error) when (request.Mode != AssetImportMode.Strict)
        {
            Log.Exception(error);
            failures.Add(new AssetImportFailure(layout.AssetsRoot, error));
            stopwatch.Stop();
            return CreateReport(
                0,
                0,
                0,
                layout,
                tableWritten: false,
                stopwatch.Elapsed,
                failures
            );
        }

        var entries = new List<AssetTableEntryData>();
        var entryGuids = new HashSet<string>(StringComparer.Ordinal);
        var entryPaths = new HashSet<string>(PathUtil.Comparer);
        var imported = 0;
        var upToDate = 0;

        // Dependency order: each importer declares its priority (materials after their shader/texture sources,
        // prefabs after meshes/materials, scenes after meshes/materials/prefabs). Sorting by source path keeps
        // the order deterministic and independent of filesystem enumeration, so a clean first import resolves
        // every reference.
        IReadOnlyList<DiscoveredAsset> ordered = discovered
            .OrderBy(static asset => asset.Importer.ImportPriority)
            .ThenBy(static asset => asset.SourcePath, StringComparer.Ordinal)
            .ToList();

        var passWatch = Stopwatch.StartNew();
        foreach (DiscoveredAsset asset in ordered)
        {
            var importWatch = Stopwatch.StartNew();
            try
            {
                AssetImportResult result = asset.Importer.Import(
                    asset.SourcePath,
                    layout,
                    request.Force
                );
                importWatch.Stop();
                if (result.Changed)
                    imported++;
                else
                    upToDate++;

                ReportImport(asset, result, importWatch.Elapsed, error: null);
            }
            catch (Exception error)
            {
                importWatch.Stop();
                // One bad source must not stop the rest; the render side falls back for that asset.
                ReportImport(asset, result: null, importWatch.Elapsed, error);
                failures.Add(new AssetImportFailure(asset.SourcePath, error));
            }

            // A sidecar from an earlier import stays usable even when this pass failed: catalog what is readable.
            if (
                asset.Importer.TryCreateEntry(
                    layout,
                    asset.SourcePath,
                    out AssetTableEntryData entry
                )
            )
                AddEntry(entry, entries, entryGuids, entryPaths, request.Mode);
        }
        passWatch.Stop();

        string summary =
            $"Import pass finished in {passWatch.Elapsed.TotalMilliseconds:0.0} ms: "
            + $"{imported} imported, {upToDate} up to date, {failures.Count} failed.";
        if (failures.Count > 0)
        {
            Log.Warning(summary);
        }
        else
        {
            Log.Info(summary);
        }

        if (request.Mode == AssetImportMode.Strict && failures.Count > 0)
        {
            stopwatch.Stop();
            throw new AggregateException(
                $"Asset import failed for {failures.Count} source(s) under '{layout.ProjectRoot}'.",
                failures.Select(static failure => failure.Error)
            );
        }

        bool tableWritten = WriteTable(layout, entries, request.Mode);
        stopwatch.Stop();
        return CreateReport(
            discovered.Count,
            imported,
            upToDate,
            layout,
            tableWritten,
            stopwatch.Elapsed,
            failures
        );
    }

    private static bool WriteTable(
        ProjectLayout layout,
        List<AssetTableEntryData> entries,
        AssetImportMode mode
    )
    {
        try
        {
            AssetTableWriter.Write(layout.Library, entries);
            Log.Info(
                $"Asset table: {entries.Count} asset(s) written to '{layout.Library.TablePath}'."
            );
            return true;
        }
        catch (Exception error) when (mode != AssetImportMode.Strict)
        {
            Log.Exception(error);
            Log.Warning(
                $"Asset table write failed for '{layout.Library.TablePath}'; the previous table is kept."
            );
            return false;
        }
    }

    private static AssetImportReport CreateReport(
        int scanned,
        int imported,
        int upToDate,
        ProjectLayout layout,
        bool tableWritten,
        TimeSpan elapsed,
        IReadOnlyList<AssetImportFailure> failures
    ) =>
        new()
        {
            Scanned = scanned,
            Imported = imported,
            UpToDate = upToDate,
            ProjectRoot = layout.ProjectRoot,
            LibraryPath = layout.Library.LibraryRoot,
            TablePath = layout.Library.TablePath,
            TableWritten = tableWritten,
            Elapsed = elapsed,
            Failures = failures,
        };

    private static void AddEntry(
        AssetTableEntryData entry,
        List<AssetTableEntryData> entries,
        HashSet<string> guids,
        HashSet<string> paths,
        AssetImportMode mode
    )
    {
        string guidKey =
            AssetGuid.TryParse(entry.Guid, out AssetGuid guid) ? guid.ToString() : entry.Guid;

        if (guids.Contains(guidKey))
        {
            ReportDuplicate(
                $"Asset table entry for '{entry.Path}' reuses guid '{entry.Guid}'.",
                mode
            );
            return;
        }

        if (paths.Contains(entry.Path))
        {
            ReportDuplicate(
                $"Asset table path '{entry.Path}' is registered more than once.",
                mode
            );
            return;
        }

        guids.Add(guidKey);
        paths.Add(entry.Path);
        entries.Add(entry);
    }

    private static void ReportDuplicate(string message, AssetImportMode mode)
    {
        if (mode == AssetImportMode.Strict)
            throw new InvalidDataException(message);

        Log.Warning($"{message} Keeping the first entry.");
    }

    private static void ReportImport(
        DiscoveredAsset asset,
        AssetImportResult? result,
        TimeSpan elapsed,
        Exception? error
    )
    {
        string extension = asset.Importer.Extension.TrimStart('.');
        string type = result is null ? extension : $"{result.AssetType}/{extension}";
        string duration = $"{elapsed.TotalMilliseconds:0.0} ms";

        if (error is not null)
        {
            Log.Error($"Import failed [{type}] '{asset.SourcePath}' in {duration}:\n    - Error: {error}");
            return;
        }

        string state = result!.Changed ? "succeeded" : "up to date";
        string details = result.Summary;

        if (result.Warnings is { Count: > 0 } warnings)
        {
            Log.Warning(
                $"Import {state} with warnings [{type}] '{asset.SourcePath}' in {duration}: "
                    + $"{details}; {string.Join("; ", warnings)}"
            );
            return;
        }

        Log.Info($"Import {state} [{type}] '{asset.SourcePath}' in {duration}: \n{details}");
    }
}
