using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services
{
    public sealed partial class BlendExplorerService
    {
        private readonly IRenderFoldersStore _renderFolders;

        public FolderExplorerListing BrowseFolder(string requestedPath)
        {
            string path = ValidateBrowseDirectoryPath(requestedPath);
            List<BlendExplorerEntry> directories = [];

            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
            {
                try
                {
                    FileAttributes attributes = File.GetAttributes(entry);
                    string name = Path.GetFileName(entry);

                    if (string.IsNullOrEmpty(name) ||
                        name.StartsWith(".", StringComparison.Ordinal) ||
                        (attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
                        continue;

                    if ((attributes & FileAttributes.Directory) != 0 && !IsSystemPath(entry))
                        directories.Add(new BlendExplorerEntry(name, entry, "directory"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
            }

            directories.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));

            string? parent = Path.GetDirectoryName(path);

            if (string.IsNullOrEmpty(parent) ||
                PathComparer.Equals(parent, path) ||
                !IsWithinExplorerRoot(parent))
                parent = null;

            return new FolderExplorerListing(path, parent, directories);
        }

        public async Task<BlendExplorerImportResult> ImportRenderFolderOutputsAsync(
            string folderPath,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string directory = ValidateBrowseDirectoryPath(folderPath);
            directory = ValidateRenderOutputDirectoryPath(directory);

            string[] candidates = Directory
                .EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .Where(IsEligibleRenderFile)
                .OrderBy(path => path, PathComparer)
                .ToArray();

            if (candidates.Length == 0)
                throw new InvalidOperationException(
                    "The selected folder does not contain any supported render output files.");

            await _renderFolders.AddManyAsync(directory, candidates, cancellationToken);

            return new BlendExplorerImportResult(
                directory,
                directory,
                candidates.Length,
                candidates);
        }
    }
}
