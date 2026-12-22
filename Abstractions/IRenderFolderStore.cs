namespace BlenderRenderController.Abstractions
{
    public interface IRenderFoldersStore
    {
        Task AddManyAsync(
            string folderPath,
            IEnumerable<string> resultPaths,
            CancellationToken cancellationToken = default);
    }
}
