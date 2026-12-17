using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

public interface IApplicationSettingsStore
{
    Task<ApplicationSettings> GetAsync(CancellationToken cancellationToken = default);
    Task SaveLastBlenderExePathAsync(string path, CancellationToken cancellationToken = default);
}
