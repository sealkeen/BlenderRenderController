using System.Collections.Concurrent;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

public interface IRenderJobState
{
    void Add(RenderJob job);
    RenderJob? Get(Guid id);
    IReadOnlyList<RenderJob> All();
    IReadOnlyList<RenderJob> Running();
    bool RequestCancellation(Guid id);
    CancellationToken GetCancellationToken(Guid id);
    IDisposable BeginProcess(Guid id);
    CancellationToken GetCurrentProcessToken(Guid id);
}

/// <summary>
/// Process-wide job registry. Job lifetime and cancellation are independent of
/// any HTTP request or browser connection.
/// </summary>
public sealed class RenderJobState : IRenderJobState
{
    private sealed class Entry(RenderJob job, CancellationTokenSource cancellation)
    {
        public RenderJob Job { get; } = job;
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public CancellationTokenSource? ProcessCancellation { get; set; }
        public object SyncRoot { get; } = new();
    }
    private readonly ConcurrentDictionary<Guid, Entry> _jobs = new();

    public void Add(RenderJob job)
    {
        if (!_jobs.TryAdd(job.Id, new Entry(job, new CancellationTokenSource())))
            throw new InvalidOperationException($"Render job {job.Id} is already registered.");
    }

    public RenderJob? Get(Guid id) => _jobs.TryGetValue(id, out var entry) ? entry.Job : null;
    public IReadOnlyList<RenderJob> All() => _jobs.Values.Select(x => x.Job).OrderByDescending(x => x.CreatedAt).ToArray();
    public IReadOnlyList<RenderJob> Running() => _jobs.Values.Select(x => x.Job)
        .Where(x => x.Status is RenderJobStatus.Queued or RenderJobStatus.Running)
        .OrderBy(x => x.CreatedAt).ToArray();

    public bool RequestCancellation(Guid id)
    {
        if (!_jobs.TryGetValue(id, out var entry)) return false;
        if (entry.Job.Status is not (RenderJobStatus.Queued or RenderJobStatus.Running)) return false;
        entry.Cancellation.Cancel();
        if (entry.Job.Status == RenderJobStatus.Queued)
        {
            entry.Job.Status = RenderJobStatus.Cancelled;
            entry.Job.FinishedAt = DateTimeOffset.UtcNow;
        }
        return true;
    }

    public CancellationToken GetCancellationToken(Guid id)
        => _jobs.TryGetValue(id, out var entry) ? entry.Cancellation.Token : new CancellationToken(true);

    public IDisposable BeginProcess(Guid id)
    {
        if (!_jobs.TryGetValue(id, out var entry))
            throw new InvalidOperationException($"Render job {id} is not registered.");

        lock (entry.SyncRoot)
        {
            entry.ProcessCancellation?.Cancel();
            entry.ProcessCancellation?.Dispose();
            entry.ProcessCancellation = CancellationTokenSource.CreateLinkedTokenSource(entry.Cancellation.Token);
            return new ProcessLifetime(entry);
        }
    }

    public CancellationToken GetCurrentProcessToken(Guid id)
    {
        if (!_jobs.TryGetValue(id, out var entry)) return new CancellationToken(true);
        lock (entry.SyncRoot)
            return entry.ProcessCancellation?.Token ?? new CancellationToken(true);
    }

    private sealed class ProcessLifetime(Entry entry) : IDisposable
    {
        private Entry? _entry = entry;
        public void Dispose()
        {
            var current = Interlocked.Exchange(ref _entry, null);
            if (current is null) return;
            lock (current.SyncRoot)
            {
                current.ProcessCancellation?.Cancel();
                current.ProcessCancellation?.Dispose();
                current.ProcessCancellation = null;
            }
        }
    }
}
