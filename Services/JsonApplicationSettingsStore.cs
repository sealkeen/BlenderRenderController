using System.Text.Json;
using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

/// <summary>Persists user-specific application settings under LocalAppData.</summary>
public sealed class JsonApplicationSettingsStore : IApplicationSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private readonly string _filePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AspNetCoreRenderController", "application-settings.json");
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<ApplicationSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_filePath)) return new ApplicationSettings();
            try
            {
                await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
                var document = await JsonSerializer.DeserializeAsync<ApplicationSettingsDocument>(stream, JsonOptions, cancellationToken);
                return document?.ApplicationSettings ?? new ApplicationSettings();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return new ApplicationSettings();
            }
        }
        finally { _gate.Release(); }
    }

    public async Task SaveLastBlenderExePathAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A Blender executable path is required.", nameof(path));
        var fullPath = Path.GetFullPath(path.Trim());
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var document = new ApplicationSettingsDocument { ApplicationSettings = new ApplicationSettings { LastBlenderExePath = fullPath } };
            var temp = _filePath + ".tmp";
            try
            {
                await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(stream, document, JsonOptions, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }
                File.Move(temp, _filePath, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        finally { _gate.Release(); }
    }
}
