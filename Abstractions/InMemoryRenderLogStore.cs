using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using BlenderRenderController.Models;

namespace BlenderRenderController.Abstractions;

public sealed class InMemoryRenderLogStore : IRenderLogStore
{
    private readonly ConcurrentQueue<RenderLogEntry> _entries = new();
    private readonly int _capacity;
    private readonly string _runnerLogPath;
    private readonly object _fileLock = new();

    public InMemoryRenderLogStore(IOptions<RenderOptions> options)
    {
        _capacity = Math.Max(100, options.Value.MaxInMemoryLogEntries);
        _runnerLogPath = options.Value.LogFile;
    }

    public void Add(Guid jobId, RenderLogKind kind, string message)
    {
        var entry = new RenderLogEntry(DateTimeOffset.UtcNow, jobId, kind, message);
        _entries.Enqueue(entry);

        while (_entries.Count > _capacity)
            _entries.TryDequeue(out _);

        // Match the Python script's persistent script/runner log.
        // Blender's potentially very large console stream remains in memory only.
        if (kind == RenderLogKind.Runner && !string.IsNullOrWhiteSpace(_runnerLogPath))
        {
            try
            {
                var fullPath = Path.GetFullPath(_runnerLogPath);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                lock (_fileLock)
                    File.AppendAllText(fullPath,
                        $"[{entry.Timestamp:O}] [{jobId}] {message}{Environment.NewLine}");
            }
            catch
            {
                // A log-disk failure must not terminate or mask a render operation.
                // The entry is still available in the in-memory log stream.
            }
        }
    }

    public IReadOnlyList<RenderLogEntry> Get(Guid jobId, RenderLogKind? kind = null, int take = 2000)
        => _entries.Where(x => x.JobId == jobId && (kind is null || x.Kind == kind))
                   .TakeLast(Math.Clamp(take, 1, 10000)).ToArray();
}
