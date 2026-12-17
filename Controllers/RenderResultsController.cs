using BlenderRenderController.Models;
using BlenderRenderController.Services;
using Microsoft.AspNetCore.Mvc;

namespace BlenderRenderController.Controllers;

[Route("RenderResults")]
public sealed class RenderResultsController : Controller
{
    private readonly IRenderResultsStore _results;
    public RenderResultsController(IRenderResultsStore results) => _results = results;

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] string? scene, [FromQuery] string? result, CancellationToken ct)
    {
        var scenes = await _results.GetAllAsync(ct);
        var selectedScene = scenes.FirstOrDefault(x => string.Equals(x.Scene, scene, StringComparison.OrdinalIgnoreCase))
            ?? scenes.FirstOrDefault();
        var selectedResult = selectedScene?.RenderResults.FirstOrDefault(x =>
            string.Equals(x, result, StringComparison.OrdinalIgnoreCase))
            ?? selectedScene?.RenderResults.LastOrDefault();
        return View("~/Views/Render/RenderResults.cshtml", new RenderResultsPageViewModel
        {
            Scenes = scenes,
            SelectedScene = selectedScene?.Scene,
            SelectedResult = selectedResult
        });
    }

    [HttpGet("media")]
    public async Task<IActionResult> Media([FromQuery] string scene, [FromQuery] string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scene) || string.IsNullOrWhiteSpace(path)) return BadRequest();
        var scenes = await _results.GetAllAsync(ct);
        var selected = scenes.FirstOrDefault(x => string.Equals(x.Scene, scene, StringComparison.OrdinalIgnoreCase));
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return BadRequest(); }
        if (selected is null || !selected.RenderResults.Any(x => string.Equals(Path.GetFullPath(x), fullPath, StringComparison.OrdinalIgnoreCase)))
            return NotFound();
        if (!System.IO.File.Exists(fullPath)) return NotFound();

        var extension = Path.GetExtension(fullPath).ToLowerInvariant();
        var contentType = extension switch
        {
            ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp",
            ".gif" => "image/gif", ".bmp" => "image/bmp", ".mp4" => "video/mp4",
            ".webm" => "video/webm", ".mov" => "video/quicktime", ".m4v" => "video/x-m4v",
            _ => "application/octet-stream"
        };
        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }
}
