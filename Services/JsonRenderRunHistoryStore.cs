using System.Text.Json;
using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

/// <summary>Thread-safe, readable JSON document store keyed by the Scene path.</summary>
public sealed class JsonRenderRunHistoryStore : IRenderRunHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private readonly string _filePath;
    private readonly ILogger<JsonRenderRunHistoryStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonRenderRunHistoryStore(ILogger<JsonRenderRunHistoryStore> logger)
    {
        _logger = logger;
        _filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AspNetCoreRenderController", "render-runs.json");
    }

    public async Task<IReadOnlyList<RenderRunPreset>> GetAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return await ReadUnsafeAsync(cancellationToken); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<RenderRunPreset>> UpsertSceneAsync(RenderRunPreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var normalized = new RenderRunPreset
        {
            BlenderExecutable = preset.BlenderExecutable.Trim(), Scene = preset.Scene.Trim(), OutputPattern = preset.OutputPattern.Trim()
        };
        if (string.IsNullOrWhiteSpace(normalized.Scene) || string.IsNullOrWhiteSpace(normalized.BlenderExecutable) || string.IsNullOrWhiteSpace(normalized.OutputPattern))
            throw new ArgumentException("Blender executable, scene and output pattern are required.", nameof(preset));

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var history = (await ReadUnsafeAsync(cancellationToken)).ToList();
            var matching = history.Where(x => SameScene(x.Scene, normalized.Scene)).ToList();
            var existing = matching.FirstOrDefault();
            if (existing is null)
            {
                existing = normalized;
            }
            else
            {
                // Consolidate any duplicate legacy entries for this scene before updating it.
                foreach (var duplicate in matching.Skip(1))
                {
                    existing.StartFrames.AddRange(duplicate.StartFrames.Where(x => !existing.StartFrames.Contains(x)));
                    existing.EndFrames.AddRange(duplicate.EndFrames.Where(x => !existing.EndFrames.Contains(x)));
                    existing.Samples.AddRange(duplicate.Samples.Where(x => !existing.Samples.Contains(x)));
                    history.Remove(duplicate);
                }
                existing.BlenderExecutable = normalized.BlenderExecutable;
                existing.OutputPattern = normalized.OutputPattern;
                history.Remove(existing);
            }
            history.Insert(0, existing);

            MoveToEnd(existing.StartFrames, preset.StartFrames.LastOrDefault(), allowZero: true);
            MoveToEnd(existing.EndFrames, preset.EndFrames.LastOrDefault(), allowZero: true);
            MoveToEnd(existing.Samples, preset.Samples.LastOrDefault(), allowZero: false);
            await WriteUnsafeAsync(history, cancellationToken);
            return history;
        }
        finally { _gate.Release(); }
    }

    private async Task<IReadOnlyList<RenderRunPreset>> ReadUnsafeAsync(CancellationToken ct)
    {
        if (!File.Exists(_filePath)) return Array.Empty<RenderRunPreset>();
        try
        {
            await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var data = await JsonSerializer.DeserializeAsync<List<RenderRunPreset>>(stream, JsonOptions, ct);
            if (data is null) return Array.Empty<RenderRunPreset>();
            foreach (var item in data)
            {
                item.StartFrames = (item.StartFrames ?? []).Distinct().ToList();
                item.EndFrames = (item.EndFrames ?? []).Distinct().ToList();
                item.Samples = (item.Samples ?? []).Distinct().ToList();
            }
            return data.Where(x => !string.IsNullOrWhiteSpace(x.Scene)).ToArray();
        }
        catch (JsonException ex) { _logger.LogWarning(ex, "Invalid render history JSON at {Path}; treating it as empty.", _filePath); return Array.Empty<RenderRunPreset>(); }
    }

    private async Task WriteUnsafeAsync(List<RenderRunPreset> history, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var temp = _filePath + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 16384, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, history, JsonOptions, ct);
                await stream.FlushAsync(ct);
            }
            File.Move(temp, _filePath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void MoveToEnd(List<int> values, int value, bool allowZero)
    {
        if (value < 0 || (!allowZero && value == 0)) return;
        values.RemoveAll(x => x == value);
        values.Add(value);
    }
    private static bool SameScene(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
