using BlenderRenderController.Controllers;
using BlenderRenderController.Models;
using BlenderRenderController.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BlenderRenderController.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Blender render MVC controller, background worker, queues,
    /// process state, history, logging, GPU recovery and system-load services.
    /// Call from the host application's IServiceCollection.
    /// </summary>
    public static IServiceCollection AddBlenderRenderController(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddControllersWithViews()
            .AddApplicationPart(typeof(RenderController).Assembly);

        services.Configure<RenderOptions>(configuration.GetSection("BlenderRender"));
        services.AddSingleton<IRenderLogStore, InMemoryRenderLogStore>();
        services.AddSingleton<IRenderRunHistoryStore, JsonRenderRunHistoryStore>();
        services.AddSingleton<IRenderResultsStore, JsonRenderResultsStore>();
        services.AddSingleton<IRenderJobQueue, RenderJobQueue>();
        services.AddSingleton<IRenderJobState, RenderJobState>();
        services.AddSingleton<IGpuRecoveryService, WindowsGpuRecoveryService>();
        services.AddSingleton<ISystemLoadsRecordingService, SystemLoadsRecordingService>();
        services.AddSingleton<BlenderProcessRunner>();
        services.AddHostedService<RenderWorker>();
        return services;
    }
}
