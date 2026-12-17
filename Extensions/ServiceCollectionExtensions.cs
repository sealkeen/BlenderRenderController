using BlenderRenderController.Controllers;
using BlenderRenderController.Models;
using BlenderRenderController.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BlenderRenderController.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Welcome, Render and Render Results MVC controllers, background
    /// worker, queues, process state, JSON stores, logging and GPU/system-load services.
    /// Static files cannot be registered in IServiceCollection: the host must call
    /// app.UseStaticFiles() and publish/copy this assembly's wwwroot content to its web root.
    /// </summary>
    public static IServiceCollection AddBlenderRenderController(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddControllersWithViews()
            .AddApplicationPart(typeof(RenderController).Assembly);

        // Static assets are served by the host: call app.UseStaticFiles() after Build().
        // The wwwroot/css/render-site.css bundle (including Blend Explorer styles),
        // wwwroot/js/render-site.js and wwwroot/js/blend-explorer.js are content assets
        // of this assembly; external hosts should copy/publish this wwwroot folder.
        // For a referenced Razor Class Library, move wwwroot into that RCL and use its static web assets.


        services.Configure<RenderOptions>(configuration.GetSection("BlenderRender"));
        services.AddSingleton<IRenderLogStore, InMemoryRenderLogStore>();
        services.AddSingleton<IRenderRunHistoryStore, JsonRenderRunHistoryStore>();
        services.AddSingleton<IRenderResultsStore, JsonRenderResultsStore>();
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
