using BlenderRenderController.Abstractions;
using Microsoft.AspNetCore.Mvc;

namespace BlenderRenderController.Controllers;

[Route("RenderResults")]
public sealed class RenderResultsController : Controller
{
    private readonly IRenderResultsStore _results;
    private readonly IRenderFoldersStore _folders;
    public RenderResultsController(IRenderResultsStore results, IRenderFoldersStore folders)
    {
        _results = results;
        _folders = folders;
    }

    [HttpGet("folders")]
    public async Task<IActionResult> Folders(CancellationToken ct)
    {
        var folders = await _folders.GetAllAsync(ct);
        return Ok(folders.Select(x => new { folder = x.Key, renderResults = x.Value }).ToArray());
    }

    [HttpGet("folder-media")]
    public async Task<IActionResult> FolderMedia([FromQuery] string folder, [FromQuery] string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(path)) return BadRequest();
        var folders = await _folders.GetAllAsync(ct);
        var selected = folders.FirstOrDefault(x => string.Equals(x.Key, folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return BadRequest(); }
        if (selected.Value is null || !selected.Value.Any(x => string.Equals(Path.GetFullPath(x), fullPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
            return NotFound();
        if (!System.IO.File.Exists(fullPath)) return NotFound();
        var extension = Path.GetExtension(fullPath).ToLowerInvariant();
        var contentType = extension switch
        {
            ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp",
            ".gif" => "image/gif", ".bmp" => "image/bmp", ".mp4" => "video/mp4",
            ".webm" => "video/webm", ".mov" => "video/quicktime", ".m4v" => "video/x-m4v",
            ".exr" => "image/x-exr", ".tif" or ".tiff" => "image/tiff",
            _ => "application/octet-stream"
        };
        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }

    [HttpGet("data")]
    public async Task<IActionResult> Data(
        [FromQuery] string? scene,
        [FromQuery] string? result,
        [FromQuery] int? page = null,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? source = null,
        [FromQuery] string? folder = null,
        CancellationToken ct = default)
    {
        if (string.Equals(source, "folder", StringComparison.OrdinalIgnoreCase))
        {
            var folders = await _folders.GetAllAsync(ct);
            var selectedFolder = folders.FirstOrDefault(x => string.Equals(x.Key, folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            var orderedFolderResults = selectedFolder.Value?.Reverse().ToArray() ?? [];
            var folderTotal = orderedFolderResults.Length;
            var folderSizes = new[] { 10, 25, 50, 100 };
            if (!folderSizes.Contains(pageSize)) pageSize = 25;
            var folderSelectedResult = orderedFolderResults.FirstOrDefault(x => string.Equals(x, result, StringComparison.OrdinalIgnoreCase));
            if (folderSelectedResult is null && folderTotal > 0) folderSelectedResult = orderedFolderResults[0];
            var folderPages = Math.Max(1, (int)Math.Ceiling(folderTotal / (double)pageSize));
            if (!page.HasValue && !string.IsNullOrWhiteSpace(result))
            {
                var index = Array.FindIndex(orderedFolderResults, x => string.Equals(x, folderSelectedResult, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) page = index / pageSize + 1;
            }
            var current = Math.Clamp(page ?? 1, 1, folderPages);
            return Ok(new
            {
                scenes = Array.Empty<object>(),
                selectedScene = (string?)null,
                selectedFolder = selectedFolder.Key,
                selectedResult = folderSelectedResult,
                pagedResults = orderedFolderResults.Skip((current - 1) * pageSize).Take(pageSize).ToArray(),
                page = current, pageSize, totalPages = folderPages, totalResults = folderTotal
            });
        }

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
    public async Task<IActionResult> Media(
    [FromQuery] string? scene,
    [FromQuery] string path,
    [FromQuery] string? source,
    [FromQuery] string? folder,
    CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path))
            return BadRequest();

        string fullPath;

        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return BadRequest();
        }

        bool isFolderSource = string.Equals(
            source,
            "folder",
            StringComparison.OrdinalIgnoreCase);

        if (isFolderSource)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return BadRequest();

            var folders = await _folders.GetAllAsync(ct);

            var selectedFolder = folders.FirstOrDefault(x =>
                string.Equals(  
                    x.Key,
                    folder,
                    OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal));

            if (selectedFolder.Value is null ||
                !selectedFolder.Value.Any(x =>
                {
                    try
                    {
                        return string.Equals(
                            Path.GetFullPath(x),
                            fullPath,
                            OperatingSystem.IsWindows()
                                ? StringComparison.OrdinalIgnoreCase
                                : StringComparison.Ordinal);
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        return false;
                    }
                }))
            {
                return NotFound();
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(scene))
                return BadRequest();

            var scenes = await _results.GetAllAsync(ct);

            var selectedScene = scenes.FirstOrDefault(x =>
                string.Equals(
                    x.Scene,
                    scene,
                    StringComparison.OrdinalIgnoreCase));

            if (selectedScene is null ||
                !selectedScene.RenderResults.Any(x =>
                {
                    try
                    {
                        return string.Equals(
                            Path.GetFullPath(x),
                            fullPath,
                            OperatingSystem.IsWindows()
                                ? StringComparison.OrdinalIgnoreCase
                                : StringComparison.Ordinal);
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        return false;
                    }
                }))
            {
                return NotFound();
            }
        }

        if (!System.IO.File.Exists(fullPath))
            return NotFound();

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
            ".exr" => "image/x-exr",
            ".tif" or ".tiff" => "image/tiff",
            _ => "application/octet-stream"
        };

        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }
}
