using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

/// <summary>Lists safe locations and imports render outputs from selected .blend projects.</summary>
public sealed class BlendExplorerService
{
    private static readonly HashSet<string> RenderExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".exr", ".hdr", ".bmp", ".webp", ".tga", ".mp4", ".mov", ".mkv", ".avi", ".webm" };
    private static readonly HashSet<string> WindowsSystemSegments = new(StringComparer.OrdinalIgnoreCase)
    { "Windows", "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs", "ProgramData", "Program Files", "Program Files (x86)", "Boot", "Config.Msi" };
    private static readonly HashSet<string> UnixSystemRoots = new(StringComparer.Ordinal)
    { "/proc", "/sys", "/dev", "/run", "/etc", "/usr", "/var", "/bin", "/sbin", "/lib", "/lib64", "/boot", "/root", "/opt" };

    private readonly IApplicationSettingsStore _settings;
    private readonly IRenderResultsStore _results;

    public BlendExplorerService(IApplicationSettingsStore settings, IRenderResultsStore results)
    { _settings = settings; _results = results; }

    public IReadOnlyList<BlendExplorerRoot> GetRoots()
    {
        var roots = new List<BlendExplorerRoot>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                    roots.Add(new BlendExplorerRoot($"{drive.Name} ({drive.DriveType})", drive.RootDirectory.FullName));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (Directory.Exists(home)) roots.Add(new BlendExplorerRoot("Home", Path.GetFullPath(home)));
            foreach (var mountRoot in new[] { "/mnt", "/media", "/Volumes" })
            {
                if (Directory.Exists(mountRoot) && !roots.Any(x => PathComparer.Equals(x.Path, mountRoot)))
                    roots.Add(new BlendExplorerRoot("Mounted volumes", mountRoot));
            }
        }
        return roots;
    }

    public BlendExplorerListing Browse(string requestedPath)
    {
        var path = ValidateBrowseDirectoryPath(requestedPath);
        var directories = new List<BlendExplorerEntry>();
        var files = new List<BlendExplorerEntry>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            try
            {
                var attributes = File.GetAttributes(entry);
                var name = Path.GetFileName(entry);
                if (string.IsNullOrEmpty(name) || name.StartsWith(".", StringComparison.Ordinal) ||
                    (attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
                    continue;
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (IsSystemPath(entry)) continue;
                    directories.Add(new BlendExplorerEntry(name, entry, "directory"));
                }
                else if (string.Equals(Path.GetExtension(entry), ".blend", StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(new BlendExplorerEntry(name, entry, "blend"));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        directories.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        var parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent) || PathComparer.Equals(parent, path) || !IsWithinExplorerRoot(parent)) parent = null;
        return new BlendExplorerListing(path, parent, directories, files);
    }

    public async Task<BlendExplorerImportResult> ImportRenderOutputsAsync(string blendFilePath, CancellationToken cancellationToken)
    {
        var file = ValidateBlendFilePath(blendFilePath);
        var settings = await _settings.GetAsync(cancellationToken);
        var blenderExe = settings.LastBlenderExePath;
        if (string.IsNullOrWhiteSpace(blenderExe) || !File.Exists(blenderExe))
            throw new InvalidOperationException("A valid Blender executable must be configured on the Welcome screen first.");

        var outputPath = await ReadOutputPathWithBlenderAsync(blenderExe, file, cancellationToken);
        if (string.IsNullOrWhiteSpace(outputPath))
            throw new InvalidOperationException("Blender did not return a render output path for the selected scene.");
        outputPath = Path.GetFullPath(outputPath);

        // Blender's render.filepath contains a filename pattern (for example, "project-name_####").
        // Remove its final path segment and enumerate render files from the containing directory.
        var outputIsDirectory = Directory.Exists(outputPath) || Path.EndsInDirectorySeparator(outputPath);
        var outputDirectory = outputIsDirectory ? outputPath : Path.GetDirectoryName(outputPath);
        if (string.IsNullOrWhiteSpace(outputDirectory)) outputDirectory = Path.GetDirectoryName(file)!;
        outputDirectory = Path.GetFullPath(outputDirectory);
        if (!Directory.Exists(outputDirectory)) throw new DirectoryNotFoundException($"The render output directory does not exist: {outputDirectory}");
        outputDirectory = ValidateRenderOutputDirectoryPath(outputDirectory);

        var candidates = Directory.EnumerateFiles(outputDirectory, "*", SearchOption.TopDirectoryOnly)
            .Where(IsEligibleRenderFile)
            .OrderBy(p => p, PathComparer)
            .ToArray();

        await _results.AddManyAsync(file, candidates, cancellationToken);

        var sceneKey = Path.GetRelativePath(Environment.CurrentDirectory, Path.GetFullPath(file));
        return new BlendExplorerImportResult(sceneKey, outputDirectory, candidates.Length, candidates);
    }

    private static async Task<string?> ReadOutputPathWithBlenderAsync(string blenderExe, string blendFile, CancellationToken ct)
    {
        // Blender must deserialize the .blend internally to evaluate scene settings. C# does not
        // load/copy the file; only the short JSON result line is captured from the child process.
        const string marker = "BLEND_OUTPUT_JSON:";
        const string expression = "import bpy, json; print('BLEND_OUTPUT_JSON:' + json.dumps(bpy.path.abspath(bpy.context.scene.render.filepath)))";
        var start = new ProcessStartInfo
        {
            FileName = blenderExe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(blendFile) ?? Environment.CurrentDirectory
        };
        start.ArgumentList.Add("--background");
        start.ArgumentList.Add("--disable-autoexec");
        start.ArgumentList.Add(blendFile);
        start.ArgumentList.Add("--python-exit-code");
        start.ArgumentList.Add("1");
        start.ArgumentList.Add("--python-expr");
        start.ArgumentList.Add(expression);

        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        var outputPath = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            if (e.Data.StartsWith(marker, StringComparison.Ordinal))
            {
                try { outputPath.TrySetResult(JsonSerializer.Deserialize<string>(e.Data[marker.Length..])); }
                catch (JsonException) { outputPath.TrySetException(new InvalidDataException("Blender returned an invalid output path.")); }
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stderr)
            {
                if (stderr.Length < 4096) stderr.AppendLine(e.Data);
            }
        };
        if (!process.Start()) throw new InvalidOperationException("Could not start Blender.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            process.WaitForExit(); // Drain asynchronous output event callbacks.
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            throw new TimeoutException("Blender did not finish reading the project within two minutes.");
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            throw;
        }

        if (process.ExitCode != 0)
        {
            var detail = stderr.ToString();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail)
                ? $"Blender exited with code {process.ExitCode}."
                : $"Blender exited with code {process.ExitCode}: {detail}");
        }
        if (!outputPath.Task.IsCompleted)
            throw new InvalidOperationException("Blender completed without reporting the active scene's render filepath.");
        return await outputPath.Task;
    }


    private static bool IsEligibleRenderFile(string path)
    {
        if (!RenderExtensions.Contains(Path.GetExtension(path))) return false;
        try
        {
            var attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private string ValidateBlendFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Select a .blend file.");
        var full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ".blend", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only .blend files can be selected.");
        if (!File.Exists(full) || IsSystemPath(full) || HasReparsePointInPath(full) || !IsWithinExplorerRoot(full))
            throw new UnauthorizedAccessException("The selected file is missing or is outside the permitted non-system locations.");
        return full;
    }

    private string ValidateBrowseDirectoryPath(string path)
    {
        var full = ValidateNonSystemDirectoryPath(path);
        if (!IsWithinExplorerRoot(full))
            throw new UnauthorizedAccessException("The directory is outside the permitted explorer locations.");
        return full;
    }

    private static string ValidateNonSystemDirectoryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A directory path is required.");
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full) || IsSystemPath(full) || HasReparsePointInPath(full))
            throw new UnauthorizedAccessException("The directory does not exist or is a restricted system path.");
        return full;
    }

    private static string ValidateRenderOutputDirectoryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A render output directory path is required.");
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full) || IsSystemPath(full) || HasSystemReparsePointTargetInPath(full))
            throw new UnauthorizedAccessException("The render output directory does not exist or resolves to a restricted system path.");

        // The selected directory should contain render outputs, not arbitrary files.
        var files = Directory.EnumerateFiles(full, "*", SearchOption.TopDirectoryOnly).ToArray();
        var visibleFiles = files.Where(file =>
        {
            try { return (File.GetAttributes(file) & (FileAttributes.Hidden | FileAttributes.System)) == 0; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }).ToArray();
        if (visibleFiles.Length == 0 || visibleFiles.Any(file => !RenderExtensions.Contains(Path.GetExtension(file))) ||
            !visibleFiles.Any(IsEligibleRenderFile))
            throw new UnauthorizedAccessException("The render output directory must contain at least one supported render file and no other visible file types.");
        return full;
    }

    private bool IsWithinExplorerRoot(string path)
    {
        var full = Path.GetFullPath(path);
        foreach (var root in GetRoots())
        {
            var relative = Path.GetRelativePath(root.Path, full);
            if (relative == ".") return true;
            if (Path.IsPathRooted(relative)) continue;
            if (relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, PathComparison)) return true;
        }
        return false;
    }


    private static bool HasReparsePointInPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        var remainder = full[root.Length..];
        foreach (var segment in remainder.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }


    private static bool HasSystemReparsePointTargetInPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        var remainder = full[root.Length..];
        foreach (var segment in remainder.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            try
            {
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) == 0) continue;
                FileSystemInfo link = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(current) : new FileInfo(current);
                var target = link.ResolveLinkTarget(returnFinalTarget: true);
                if (target is null || IsSystemPath(target.FullName)) return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsSystemPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
        {
            var segments = full.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            return segments.Any(WindowsSystemSegments.Contains);
        }
        var normalized = full.TrimEnd(Path.DirectorySeparatorChar);
        if (UnixSystemRoots.Contains(normalized)) return true;
        return UnixSystemRoots.Any(root => normalized.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
