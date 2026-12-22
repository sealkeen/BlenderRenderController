using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;
using BlenderRenderController.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BlenderRenderController.Controllers;

[ApiController]
[Route("[controller]")]
public sealed class RenderController : Controller
{
    private readonly IRenderJobQueue _queue;
    private readonly IRenderJobState _state;
    private readonly IRenderLogStore _logs;
    private readonly IRenderRunHistoryStore _runHistory;
    private readonly RenderOptions _defaults;
    private readonly ISystemLoadsRecordingService _systemLoads;
    private readonly IApplicationSettingsStore _applicationSettings;

    public RenderController(IRenderJobQueue queue, IRenderJobState state,
        IRenderLogStore logs, IRenderRunHistoryStore runHistory, ISystemLoadsRecordingService systemLoads, IApplicationSettingsStore applicationSettings, IOptions<RenderOptions> options)
    {
        _queue = queue; _state = state; _logs = logs;
        _runHistory = runHistory; _systemLoads = systemLoads; _applicationSettings = applicationSettings; _defaults = options.Value;
    }

    [HttpGet("configuration")]
    public async Task<IActionResult> Configuration(CancellationToken ct)
    {
        var history = await _runHistory.GetAsync(ct);
        var options = _defaults.Copy();
        var applicationSettings = await _applicationSettings.GetAsync(ct);
        if (!string.IsNullOrWhiteSpace(applicationSettings.LastBlenderExePath) && System.IO.File.Exists(applicationSettings.LastBlenderExePath))
            options.BlenderExe = applicationSettings.LastBlenderExePath;

        // Restore the most recently used scene and its last frame/sample choices.
        var initial = history.FirstOrDefault() ?? new RenderRunPreset
        {
            BlenderExecutable = options.BlenderExe,
            Scene = options.ScenePath,
            OutputPattern = options.OutputPattern
        };

        if (string.IsNullOrWhiteSpace(applicationSettings.LastBlenderExePath) || !System.IO.File.Exists(applicationSettings.LastBlenderExePath))
            options.BlenderExe = initial.BlenderExecutable;
        options.ScenePath = initial.Scene;
        options.OutputPattern = initial.OutputPattern;
        if (initial.StartFrames.Count > 0) options.FrameStart = initial.StartFrames[^1];
        if (initial.EndFrames.Count > 0) options.FrameEnd = initial.EndFrames[^1];
        if (initial.Samples.Count > 0) options.MaxSamples = initial.Samples[^1];

        IEnumerable<RenderRunPreset> menuItems = history.Count > 0
            ? history
            : new[] { initial };

        return Ok(new
        {
            options,
            runHistory = ToClientHistory(menuItems),
            runningJobs = _state.Running()
        });
    }

    private static object[] ToClientHistory(IEnumerable<RenderRunPreset> history)
        => history.Select(x => (object)new
        {
            blenderExecutable = x.BlenderExecutable,
            scene = x.Scene,
            outputPattern = x.OutputPattern,
            startFrames = x.StartFrames,
            endFrames = x.EndFrames,
            samples = x.Samples
        }).ToArray();

    [HttpPost("start")]
    public async Task<IActionResult> Start([FromBody] RenderRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var p = _defaults.Copy();
        p.BlenderExe = request.BlenderExe;
        p.ScenePath = request.ScenePath;
        p.OutputPattern = request.OutputPattern;
        p.OutputExtension = request.OutputExtension;
        p.FramePadding = request.FramePadding;
        p.FrameStart = request.FrameStart;
        p.FrameEnd = request.FrameEnd;
        p.ChunkSize = request.ChunkSize;
        p.MaxSamples = request.MaxSamples;
        p.RenderEngine = request.RenderEngine;
        p.ImageFormat = request.ImageFormat;
        p.MaxRetries = request.MaxRetries;
        p.RetryDelaySeconds = request.RetryDelaySeconds;
        p.GpuBackend = request.GpuBackend;
        p.Overwrite = request.Overwrite;

        // A scene is the unique key. Its frame and sample choices are maintained as ordered arrays.
        var history = await _runHistory.UpsertSceneAsync(new RenderRunPreset
        {
            BlenderExecutable = p.BlenderExe,
            Scene = p.ScenePath,
            OutputPattern = p.OutputPattern,
            StartFrames = [p.FrameStart],
            EndFrames = [p.FrameEnd],
            Samples = [p.MaxSamples]
        }, CancellationToken.None);

        var job = new RenderJob { Parameters = p };
        _state.Add(job);
        // The HTTP request token is deliberately not passed to the background queue.
        // Once registered, closing the browser cannot cancel the render.
        await _queue.QueueAsync(job, CancellationToken.None);
        return AcceptedAtAction(nameof(Status), new { id = job.Id }, new
        {
            job.Id,
            job.Status,
            runHistory = ToClientHistory(history)
        });
    }

    [HttpGet("jobs")]
    public IActionResult Jobs() => Ok(_state.All());

    [HttpGet("running")]
    public IActionResult Running() => Ok(_state.Running());

    [HttpPost("jobs/{id:guid}/stop")]
    public IActionResult Stop(Guid id)
    {
        var job = _state.Get(id);
        if (job is null) return NotFound(new { message = "Render job not found." });
        if (!_state.RequestCancellation(id))
            return Conflict(new { message = $"Render is already {job.Status.ToString().ToLowerInvariant()} and cannot be stopped." });
        return Accepted(new { job.Id, Status = "CancellationRequested" });
    }

    [HttpGet("jobs/{id:guid}")]
    public IActionResult Status(Guid id)
        => _state.Get(id) is { } job ? Ok(job) : NotFound();


    [HttpPost("jobs/{id:guid}/system-loads/record")]
    public async Task<IActionResult> RecordSystemLoads(Guid id)
    {
        var job = _state.Get(id);
        if (job is null) return NotFound();
        if (job.Status is not (RenderJobStatus.Queued or RenderJobStatus.Running)) return NoContent();

        // The recording request is tied both to this browser connection and to
        // the currently executing Blender process. Either ending stops sampling.
        var processToken = _state.GetCurrentProcessToken(id);
        if (processToken.IsCancellationRequested) return NoContent();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            HttpContext.RequestAborted, processToken);
        await _systemLoads.StartAsync(id, linked.Token);
        return NoContent();
    }

    [HttpGet("jobs/{id:guid}/system-loads")]
    public IActionResult SystemLoads(Guid id)
    {
        if (_state.Get(id) is null) return NotFound();
        if (_state.GetCurrentProcessToken(id).IsCancellationRequested)
            return Ok(new SystemLoadSnapshot(id, 0, null, null, DateTimeOffset.UtcNow, 0, "inactive"));
        return Ok(_systemLoads.GetLatest(id) ?? new SystemLoadSnapshot(id, 0, null, null, DateTimeOffset.UtcNow, 0, "initializing"));
    }

    [HttpGet("jobs/{id:guid}/logs")]
    public IActionResult Logs(Guid id, [FromQuery] RenderLogKind? kind = null,
        [FromQuery] int take = 2000)
    {
        if (_state.Get(id) is null) return NotFound();
        return Ok(_logs.Get(id, kind, take));
    }
}
