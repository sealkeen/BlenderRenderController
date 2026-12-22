using BlenderRenderController.Abstractions;
using BlenderRenderController.Controllers;
using BlenderRenderController.Models;
using BlenderRenderController.Services;

namespace BlenderRenderController.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Angular host/API controllers, background
    /// worker, queues, process state, JSON stores, logging and GPU/system-load services.
    /// Static files cannot be registered in IServiceCollection: the host must call
    /// app.UseStaticFiles(). The project copies wwwroot assets to build and publish
    /// outputs so they are available to both standalone and referenced hosts.
    /// </summary>
    public static IServiceCollection AddBlenderRenderController(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddControllersWithViews()
            .AddApplicationPart(typeof(RenderController).Assembly);

        // Static assets are served by the host: call app.UseStaticFiles() after Build().
        // The project file copies wwwroot/css/render-site.css and the generated
        // wwwroot/angular application assets into build/publish output.


        services.Configure<RenderOptions>(configuration.GetSection("BlenderRender"));
        services.AddSingleton<IRenderLogStore, InMemoryRenderLogStore>();
        services.AddSingleton<IRenderRunHistoryStore, JsonRenderRunHistoryStore>();
        services.AddSingleton<IRenderResultsStore, JsonRenderResultsStore>();
        services.AddSingleton<IRenderFoldersStore, JsonRenderFoldersStore>();
        services.AddSingleton<BlendExplorerService>();
        services.AddSingleton<IApplicationSettingsStore, JsonApplicationSettingsStore>();
        services.AddSingleton<IRenderJobQueue, RenderJobQueue>();
        services.AddSingleton<IRenderJobState, RenderJobState>();
        services.AddSingleton<IGpuRecoveryService, WindowsGpuRecoveryService>();
        services.AddSingleton<ISystemLoadsRecordingService, SystemLoadsRecordingService>();
        services.AddSingleton<BlenderProcessRunner>();
        services.AddHostedService<RenderWorker>();
        return services;
    }
}
