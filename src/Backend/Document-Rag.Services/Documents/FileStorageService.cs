using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Documents;

public interface IFileStorageService
{
    /// <summary>Saves the file content to disk and returns its stored path.</summary>
    Task<string> SaveAsync(byte[] content, string fileName, string hash, CancellationToken cancellationToken = default);

    /// <summary>Reads the raw content of a previously stored file.</summary>
    Task<byte[]> ReadAsync(string storedPath, CancellationToken cancellationToken = default);

    /// <summary>Deletes a previously stored file.</summary>
    void Delete(string storedPath);
}

public sealed class FileStorageService(IOptions<FileStorageOptions> options, ILogger<FileStorageService> logger) : IFileStorageService
{
    private readonly string uploadPath = options.Value.UploadPath;

    public async Task<string> SaveAsync(byte[] content, string fileName, string hash, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(uploadPath);
        var safeName = Sanitize(Path.GetFileName(fileName));
        var storedPath = Path.Combine(uploadPath, $"{hash}_{Guid.NewGuid():N}_{safeName}");

        await File.WriteAllBytesAsync(storedPath, content, cancellationToken);
        logger.LogInformation("Saved file {StoredPath}", storedPath);
        return storedPath;
    }

    public Task<byte[]> ReadAsync(string storedPath, CancellationToken cancellationToken = default) =>
        File.ReadAllBytesAsync(storedPath, cancellationToken);

    public void Delete(string storedPath)
    {
        try { File.Delete(storedPath); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        logger.LogInformation("Deleted file {StoredPath}", storedPath);
    }

    private static string Sanitize(string fileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string([.. fileName.Select(c => invalid.Contains(c) ? '_' : c)]);
    }
}
