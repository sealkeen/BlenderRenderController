using BlenderRenderController.Abstractions;
using Microsoft.AspNetCore.Mvc;

namespace BlenderRenderController.Controllers;

[Route("RenderResults")]
public sealed class RenderResultsController : Controller
{
    private readonly IRenderResultsStore _results;
    public RenderResultsController(IRenderResultsStore results) => _results = results;

    [HttpGet("data")]
    public async Task<IActionResult> Data(
        [FromQuery] string? scene,
        [FromQuery] string? result,
        [FromQuery] int? page = null,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var scenes = await _results.GetAllAsync(ct);
        var selectedScene = scenes.FirstOrDefault(x => string.Equals(x.Scene, scene, StringComparison.OrdinalIgnoreCase))
            ?? scenes.FirstOrDefault();
        var orderedResults = selectedScene?.RenderResults.AsEnumerable().Reverse().ToArray() ?? [];
        var totalResults = orderedResults.Length;
        var allowedPageSizes = new[] { 10, 25, 50, 100 };
        if (!allowedPageSizes.Contains(pageSize)) pageSize = 25;

        var selectedResult = orderedResults.FirstOrDefault(x => string.Equals(x, result, StringComparison.OrdinalIgnoreCase));
        if (selectedResult is null && totalResults > 0) selectedResult = orderedResults[0];

        var totalPages = Math.Max(1, (int)Math.Ceiling(totalResults / (double)pageSize));
        if (!page.HasValue && !string.IsNullOrWhiteSpace(result))
        {
            var selectedIndex = Array.FindIndex(orderedResults, x => string.Equals(x, selectedResult, StringComparison.OrdinalIgnoreCase));
            if (selectedIndex >= 0) page = selectedIndex / pageSize + 1;
        }
        var currentPage = Math.Clamp(page ?? 1, 1, totalPages);
        var pagedResults = orderedResults.Skip((currentPage - 1) * pageSize).Take(pageSize).ToArray();

        return Ok(new
        {
            scenes = scenes.Select(x => new
            {
                scene = x.Scene,
                renderResults = x.RenderResults
            }).ToArray(),
            selectedScene = selectedScene?.Scene,
            selectedResult,
            pagedResults,
            page = currentPage,
            pageSize,
            totalPages,
            totalResults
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
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".m4v" => "video/x-m4v",
            _ => "application/octet-stream"
        };
        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }
}
