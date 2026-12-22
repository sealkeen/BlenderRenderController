using BlenderRenderController.Models;

namespace BlenderRenderController.Abstractions;

public interface IRenderResultsStore
{
    Task AddAsync(string scenePath, string resultPath, CancellationToken cancellationToken = default);
    Task AddManyAsync(string scenePath, IEnumerable<string> resultPaths, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RenderSceneResults>> GetAllAsync(CancellationToken cancellationToken = default);
    bool Contains(string sceneKey, string resultPath);
}
