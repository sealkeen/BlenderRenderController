namespace BlenderRenderController.Models;

public enum RenderJobStatus { Queued, Running, Completed, Failed, Cancelled }

public sealed class RenderJob
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public RenderOptions Parameters { get; init; } = new();
    public RenderJobStatus Status { get; set; } = RenderJobStatus.Queued;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int CurrentChunk { get; set; }
    public int TotalChunks { get; set; }
    public int? LastFrameSeen { get; set; }
    public string? Error { get; set; }
}
