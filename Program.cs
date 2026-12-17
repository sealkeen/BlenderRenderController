using BlenderRenderController.Extensions;
using BlenderRenderController.Services;

if (args.Contains("--gpu-probe", StringComparer.OrdinalIgnoreCase))
{
    Environment.ExitCode = GpuProbe.Run();
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddBlenderRenderController(builder.Configuration);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.MapControllers();
app.MapGet("/", context =>
{
    context.Response.Redirect("/Welcome");
    return Task.CompletedTask;
});
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Welcome}/{action=Index}/{id?}");

app.Run();
