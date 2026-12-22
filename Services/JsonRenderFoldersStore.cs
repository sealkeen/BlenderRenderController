using System.Text.Json;
using BlenderRenderController.Abstractions;

namespace BlenderRenderController.Services;

public sealed class JsonRenderFoldersStore : IRenderFoldersStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public JsonRenderFoldersStore()
    {
        _filePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AspNetCoreRenderController",
            "render-folder.json");
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_filePath))
                return new Dictionary<string, IReadOnlyList<string>>();

            await using FileStream input = File.OpenRead(_filePath);
            Dictionary<string, List<string>> data =
                await JsonSerializer.DeserializeAsync<Dictionary<string, List<string>>>(input, JsonOptions, cancellationToken) ?? [];

            return data.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<string>)pair.Value.ToArray(),
                PathComparer);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddManyAsync(
        string folderPath,
        IEnumerable<string> resultPaths,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentNullException.ThrowIfNull(resultPaths);

        string fullFolderPath = Path.GetFullPath(folderPath);
        string[] paths = resultPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .ToArray();

        if (paths.Length == 0)
            return;

        await _lock.WaitAsync(cancellationToken);

        try
        {
            Dictionary<string, List<string>> data = [];

            if (File.Exists(_filePath))
            {
                await using FileStream input = File.OpenRead(_filePath);

                data = await JsonSerializer.DeserializeAsync<Dictionary<string, List<string>>>(
                    input,
                    JsonOptions,
                    cancellationToken) ?? [];
            }

            string? existingKey = data.Keys.FirstOrDefault(
                key => PathComparer.Equals(key, fullFolderPath));

            string key = existingKey ?? fullFolderPath;

            if (!data.TryGetValue(key, out List<string>? storedPaths))
            {
                storedPaths = [];
                data[key] = storedPaths;
            }

            foreach (string path in paths)
            {
                if (!storedPaths.Contains(path, PathComparer))
                    storedPaths.Add(path);
            }

            string? directory = Path.GetDirectoryName(_filePath);

            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temporaryPath = _filePath + ".tmp";

            await using (FileStream output = new(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None))
            {
                await JsonSerializer.SerializeAsync(
                    output,
                    data,
                    JsonOptions,
                    cancellationToken);
            }

            File.Move(temporaryPath, _filePath, true);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
}