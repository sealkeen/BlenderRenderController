namespace BlenderRenderController.Models;

public sealed record BlendExplorerEntry(string Name, string Path, string Kind);
public sealed record BlendExplorerListing(string CurrentPath, string? ParentPath, IReadOnlyList<BlendExplorerEntry> Directories, IReadOnlyList<BlendExplorerEntry> BlendFiles);
public sealed record FolderExplorerListing(string CurrentPath, string? ParentPath, IReadOnlyList<BlendExplorerEntry> Directories);

public sealed record BlendExplorerRoot(string Name, string Path);
public sealed class BlendExplorerImportRequest
{
    public string BlendFilePath { get; set; } = "";
}

public sealed class FolderExplorerImportRequest
{
    public string FolderFilePath { get; set; } = "";
}

public sealed record BlendExplorerImportResult(string Scene, string OutputDirectory, int ImportedCount, IReadOnlyList<string> Files);
