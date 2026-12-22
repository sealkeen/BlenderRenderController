namespace BlenderRenderController.Abstractions
{
    public interface IRenderFoldersStore
    {
        Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAllAsync(CancellationToken cancellationToken = default);

        Task AddManyAsync(
            string folderPath,
            IEnumerable<string> resultPaths,
            CancellationToken cancellationToken = default);
    }
}
