using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;
using Microsoft.Extensions.Options;

namespace BlenderRenderController.Services;

public sealed class RenderWorker : BackgroundService
{
    private readonly IRenderJobQueue _queue;
    private readonly IRenderLogStore _logs;
    private readonly BlenderProcessRunner _runner;
    private readonly IGpuRecoveryService _gpu;
    private readonly IRenderJobState _state;
    private readonly RenderOptions _defaults;
    private readonly ILogger<RenderWorker> _logger;
    private readonly IApplicationSettingsStore _applicationSettings;

    public RenderWorker(IRenderJobQueue queue, IRenderLogStore logs,
        BlenderProcessRunner runner, IGpuRecoveryService gpu,
        IRenderJobState state, IApplicationSettingsStore applicationSettings,
        IOptions<RenderOptions> options, ILogger<RenderWorker> logger)
    {
        _queue = queue; _logs = logs; _runner = runner; _gpu = gpu;
        _state = state; _applicationSettings = applicationSettings; _defaults = options.Value; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            RenderJob job;
            try { job = await _queue.DequeueAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }

            using var jobLifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _state.GetCancellationToken(job.Id));
            await ExecuteJobAsync(job, jobLifetime.Token);
        }
    }

    private async Task ExecuteJobAsync(RenderJob job, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            job.Status = RenderJobStatus.Cancelled;
            job.FinishedAt = DateTimeOffset.UtcNow;
            _logs.Add(job.Id, RenderLogKind.Runner, "[CANCELLED] Render cancelled before execution.");
            return;
        }
        job.Status = RenderJobStatus.Running;
        job.StartedAt = DateTimeOffset.UtcNow;
        var p = job.Parameters;
        try
        {
            Validate(p);
            if (!File.Exists(p.BlenderExe))
                throw new FileNotFoundException("Blender executable not found.", p.BlenderExe);
            if (!File.Exists(p.ScenePath))
                throw new FileNotFoundException("Blender scene not found.", p.ScenePath);

            var chunks = GenerateChunks(p.FrameStart, p.FrameEnd, p.ChunkSize);
            job.TotalChunks = chunks.Count;

            _logs.Add(job.Id, RenderLogKind.Runner,
                $"Job started. Frames {p.FrameStart}-{p.FrameEnd}; {chunks.Count} chunks; overwrite={p.Overwrite}.");

            for (int i = 0; i < chunks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (chunkStart, chunkEnd) = chunks[i];
                job.CurrentChunk = i + 1;
                _logs.Add(job.Id, RenderLogKind.Runner,
                    $"========== Chunk {i + 1}/{chunks.Count}: {chunkStart}-{chunkEnd} ==========");

                bool success = false;
                int? crashFrame = null;

                for (int attempt = 1; attempt <= p.MaxRetries; attempt++)
                {
                    int? start = crashFrame.HasValue
                        ? crashFrame
                        : FirstMissingFrame(chunkStart, chunkEnd, p);

                    if (start is null)
                    {
                        _logs.Add(job.Id, RenderLogKind.Runner,
                            $"[SKIP] Chunk {chunkStart}-{chunkEnd}: all output frames already exist.");
                        success = true;
                        break;
                    }

                    _logs.Add(job.Id, RenderLogKind.Runner,
                        $"[CHUNK] {chunkStart}-{chunkEnd}, attempt {attempt}/{p.MaxRetries}, rendering {start}-{chunkEnd}.");

                    BlenderRunResult result;
                    try
                    {
                        using var processLifetime = _state.BeginProcess(job.Id);
                        result = await _runner.RunAsync(job.Id, p, start.Value, chunkEnd, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logs.Add(job.Id, RenderLogKind.Runner, $"[PROCESS-ERROR] {ex}");
                        result = new(-1, null, null);
                    }

                    job.LastFrameSeen = result.LastFrame;
                    if (result.LastFrame is not null)
                        _logs.Add(job.Id, RenderLogKind.Runner,
                            $"[INF] Last frame acquired from Blender output: {result.LastFrame}. {result.LastFrameLine}");

                    if (result.ExitCode == 0)
                    {
                        _logs.Add(job.Id, RenderLogKind.Runner,
                            $"[OK] Chunk {chunkStart}-{chunkEnd} completed.");
                        success = true;
                        break;
                    }

                    crashFrame = result.LastFrame;
                    _logs.Add(job.Id, RenderLogKind.Runner,
                        $"[FAIL] Blender exit code {result.ExitCode}; last frame={crashFrame?.ToString() ?? "unknown"}.");

                    // Only restart the adapter when the independent GPU probe fails.
                    var responsive = await _gpu.IsDriverResponsiveAsync(job.Id, ct);
                    if (!responsive)
                    {
                        var recovery = await _gpu.TryRecoverAsync(job.Id, ct);
                        _logs.Add(job.Id, RenderLogKind.Runner,
                            $"[GPU-RECOVERY] {recovery.Message}");
                        if (!recovery.RestartSucceeded)
                            _logs.Add(job.Id, RenderLogKind.Runner,
                                "[WARNING] GPU recovery was not verified. Blender retry will still be attempted.");
                    }
                    else
                    {
                        _logs.Add(job.Id, RenderLogKind.Runner,
                            "[INFO] GPU probe is responsive; no driver restart requested.");
                    }

                    if (attempt < p.MaxRetries)
                    {
                        _logs.Add(job.Id, RenderLogKind.Runner,
                            $"[RETRY] Waiting {p.RetryDelaySeconds}s before retry.");
                        await Task.Delay(TimeSpan.FromSeconds(p.RetryDelaySeconds), ct);
                    }
                }

                if (!success)
                    throw new InvalidOperationException($"Chunk {chunkStart}-{chunkEnd} failed after {p.MaxRetries} attempts.");
            }

            job.Status = RenderJobStatus.Completed;
            _logs.Add(job.Id, RenderLogKind.Runner, "[SUMMARY] All chunks completed successfully.");
            if (File.Exists(p.BlenderExe))
            {
                try
                {
                    await _applicationSettings.SaveLastBlenderExePathAsync(p.BlenderExe, CancellationToken.None);
                    _logs.Add(job.Id, RenderLogKind.Runner, "[SETTINGS] Last Blender executable path updated.");
                }
                catch (Exception settingsError)
                {
                    _logger.LogWarning(settingsError, "Render job {JobId} completed, but the last Blender executable path could not be saved.", job.Id);
                }
            }
        }
        catch (OperationCanceledException)
        {
            job.Status = RenderJobStatus.Cancelled;
            _logs.Add(job.Id, RenderLogKind.Runner, "[CANCELLED] Render job cancelled.");
        }
        catch (Exception ex)
        {
            job.Status = RenderJobStatus.Failed;
            job.Error = ex.Message;
            _logs.Add(job.Id, RenderLogKind.Runner, $"[FATAL] {ex}");
            _logger.LogError(ex, "Render job {JobId} failed", job.Id);
        }
        finally
        {
            job.FinishedAt = DateTimeOffset.UtcNow;
        }
    }

    private static void Validate(RenderOptions p)
    {
        if (p.FrameStart > p.FrameEnd) throw new ArgumentException("FrameStart must be <= FrameEnd.");
        if (p.ChunkSize < 1) throw new ArgumentException("ChunkSize must be positive.");
        if (p.MaxSamples < 1) throw new ArgumentException("MaxSamples must be positive.");
        if (p.FramePadding < 1 || p.FramePadding > 8) throw new ArgumentException("FramePadding must be 1..8.");
        if (!p.OutputPattern.Contains('#')) throw new ArgumentException("OutputPattern must contain frame # placeholders.");
        if (p.MaxRetries < 1) throw new ArgumentException("MaxRetries must be positive.");
        if (p.GpuBackend is not ("vulkan" or "opengl")) throw new ArgumentException("Unsupported GPU backend.");
    }

    private static List<(int Start, int End)> GenerateChunks(int start, int end, int size)
    {
        var chunks = new List<(int, int)>();
        for (int current = start; current <= end;)
        {
            int chunkEnd = (int)Math.Min((long)current + size - 1, end);
            chunks.Add((current, chunkEnd));
            current = chunkEnd + 1;
        }
        return chunks;
    }

    private static int? FirstMissingFrame(int start, int end, RenderOptions p)
    {
        if (p.Overwrite) return start;
        for (int frame = start; frame <= end; frame++)
        {
            var path = FramePath(frame, p);
            if (!File.Exists(path)) return frame;
        }
        return null;
    }

    private static string FramePath(int frame, RenderOptions p)
    {
        var marker = new string('#', p.FramePadding);
        var replacement = frame.ToString($"D{p.FramePadding}");
        return p.OutputPattern.Replace(marker, replacement, StringComparison.Ordinal) + p.OutputExtension;
    }
}
