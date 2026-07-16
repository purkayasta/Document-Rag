using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public interface IFileStorageService
{
    Task<string> SaveAsync(byte[] content, string fileName, string hash);
    Task<byte[]> ReadAsync(string storedPath);
    void Delete(string storedPath);
}

public class FileStorageService(IOptions<FileStorageOptions> options, ILogger<FileStorageService> logger) : IFileStorageService
{
    private readonly string uploadPath = options.Value.UploadPath;

    public async Task<string> SaveAsync(byte[] content, string fileName, string hash)
    {
        Directory.CreateDirectory(uploadPath);
        var safeName = Sanitize(Path.GetFileName(fileName));
        var storedPath = Path.Combine(uploadPath, $"{hash}_{safeName}");

        await File.WriteAllBytesAsync(storedPath, content);
        logger.LogInformation("Saved file {StoredPath}", storedPath);
        return storedPath;
    }

    public Task<byte[]> ReadAsync(string storedPath) => File.ReadAllBytesAsync(storedPath);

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
        return new string(fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
