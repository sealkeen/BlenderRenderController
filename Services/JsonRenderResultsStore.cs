using System.Text.Json;
using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

/// <summary>Thread-safe in-memory render result index persisted as JSON in LocalAppData.</summary>
public sealed class JsonRenderResultsStore : IRenderResultsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly string _filePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AspNetCoreRenderController", "render-results.json");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, RenderSceneResults> _scenes = new(PathComparer);
    private bool _loaded;

    public Task AddAsync(string scenePath, string resultPath, CancellationToken cancellationToken = default)
        => AddManyAsync(scenePath, [resultPath], cancellationToken);

    public async Task AddManyAsync(string scenePath, IEnumerable<string> resultPaths, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(scenePath) || resultPaths is null) return;
        var paths = resultPaths.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Path.GetFullPath(x)).ToArray();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsureLoadedAsync(cancellationToken);
            var sceneKey = ToSceneKey(scenePath);
            if (!_scenes.TryGetValue(sceneKey, out var scene))
            {
                scene = new RenderSceneResults { Scene = sceneKey };
                _scenes.Add(sceneKey, scene);
            }
            foreach (var fullResultPath in paths)
            {
                scene.RenderResults.RemoveAll(x => PathComparer.Equals(Path.GetFullPath(x), fullResultPath));
                scene.RenderResults.Add(fullResultPath);
            }
            await PersistAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<RenderSceneResults>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsureLoadedAsync(cancellationToken);
            return _scenes.Values.OrderBy(x => x.Scene, StringComparer.OrdinalIgnoreCase)
                .Select(x => new RenderSceneResults { Scene = x.Scene, RenderResults = x.RenderResults.ToList() }).ToArray();
        }
        finally { _gate.Release(); }
    }

    public bool Contains(string sceneKey, string resultPath)
    {
        // Used only to authorize media reads; the in-memory cache is initialized by GetAllAsync.
        if (!_loaded || !_scenes.TryGetValue(sceneKey, out var scene)) return false;
        var full = Path.GetFullPath(resultPath);
        return scene.RenderResults.Any(x => PathComparer.Equals(Path.GetFullPath(x), full));
    }

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_loaded) return;
        if (File.Exists(_filePath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(_filePath, ct);
                var document = JsonSerializer.Deserialize<RenderResultsDocument>(json, JsonOptions) ?? new RenderResultsDocument();
                var entries = document.ArrayOfScenes;
                foreach (var item in entries.Where(x => !string.IsNullOrWhiteSpace(x.Scene)))
                {
                    var distinct = (item.RenderResults ?? []).Where(x => !string.IsNullOrWhiteSpace(x))
                        .Distinct(PathComparer).ToList();
                    _scenes[item.Scene] = new RenderSceneResults { Scene = item.Scene, RenderResults = distinct };
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // A corrupt/unavailable cache must not prevent Blender rendering.
            }
        }
        _loaded = true;
    }

    private async Task PersistAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var temp = _filePath + ".tmp";
        var document = new RenderResultsDocument
        {
            ArrayOfScenes = _scenes.Values.OrderBy(x => x.Scene).ToList()
        };
        var json = JsonSerializer.Serialize(document, JsonOptions);
        await File.WriteAllTextAsync(temp, json, ct);
        File.Move(temp, _filePath, true);
    }

    private static string ToSceneKey(string scenePath)
    {
        var full = Path.GetFullPath(scenePath);
        // Relative key keeps the JSON readable and uses the host OS's path separator.
        return Path.GetRelativePath(Environment.CurrentDirectory, full);
    }
}
