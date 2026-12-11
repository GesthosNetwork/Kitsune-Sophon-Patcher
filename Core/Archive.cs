using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace SophonPatcher.Core;

public sealed record ArchiveInput(string ManifestPath, string ChunkDirectory, string? ArchivePath);

public static class Archive
{
    private static readonly HashSet<string> SupportedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".zip", ".rar", ".7z", ".tgz" };

    public static string[] FindArchives(string applicationDirectory)
    {
        string root = Path.GetFullPath(applicationDirectory);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Application directory not found: {root}");

        return Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly)
            .Where(IsSupportedArchive)
            .OrderBy(GetArchivePriority)
            .ThenBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static bool HasExistingInput(string applicationDirectory)
    {
        string root = Path.GetFullPath(applicationDirectory);
        return Directory.Exists(Path.Combine(root, "ldiff")) || FindManifestFiles(root).Length > 0;
    }

    public static void EnsureNoPendingInput(string applicationDirectory)
    {
        string root = Path.GetFullPath(applicationDirectory);
        string chunkDirectory = Path.Combine(root, "ldiff");
        string? manifestPath = FindManifestOrNull(root);

        if (Directory.Exists(chunkDirectory) || manifestPath is not null)
        {
            throw new InvalidOperationException("Unprocessed LDiff input already exists. Complete or remove the existing manifest and ldiff directory before extracting another archive.");
        }
    }

    public static async Task ExtractArchiveAsync(
        string applicationDirectory,
        string sevenZipPath,
        string archivePath,
        CancellationToken cancellationToken = default)
    {
        string root = Path.GetFullPath(applicationDirectory);
        string fullArchivePath = Path.GetFullPath(archivePath);
        string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!fullArchivePath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The archive path is outside the application directory.");
        if (!File.Exists(fullArchivePath))
            throw new FileNotFoundException("Archive file was not found.", fullArchivePath);

        EnsureNoPendingInput(root);
        ProgressBar.WriteLine($"[INFO] Extracting archive: {Path.GetFileName(fullArchivePath)}");
        if (IsTarGZipArchive(fullArchivePath))
            await ExtractTarGZipAsync(sevenZipPath, fullArchivePath, root, cancellationToken);
        else
            await ExtractHereAsync(sevenZipPath, fullArchivePath, root, cancellationToken);
        ProgressBar.WriteLine("[INFO] Archive extraction to disk completed.\n");
    }

    public static ArchiveInput? ResolveExtracted(string applicationDirectory, string archivePath)
    {
        string root = Path.GetFullPath(applicationDirectory);
        string chunkDirectory = Path.Combine(root, "ldiff");
        string? manifestPath = FindManifestOrNull(root);
        bool hasChunks = Directory.Exists(chunkDirectory);

        if (!hasChunks && manifestPath is null)
            return null;

        if (hasChunks != (manifestPath is not null))
        {
            throw new InvalidDataException($"Archive '{Path.GetFileName(archivePath)}' contains incomplete LDiff input. A manifest and ldiff directory must both be present.");
        }

        return new ArchiveInput(manifestPath!, chunkDirectory, Path.GetFullPath(archivePath));
    }

    public static ArchiveInput? ResolveExisting(string applicationDirectory)
    {
        string root = Path.GetFullPath(applicationDirectory);
        string chunkDirectory = Path.Combine(root, "ldiff");
        string? manifestPath = FindManifestOrNull(root);
        bool hasChunks = Directory.Exists(chunkDirectory);

        if (hasChunks != (manifestPath is not null))
        {
            throw new InvalidDataException("Existing LDiff input is incomplete. A manifest and ldiff directory must both be present.");
        }

        if (!hasChunks)
            return null;

        return new ArchiveInput(manifestPath!, chunkDirectory, null);
    }

    public static bool Cleanup(ArchiveInput input)
    {
        string root = Path.GetFullPath(Path.GetDirectoryName(input.ManifestPath) ?? AppContext.BaseDirectory);
        bool success = true;

        try
        {
            if (Directory.Exists(input.ChunkDirectory))
            {
                foreach (string file in Directory.EnumerateFiles(input.ChunkDirectory, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(input.ChunkDirectory, recursive: true);
            }
        }
        catch (Exception ex)
        {
            ProgressBar.WriteLine($"[WARNING] Could not remove LDiff directory: {ex.Message}");
            success = false;
        }

        string[] manifests = [];
        try
        {
            manifests = FindManifestFiles(root);
        }
        catch (Exception ex)
        {
            ProgressBar.WriteLine($"[WARNING] Could not enumerate manifest files: {ex.Message}");
            success = false;
        }

        foreach (string manifest in manifests)
        {
            try
            {
                File.SetAttributes(manifest, FileAttributes.Normal);
                File.Delete(manifest);
            }
            catch (Exception ex)
            {
                ProgressBar.WriteLine($"[WARNING] Could not remove manifest '{Path.GetFileName(manifest)}': {ex.Message}");
                success = false;
            }
        }

        if (success && !string.IsNullOrWhiteSpace(input.ArchivePath) && !DeleteArchive(input.ArchivePath))
            success = false;

        if (success)
            ProgressBar.WriteLine("[INFO] Patch input files cleaned up.\n");
        return success;
    }

    public static bool DeleteArchive(string archivePath)
    {
        try
        {
            string fullPath = Path.GetFullPath(archivePath);
            if (File.Exists(fullPath))
            {
                File.SetAttributes(fullPath, FileAttributes.Normal);
                File.Delete(fullPath);
            }
            ProgressBar.WriteLine($"[INFO] Removed archive: {Path.GetFileName(fullPath)}");
            return true;
        }
        catch (Exception ex)
        {
            ProgressBar.WriteLine($"[WARNING] Could not remove archive '{Path.GetFileName(archivePath)}': {ex.Message}");
            return false;
        }
    }

    private static bool IsSupportedArchive(string archivePath)
    {
        string name = Path.GetFileName(archivePath);
        return SupportedExtensions.Contains(Path.GetExtension(archivePath)) ||
               name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTarGZipArchive(string archivePath)
    {
        string name = Path.GetFileName(archivePath);
        return name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task ExtractTarGZipAsync(
        string sevenZipPath,
        string archivePath,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        string temporaryDirectory = Path.Combine(Path.GetTempPath(), $"KitsuneSophonPatcher_{Guid.NewGuid():N}");

        Directory.CreateDirectory(temporaryDirectory);

        try
        {
            string archiveName = Path.GetFileName(archivePath);
            string tarName = archiveName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
                ? archiveName[..^3]
                : $"{Path.GetFileNameWithoutExtension(archiveName)}.tar";
            string tarPath = Path.Combine(temporaryDirectory, tarName);

            await using (var input = new FileStream(
                archivePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                131072,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                using var gzip = new GZipStream(input, CompressionMode.Decompress, leaveOpen: true);
                await using var output = new FileStream(
                    tarPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    131072,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                await gzip.CopyToAsync(output, cancellationToken);
            }

            await ExtractHereAsync(sevenZipPath, tarPath, outputDirectory, cancellationToken);
        }
        finally
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(
                    temporaryDirectory, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); }
                    catch {}
                }

                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch {}
        }
    }

    private static int GetArchivePriority(string archivePath)
    {
        string name = Path.GetFileName(archivePath);
        if (name.StartsWith("game_", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (name.StartsWith("audio_", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (name.StartsWith("BeyondAssets_", StringComparison.OrdinalIgnoreCase))
            return 2;
        return 3;
    }

    private static string? FindManifestOrNull(string root)
    {
        string[] manifests = FindManifestFiles(root);
        string? exactManifest = manifests.FirstOrDefault(path =>
            Path.GetFileName(path).Equals("manifest", StringComparison.OrdinalIgnoreCase));
        if (exactManifest is not null)
            return exactManifest;

        if (manifests.Length == 1)
            return manifests[0];

        if (manifests.Length > 1)
        {
            string names = string.Join(", ", manifests.Select(Path.GetFileName));
            throw new InvalidOperationException($"Multiple manifest files were found ({names}). Keep only the manifest for the current archive.");
        }

        return null;
    }

    private static string[] FindManifestFiles(string root)
    {
        return Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly)
            .Where(path =>
            {
                string name = Path.GetFileName(path);
                return name.Equals("manifest", StringComparison.OrdinalIgnoreCase) ||
                       name.StartsWith("manifest_", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static async Task ExtractHereAsync(
        string sevenZipPath,
        string archivePath,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = sevenZipPath,
            WorkingDirectory = outputDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        startInfo.ArgumentList.Add("x");
        startInfo.ArgumentList.Add(archivePath);
        startInfo.ArgumentList.Add($"-o{outputDirectory}");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-aoa");
        startInfo.ArgumentList.Add("-bsp1");

        ProgressBar.ReportPercent("ARCHIVE", 0, "Starting", decimalPlaces: 2);
        using ArchiveProgressTracker? tracker = await CreateArchiveProgressTrackerAsync(
            sevenZipPath, archivePath, outputDirectory, cancellationToken);
        using var process = new Process { StartInfo = startInfo };
        using var progressCancellation = new CancellationTokenSource();
        Task progressTask = tracker?.RunAsync(progressCancellation.Token) ?? Task.CompletedTask;

        try
        {
            if (!process.Start())
                throw new InvalidOperationException("The 7-Zip process could not be started.");

            Task<string> stdoutTask = ReadStandardOutputWithProgressAsync(
                process.StandardOutput, tracker, cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            progressCancellation.Cancel();
            await progressTask;
            string stdout = await stdoutTask;
            string stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                ProgressBar.End();
                string details = string.Join(Environment.NewLine,
                    new[] { stderr.Trim(), stdout.Trim() }
                        .Where(value => !string.IsNullOrWhiteSpace(value)));
                throw new InvalidOperationException(
                    $"7-Zip could not extract the archive (exit code {process.ExitCode})." +
                    (string.IsNullOrWhiteSpace(details) ? string.Empty : Environment.NewLine + details));
            }

            if (tracker is not null)
                tracker.ReportComplete();
            else
                ProgressBar.ReportPercent("ARCHIVE", 100, "Complete", decimalPlaces: 2);
            ProgressBar.End();
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch {}
            throw;
        }
        finally
        {
            progressCancellation.Cancel();
            try { await progressTask; }
            catch {}
        }
    }

    private static async Task<ArchiveProgressTracker?> CreateArchiveProgressTrackerAsync(
        string sevenZipPath,
        string archivePath,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = sevenZipPath,
            WorkingDirectory = outputDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        startInfo.ArgumentList.Add("l");
        startInfo.ArgumentList.Add("-slt");
        startInfo.ArgumentList.Add("-ba");
        startInfo.ArgumentList.Add("-sccUTF-8");
        startInfo.ArgumentList.Add(archivePath);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                return null;

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            string listing = await stdoutTask;
            await stderrTask;

            if (process.ExitCode != 0)
                return null;

            return ArchiveProgressTracker.Create(outputDirectory, listing);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch {}
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string> ReadStandardOutputWithProgressAsync(
        StreamReader reader,
        ArchiveProgressTracker? tracker,
        CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var digits = new StringBuilder(8);
        char[] buffer = new char[1024];

        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (read == 0)
                break;

            for (int index = 0; index < read; index++)
            {
                char current = buffer[index];
                output.Append(current);

                if (char.IsDigit(current))
                {
                    if (digits.Length < 8)
                        digits.Append(current);
                    else
                        digits.Clear();
                }
                else if ((current == '.' || current == ',') && digits.Length > 0 &&
                         !digits.ToString().Contains('.') && !digits.ToString().Contains(','))
                {
                    digits.Append('.');
                }
                else if (current == '%' && digits.Length > 0 &&
                         double.TryParse(digits.ToString(), System.Globalization.NumberStyles.AllowDecimalPoint,
                             System.Globalization.CultureInfo.InvariantCulture, out double percent) &&
                         percent is >= 0d and <= 100d)
                {
                    if (tracker is null)
                        ProgressBar.ReportPercent("ARCHIVE", percent, decimalPlaces: 2);
                    else
                        tracker.ReportFallbackPercent(percent);
                    digits.Clear();
                }
                else
                {
                    digits.Clear();
                }
            }
        }

        return output.ToString();
    }

    private sealed class ArchiveProgressTracker : IDisposable
    {
        private readonly FileSystemWatcher _watcher;
        private readonly Dictionary<string, long> _files;
        private readonly Dictionary<string, long> _observedSizes = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte> _trackedFiles = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _sync = new();
        private readonly long _totalBytes;
        private long _completedBytes;
        private double _fallbackPercent;
        private int _watcherFailed;
        private string? _lastReportedPercent;

        private ArchiveProgressTracker(string outputDirectory, Dictionary<string, long> files)
        {
            _files = files;
            _totalBytes = files.Values.Sum();
            _watcher = new FileSystemWatcher(outputDirectory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 65536
            };
            _watcher.Created += (_, e) => MarkChanged(e.FullPath);
            _watcher.Changed += (_, e) => MarkChanged(e.FullPath);
            _watcher.Deleted += (_, e) => MarkChanged(e.FullPath);
            _watcher.Renamed += (_, e) =>
            {
                MarkChanged(e.OldFullPath);
                MarkChanged(e.FullPath);
            };
            _watcher.Error += (_, _) => Interlocked.Exchange(ref _watcherFailed, 1);
            _watcher.EnableRaisingEvents = true;
        }

        public static ArchiveProgressTracker? Create(string outputDirectory, string listing)
        {
            var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            string root = Path.GetFullPath(outputDirectory);
            string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string? path = null;
            string? folder = null;
            string? attributes = null;
            long size = -1;

            void AddEntry()
            {
                bool isDirectory = folder == "+" ||
                    (attributes?.TrimStart().StartsWith("D", StringComparison.Ordinal) ?? false);
                if (path is null || isDirectory || size < 0)
                    return;

                try
                {
                    string relativePath = path.Replace('/', Path.DirectorySeparatorChar)
                        .Replace('\\', Path.DirectorySeparatorChar);
                    if (Path.IsPathRooted(relativePath))
                        return;

                    string fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
                    if (fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                        files.TryAdd(fullPath, size);
                }
                catch {}
            }

            foreach (string line in listing.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                int separator = line.IndexOf(" = ", StringComparison.Ordinal);
                if (separator < 0)
                    continue;

                string key = line[..separator];
                string value = line[(separator + 3)..];

                if (key.Equals("Path", StringComparison.Ordinal))
                {
                    AddEntry();
                    path = value;
                    folder = null;
                    attributes = null;
                    size = -1;
                }
                else if (key.Equals("Folder", StringComparison.Ordinal))
                {
                    folder = value;
                }
                else if (key.Equals("Attributes", StringComparison.Ordinal))
                {
                    attributes = value;
                }
                else if (key.Equals("Size", StringComparison.Ordinal) &&
                         long.TryParse(value, System.Globalization.NumberStyles.Integer,
                             System.Globalization.CultureInfo.InvariantCulture, out long parsedSize))
                {
                    size = parsedSize;
                }
            }

            AddEntry();
            if (files.Count == 0 || files.Values.Sum() <= 0)
                return null;

            try
            {
                return new ArchiveProgressTracker(root, files);
            }
            catch
            {
                return null;
            }
        }

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Refresh();

                    double percent;
                    lock (_sync)
                    {
                        percent = _totalBytes <= 0
                            ? 0d
                            : Math.Clamp(_completedBytes * 100d / _totalBytes, 0d, 100d);
                        if (Volatile.Read(ref _watcherFailed) != 0)
                            percent = Math.Max(percent, _fallbackPercent);
                    }

                    string formattedPercent = percent.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                    if (!string.Equals(formattedPercent, _lastReportedPercent, StringComparison.Ordinal))
                    {
                        ProgressBar.ReportPercent("ARCHIVE", percent, decimalPlaces: 2);
                        _lastReportedPercent = formattedPercent;
                    }

                    await Task.Delay(100, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {}
        }

        public void ReportFallbackPercent(double percent)
        {
            lock (_sync)
                _fallbackPercent = Math.Max(_fallbackPercent, Math.Clamp(percent, 0d, 100d));
        }

        public void ReportComplete()
        {
            Refresh();
            ProgressBar.ReportPercent("ARCHIVE", 100, "Complete", decimalPlaces: 2);
        }

        private void MarkChanged(string path)
        {
            try
            {
                string fullPath = Path.GetFullPath(path);
                if (_files.ContainsKey(fullPath))
                    _trackedFiles.TryAdd(fullPath, 0);
            }
            catch {}
        }

        private void Refresh()
        {
            foreach (string path in _trackedFiles.Keys)
            {
                if (!_files.TryGetValue(path, out long expectedSize))
                {
                    _trackedFiles.TryRemove(path, out _);
                    continue;
                }

                long currentSize = 0;
                bool exists = false;
                try
                {
                    if (File.Exists(path))
                    {
                        exists = true;
                        currentSize = Math.Min(new FileInfo(path).Length, expectedSize);
                    }
                }
                catch {}

                lock (_sync)
                {
                    _observedSizes.TryGetValue(path, out long previousSize);
                    _observedSizes[path] = currentSize;
                    _completedBytes = Math.Max(0, _completedBytes + currentSize - previousSize);
                }

                if (!exists || currentSize >= expectedSize)
                    _trackedFiles.TryRemove(path, out _);
            }
        }

        public void Dispose() => _watcher.Dispose();
    }
}
