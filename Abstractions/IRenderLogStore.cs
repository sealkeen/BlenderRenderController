namespace BlenderRenderController.Abstractions;

public enum RenderLogKind { Runner, Blender, Gpu }

public sealed record RenderLogEntry(
    DateTimeOffset Timestamp,
    Guid JobId,
    RenderLogKind Kind,
    string Message);

public interface IRenderLogStore
{
    void Add(Guid jobId, RenderLogKind kind, string message);
    IReadOnlyList<RenderLogEntry> Get(Guid jobId, RenderLogKind? kind = null, int take = 2000);
}
