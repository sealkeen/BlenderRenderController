using System.ComponentModel.DataAnnotations;

namespace BlenderRenderController.Models;

public sealed class RenderRequest
{
    [Required] public string BlenderExe { get; set; } = "";
    [Required] public string ScenePath { get; set; } = "";
    [Required] public string OutputPattern { get; set; } = "";
    public string OutputExtension { get; set; } = ".png";
    [Range(1, 8)] public int FramePadding { get; set; } = 4;
    [Range(0, 1000000)] public int FrameStart { get; set; } = 1;
    [Range(0, 1000000)] public int FrameEnd { get; set; } = 1;
    [Range(1, 10000)] public int ChunkSize { get; set; } = 64;
    [Range(1, 1000000)] public int MaxSamples { get; set; } = 256;
    [RegularExpression("BLENDER_EEVEE|BLENDER_EEVEE_NEXT|CYCLES")]
    public string RenderEngine { get; set; } = "BLENDER_EEVEE";
    [RegularExpression("PNG|JPEG|OPEN_EXR|TIFF")]
    public string ImageFormat { get; set; } = "PNG";
    [Range(1, 20)] public int MaxRetries { get; set; } = 3;
    [Range(0, 3600)] public int RetryDelaySeconds { get; set; } = 10;
    [RegularExpression("vulkan|opengl")]
    public string GpuBackend { get; set; } = "vulkan";
    public bool Overwrite { get; set; }
}
