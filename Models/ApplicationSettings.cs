namespace BlenderRenderController.Models;

public sealed class ApplicationSettings
{
    public string LastBlenderExePath { get; set; } = "";
}

public sealed class ApplicationSettingsDocument
{
    public ApplicationSettings ApplicationSettings { get; set; } = new();
}

public sealed class WelcomePageViewModel
{
    public string BlenderExecutablePath { get; set; } = "";
    public string AssemblyVersion { get; set; } = "";
    public required IReadOnlyList<string> Projects { get; init; }
}
