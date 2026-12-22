using System.Text.Json.Serialization;

namespace BlenderRenderController.Models;

public sealed class RenderSceneResults
{
    [JsonPropertyName("Scene")]
    public string Scene { get; set; } = "";

    [JsonPropertyName("RenderResults")]
    public List<string> RenderResults { get; set; } = [];
}

public sealed class RenderResultsDocument
{
    [JsonPropertyName("ArrayOfScenes")]
    public List<RenderSceneResults> ArrayOfScenes { get; set; } = [];
}
