using System.Text.Json.Serialization;

namespace BlenderRenderController.Models;

public sealed class RenderSceneResults
{
    [JsonPropertyName("Scene")]
    public string Scene { get; set; } = "";

    [JsonPropertyName("RenderResults")]
    public List<string> RenderResults { get; set; } = [];
}

public sealed class RenderResultsPageViewModel
{
    public required IReadOnlyList<RenderSceneResults> Scenes { get; init; }
    public required string? SelectedScene { get; init; }
    public required string? SelectedResult { get; init; }
    public required IReadOnlyList<string> PagedResults { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalPages { get; init; }
    public required int TotalResults { get; init; }
}

public sealed class RenderResultsDocument
{
    [JsonPropertyName("ArrayOfScenes")]
    public List<RenderSceneResults> ArrayOfScenes { get; set; } = [];
}
