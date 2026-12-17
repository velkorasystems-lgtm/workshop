// Workshop Desk office PC copy.
// Downloads every new job document into a folder per job, checks each file's SHA-256, then confirms to the server.
// Run it every 15 minutes with Windows Task Scheduler, or once with --loop to keep it running.
// Settings come from backup-agent.json next to the program:
//   { "server": "https://greenauto.velkora.lk", "key": "vwb_...", "folder": "D:\\Garage documents" }
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

var configPath = Path.Combine(AppContext.BaseDirectory, "backup-agent.json");
if (!File.Exists(configPath))
{
    Console.Error.WriteLine($"Settings file not found: {configPath}");
    return 2;
}
var config = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(configPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
if (config is null || string.IsNullOrWhiteSpace(config.Server) || string.IsNullOrWhiteSpace(config.Key) || string.IsNullOrWhiteSpace(config.Folder))
{
    Console.Error.WriteLine("backup-agent.json needs server, key and folder.");
    return 2;
}
if (!config.Server.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !config.Server.Contains(".localhost"))
{
    Console.Error.WriteLine("The server address must start with https://");
    return 2;
}
Directory.CreateDirectory(config.Folder);
var log = new Log(Path.Combine(config.Folder, "backup-agent.log"));

using var http = new HttpClient { BaseAddress = new Uri(config.Server.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(5) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", config.Key);
http.DefaultRequestHeaders.Add("X-Velkora-Request", "1");

var loop = args.Contains("--loop");
do
{
    try { await RunOnce(); }
    catch (Exception ex) { log.Write($"Error: {ex.Message}"); }
    if (loop) await Task.Delay(TimeSpan.FromMinutes(15));
} while (loop);
return 0;

async Task RunOnce()
{
    var copied = 0;
    for (var round = 0; round < 20; round++)
    {
        var pending = await http.GetFromJsonAsync<List<PendingFile>>("api/backup-agent/pending?limit=50") ?? [];
        if (pending.Count == 0) break;
        var progress = 0;
        foreach (var f in pending)
        {
            var folder = Path.Combine(config.Folder, f.Folder);
            var target = Path.Combine(folder, f.FileName);
            if (!Path.GetFullPath(target).StartsWith(Path.GetFullPath(config.Folder), StringComparison.OrdinalIgnoreCase))
            {
                log.Write($"Skipped unsafe name for document {f.Id}");
                continue;
            }
            Directory.CreateDirectory(folder);
            if (!File.Exists(target) || Hash(target) != f.Sha256)
            {
                var part = target + ".part";
                using (var resp = await http.GetAsync($"api/backup-agent/files/{f.Id}", HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var outFile = File.Create(part);
                    await resp.Content.CopyToAsync(outFile);
                }
                if (Hash(part) != f.Sha256)
                {
                    File.Delete(part);
                    log.Write($"Document {f.Id} did not match after download. It will be tried again.");
                    continue;
                }
                File.Move(part, target, overwrite: true);
            }
            var confirm = await http.PostAsJsonAsync("api/backup-agent/confirm", new { id = f.Id, sha256 = f.Sha256 });
            if (confirm.IsSuccessStatusCode) { copied++; progress++; }
            else log.Write($"Server did not accept document {f.Id}: {(int)confirm.StatusCode}");
        }
        if (progress == 0) break;
    }
    log.Write(copied == 0 ? "Nothing new to copy." : $"Copied {copied} files.");
}

static string Hash(string path)
{
    using var s = File.OpenRead(path);
    return Convert.ToHexStringLower(SHA256.HashData(s));
}

sealed record AgentConfig(string Server, string Key, string Folder);
sealed record PendingFile(long Id, string Folder, string FileName, string Sha256, long SizeBytes);

sealed class Log(string path)
{
    public void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}";
        Console.WriteLine(line);
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000)
                File.WriteAllLines(path, File.ReadLines(path).TakeLast(2000));
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (IOException) { }
    }
}
