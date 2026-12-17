using System.Text.Json.Serialization;

namespace BlenderRenderController.Models;

/// <summary>One remembered render configuration, keyed by its scene file.</summary>
public sealed class RenderRunPreset
{
    [JsonPropertyName("BlenderExecutable")]
    public string BlenderExecutable { get; set; } = "";

    [JsonPropertyName("Scene")]
    public string Scene { get; set; } = "";

    [JsonPropertyName("OutputPattern")]
    public string OutputPattern { get; set; } = "";

    [JsonPropertyName("startFrames")]
    public List<int> StartFrames { get; set; } = [];

    [JsonPropertyName("endFrames")]
    public List<int> EndFrames { get; set; } = [];

    [JsonPropertyName("samples")]
    public List<int> Samples { get; set; } = [];
}
