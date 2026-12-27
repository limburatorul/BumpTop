using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeskLabs;

/// <summary>
/// Updates from the public repository's latest GitHub release, as Display Labs has them:
///
///   • the release must carry DeskLabs-v&lt;version&gt;-setup.exe, with the size and SHA-256 GitHub publishes for it;
///   • the installer is only downloaded from that repository's release downloads, and only run when its size and SHA-256
///     are the published ones, checked again right before it runs. Setup asks for elevation itself, closes the room and
///     opens the new one; a "no" to Windows' question leaves this version running as it was;
///   • a check that fails (offline, GitHub busy, an odd answer) throws, so it is never mistaken for "nothing newer".
/// </summary>
static class Updater
{
    const string Repo = "limburatorul/desk-labs";
    const string Downloads = $"https://github.com/{Repo}/releases/download/";
    public const string Page = "https://protagonistlabs.app/desklabs/";

    public record Release(Version Version, string Url, string Name, long Size, string Sha256);

    public static Version Current => typeof(Updater).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);

    /// <summary>A copy installed by its setup. A build run from source is not replaced.</summary>
    public static readonly bool Installed = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    // No client-wide timeout: it would cover the body too and cut a slow download short. Each call brings its own.
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    static readonly string Folder = Path.Combine(Path.GetTempPath(), "ProtagonistLabs", "DeskLabs");
    static readonly SemaphoreSlim Gate = new(1, 1);     // one download at a time

    static Updater()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"DeskLabs/{Current}");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>True for what a failed check, download or start throws (as opposed to a bug).</summary>
    public static bool Failed(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception;

    /// <summary>The latest release when it is newer than what is running, else null.</summary>
    public static async Task<Release?> Check()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var answer = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", limit.Token);
        answer.EnsureSuccessStatusCode();
        var latest = Parse(await answer.Content.ReadAsStringAsync(limit.Token));
        return latest.Version > Current ? latest : null;
    }

    /// <summary>Reads GitHub's answer. A release without an installer that can be trusted is a failed check.</summary>
    public static Release Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var version)) throw new JsonException($"tag \"{tag}\" is not a version");
        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            if (!Regex.IsMatch(name, @"^DeskLabs-v[0-9.]+-setup\.exe\z")) continue;
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (url != $"{Downloads}{Uri.EscapeDataString(tag)}/{name}") throw new JsonException($"\"{url}\" is not this repository's download");
            string digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 || !digest[7..].All(Uri.IsHexDigit)) throw new JsonException("the release has no SHA-256 for the installer");
            long size = asset.GetProperty("size").GetInt64();
            if (size <= 0) throw new JsonException("the release has no size for the installer");
            return new(new(version.Major, version.Minor, Math.Max(0, version.Build)), url, name, size, digest[7..]);
        }
        throw new JsonException("the release has no installer");
    }

    /// <summary>
    /// The installer, on the disk and just checked: the one downloaded earlier when it is still right, else downloaded anew.
    /// It comes back open for reading, so nothing can write to it between the check and the moment it runs.
    /// </summary>
    public static async Task<FileStream> Ready(Release release)
    {
        await Gate.WaitAsync();
        try
        {
            string path = Path.Combine(Folder, release.Name), part = path + ".part";
            Directory.CreateDirectory(Folder);
            foreach (string old in Directory.GetFiles(Folder).Where(f => !f.Equals(path, StringComparison.OrdinalIgnoreCase)))
                try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      // in use: next time
            if (await Open(path, release) is { } waiting) return waiting;
            using (var limit = new CancellationTokenSource(TimeSpan.FromMinutes(30)))
            using (var answer = await Http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, limit.Token))
            {
                answer.EnsureSuccessStatusCode();
                await using var source = await answer.Content.ReadAsStreamAsync(limit.Token);
                await using var file = File.Create(part);
                var buffer = new byte[128 * 1024];
                for (int n; file.Length <= release.Size && (n = await source.ReadAsync(buffer, limit.Token)) > 0;) await file.WriteAsync(buffer.AsMemory(0, n), limit.Token);
            }
            File.Move(part, path, true);
            return await Open(path, release) ?? throw new IOException("the download is not the file GitHub published");
        }
        finally { Gate.Release(); }
    }

    /// <summary>The file, open, when its size and SHA-256 are the published ones; anything else is deleted, never run.</summary>
    public static async Task<FileStream?> Open(string path, Release release)
    {
        if (!File.Exists(path)) return null;
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length == release.Size && Convert.ToHexString(await SHA256.HashDataAsync(stream)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) return stream;
        stream.Dispose();
        File.Delete(path);
        return null;
    }

    /// <summary>Checks the installer once more and runs it. Coming back means it was not installed: Setup closes this copy otherwise.</summary>
    public static async Task Install(Release release)
    {
        using var file = await Ready(release);
        using var setup = Process.Start(new ProcessStartInfo(file.Name, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true });
        if (setup is not null) await setup.WaitForExitAsync();
    }
}
