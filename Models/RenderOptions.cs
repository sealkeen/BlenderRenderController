namespace BlenderRenderController.Models;

public sealed class RenderOptions
{
    public string BlenderExe { get; set; } = "";
    public string ScenePath { get; set; } = "";
    public string OutputPattern { get; set; } = "";
    public string OutputExtension { get; set; } = ".png";
    public int FramePadding { get; set; } = 4;
    public int FrameStart { get; set; } = 1;
    public int FrameEnd { get; set; } = 1;
    public int ChunkSize { get; set; } = 64;
    public int MaxSamples { get; set; } = 256;
    public string RenderEngine { get; set; } = "BLENDER_EEVEE";
    public string ImageFormat { get; set; } = "PNG";
    public int MaxRetries { get; set; } = 3;
    public int RetryDelaySeconds { get; set; } = 10;
    public string GpuBackend { get; set; } = "vulkan";
    public bool Overwrite { get; set; }
    public int GpuProbeTimeoutSeconds { get; set; } = 12;
    public int GpuRestartWaitSeconds { get; set; } = 3;
    public int GpuRecoveryVerifySeconds { get; set; } = 15;
    public string LogFile { get; set; } = "render_log.txt";
    public int MaxInMemoryLogEntries { get; set; } = 10000;

    public RenderOptions Copy() => (RenderOptions)MemberwiseClone();
}
