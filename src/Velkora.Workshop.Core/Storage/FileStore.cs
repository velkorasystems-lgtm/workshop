using System.Text.RegularExpressions;

namespace Velkora.Workshop.Core.Storage;

/// <summary>Where job documents are kept. One instance per garage; keys never leave that garage's folder or bucket prefix.</summary>
public interface IFileStore
{
    Task PutAsync(string key, Stream content, CancellationToken ct = default);
    Task<Stream?> OpenAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
}

/// <summary>Files on the server's disk, under Root/garage-slug/. Used in development and on a single server.</summary>
public sealed class LocalFileStore : IFileStore
{
    private static readonly Regex SafeKey = new("^[a-z0-9][a-z0-9/._-]{0,190}$");
    private readonly string _root;

    public LocalFileStore(string root, string tenantSlug)
    {
        if (!Regex.IsMatch(tenantSlug, "^[a-z][a-z0-9]{1,30}$")) throw new ArgumentException("Bad garage slug.");
        _root = Path.GetFullPath(Path.Combine(root, tenantSlug));
        Directory.CreateDirectory(_root);
    }

    private string PathFor(string key)
    {
        if (!SafeKey.IsMatch(key) || key.Contains("..")) throw new ArgumentException("Bad file key.");
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new ArgumentException("Bad file key.");
        return full;
    }

    public async Task PutAsync(string key, Stream content, CancellationToken ct = default)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        await using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            await content.CopyToAsync(f, ct);
        File.Move(temp, path, overwrite: false);
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken ct = default)
    {
        var path = PathFor(key);
        return Task.FromResult<Stream?>(File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true) : null);
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = PathFor(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
}

public static class FileSniffer
{
    /// <summary>Works out the real type from the first bytes. The file name and browser's claim are not trusted.</summary>
    public static string? ContentType(ReadOnlySpan<byte> head) => head switch
    {
        [0x25, 0x50, 0x44, 0x46, ..] => "application/pdf",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => null,
    };

    public static string Extension(string contentType) => contentType switch
    {
        "application/pdf" => ".pdf", "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => ".bin",
    };
}
