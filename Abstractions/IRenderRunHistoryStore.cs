using BlenderRenderController.Models;

namespace BlenderRenderController.Abstractions;

public interface IRenderRunHistoryStore
{
    Task<IReadOnlyList<RenderRunPreset>> GetAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RenderRunPreset>> UpsertSceneAsync(RenderRunPreset preset, CancellationToken cancellationToken = default);
}
