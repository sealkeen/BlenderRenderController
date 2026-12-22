namespace BlenderRenderController.Abstractions;

public sealed record GpuRecoveryResult(bool ProbeTimedOut, bool ProbeSucceeded,
    bool RestartAttempted, bool RestartSucceeded, string Message);

public interface IGpuRecoveryService
{
    Task<bool> IsDriverResponsiveAsync(Guid jobId, CancellationToken ct);
    Task<GpuRecoveryResult> TryRecoverAsync(Guid jobId, CancellationToken ct);
}
