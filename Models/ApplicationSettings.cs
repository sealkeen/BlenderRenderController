namespace BlenderRenderController.Models;

public sealed class ApplicationSettings
{
    public string LastBlenderExePath { get; set; } = "";
}

public sealed class ApplicationSettingsDocument
{
    public ApplicationSettings ApplicationSettings { get; set; } = new();
}
