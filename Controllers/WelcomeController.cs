using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using BlenderRenderController.Models;
using BlenderRenderController.Services;
using Microsoft.AspNetCore.Mvc;

namespace BlenderRenderController.Controllers;

[ApiController]
[Route("Welcome")]
public sealed class WelcomeController : Controller
{
    private readonly IApplicationSettingsStore _settings;
    private readonly IRenderResultsStore _results;

    public WelcomeController(IApplicationSettingsStore settings, IRenderResultsStore results)
    {
        _settings = settings;
        _results = results;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var settings = await _settings.GetAsync(ct);
        var projects = await _results.GetAllAsync(ct);
        var savedPath = settings.LastBlenderExePath;
        return View(new WelcomePageViewModel
        {
            BlenderExecutablePath = savedPath,
            AssemblyVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "Unknown",
            Projects = projects.Select(x => x.Scene).ToArray()
        });
    }

    [HttpGet("data")]
    public async Task<IActionResult> GetData(CancellationToken ct)
    {
        return Ok(await GetWelcomePageModelAsync(ct));
    }

    private async Task<WelcomePageViewModel> GetWelcomePageModelAsync(CancellationToken ct)
    {
        var settings = await _settings.GetAsync(ct);
        var projects = await _results.GetAllAsync(ct);

        return new WelcomePageViewModel
        {
            BlenderExecutablePath = settings.LastBlenderExePath,
            AssemblyVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "Unknown",
            Projects = projects.Select(x => x.Scene).ToArray()
        };
    }

    [HttpPost("check-blender")]
    public async Task<IActionResult> CheckBlender([FromBody] CheckBlenderRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Path))
            return BadRequest(new { available = false, message = "Enter the full path to blender.exe." });

        string fullPath;
        try { fullPath = Path.GetFullPath(request.Path.Trim()); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return BadRequest(new { available = false, message = "The executable path is invalid." });
        }

        if (!System.IO.File.Exists(fullPath))
            return Ok(new { available = false, message = "File not found. Check the path and try again." });

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fullPath,
                    Arguments = "--version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(fullPath)!
                }
            };
            if (!process.Start()) return Ok(new { available = false, message = "Windows could not start this executable." });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return Ok(new { available = false, message = "Blender did not respond to --version within 8 seconds." });
            }
            var output = (await process.StandardOutput.ReadToEndAsync(ct)).Trim();
            if (string.IsNullOrWhiteSpace(output)) output = (await process.StandardError.ReadToEndAsync(ct)).Trim();
            if (process.ExitCode != 0)
                return Ok(new { available = false, message = $"Blender exited with code {process.ExitCode}. {output}" });

            await _settings.SaveLastBlenderExePathAsync(fullPath, ct);
            return Ok(new { available = true, path = fullPath, message = string.IsNullOrWhiteSpace(output) ? "Blender executable is available." : output });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return Ok(new { available = false, message = $"Could not run Blender: {ex.Message}" });
        }
    }
}

public sealed class CheckBlenderRequest
{
    public string Path { get; set; } = "";
}
