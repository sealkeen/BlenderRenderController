using BlenderRenderController.Models;

namespace BlenderRenderController.Abstractions;

public interface IApplicationSettingsStore
{
    Task<ApplicationSettings> GetAsync(CancellationToken cancellationToken = default);
    Task SaveLastBlenderExePathAsync(string path, CancellationToken cancellationToken = default);
}
