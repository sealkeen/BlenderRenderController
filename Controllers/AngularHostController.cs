using Microsoft.AspNetCore.Mvc;

namespace BlenderRenderController.Controllers;

[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AngularHostController : Controller
{
    private IActionResult AppShell() => View("~/Views/Welcome/Index.cshtml");

    [HttpGet("/Render")]
    public IActionResult Render() => AppShell();

    [HttpGet("/RenderResults")]
    public IActionResult RenderResults() => AppShell();
}
