using BlenderRenderController.Models;
using BlenderRenderController.Services;
using Microsoft.AspNetCore.Mvc;

namespace BlenderRenderController.Controllers;

[ApiController]
[Route("BlendExplorer")]
public sealed class BlendExplorerController : ControllerBase
{
    private readonly BlendExplorerService _explorer;
    public BlendExplorerController(BlendExplorerService explorer) => _explorer = explorer;

    [HttpGet("roots")]
    public IActionResult Roots() => Ok(_explorer.GetRoots());

    [HttpGet("browse")]
    public IActionResult Browse([FromQuery] string path)
    {
        try { return Ok(_explorer.Browse(path)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message }); }
        catch (DirectoryNotFoundException) { return NotFound(new { message = "Directory not found." }); }
        catch (IOException ex) { return StatusCode(StatusCodes.Status400BadRequest, new { message = ex.Message }); }
    }

    [HttpPost("import")]
    public async Task<IActionResult> Import([FromBody] BlendExplorerImportRequest request, CancellationToken ct)
    {
        if (request is null || !ModelState.IsValid || string.IsNullOrWhiteSpace(request.BlendFilePath))
            return BadRequest(new { message = "A .blend file path is required." });
        try { return Ok(await _explorer.ImportRenderOutputsAsync(request.BlendFilePath, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message }); }
        catch (FileNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (DirectoryNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (TimeoutException ex) { return StatusCode(StatusCodes.Status504GatewayTimeout, new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        catch (System.ComponentModel.Win32Exception ex) { return BadRequest(new { message = $"Unable to launch Blender: {ex.Message}" }); }
        catch (IOException ex) { return StatusCode(StatusCodes.Status500InternalServerError, new { message = ex.Message }); }
    }

    [HttpGet("browse-folder")]
    public IActionResult BrowseFolder([FromQuery] string path)
    {
        try
        {
            return Ok(_explorer.BrowseFolder(path));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
        catch (DirectoryNotFoundException)
        {
            return NotFound(new { message = "Directory not found." });
        }
        catch (IOException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("import-folder")]
    public async Task<IActionResult> ImportFolder(
        [FromBody] FolderExplorerImportRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.FolderFilePath))
            return BadRequest(new { message = "A render output folder path is required." });

        try
        {
            return Ok(await _explorer.ImportRenderFolderOutputsAsync(
                request.FolderFilePath,
                cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
        catch (DirectoryNotFoundException)
        {
            return NotFound(new { message = "Directory not found." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (IOException ex)
        {
            return StatusCode(500, new { message = ex.Message });
        }
    }
}
