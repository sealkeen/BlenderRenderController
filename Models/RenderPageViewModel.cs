namespace BlenderRenderController.Models;

public sealed class RenderPageViewModel
{
    public required RenderOptions Options { get; init; }
    public required IReadOnlyList<RenderRunPreset> RunHistory { get; init; }
    public required IReadOnlyList<RenderJob> RunningJobs { get; init; }
}
