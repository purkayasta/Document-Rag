using System.Security.Cryptography;

namespace Document_Rag.Services.Services.Helpers;

public static class FileHasher
{
    public static string ComputeSha256(Stream stream)
    {
        stream.Position = 0;
        var hash = SHA256.HashData(stream);
        stream.Position = 0;
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
