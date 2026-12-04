using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace MacroPedal;

sealed record UpdateInfo(Version Version, string Tag, string AssetUrl, string? Sha256);

/// <summary>Checks the GitHub releases for a newer version and runs its installer.</summary>
static class Updater
{
    const string Repo = "Glitxhhh/MacroPedal";
    static readonly HttpClient http = MakeClient();

    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MacroPedal-updater");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static Version Current
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

    /// <summary>Returns the newest release if it is newer than this build, else null. Never throws.</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            var root = doc.RootElement;
            if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var ver) || ver <= Current) return null;
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                string name = a.GetProperty("name").GetString() ?? "";
                string url = a.GetProperty("browser_download_url").GetString() ?? "";
                if (!name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (!url.StartsWith($"https://github.com/{Repo}/", StringComparison.OrdinalIgnoreCase)) continue;
                string? sha = null;
                if (a.TryGetProperty("digest", out var d) && d.GetString() is { } ds && ds.StartsWith("sha256:")) sha = ds[7..];
                return new UpdateInfo(ver, tag, url, sha);
            }
        }
        catch { }
        return null;
    }

    /// <summary>Downloads the installer and starts it silently (it relaunches the app when done).
    /// Returns an error message, or null when the installer was started and the app should exit.</summary>
    public static async Task<string?> DownloadAndRunAsync(UpdateInfo u)
    {
        string dir = Path.Combine(Path.GetTempPath(), "MacroPedal-update");
        string file = Path.Combine(dir, $"MacroPedal-{u.Tag}-setup.exe");
        try
        {
            Directory.CreateDirectory(dir);
            await using (var src = await http.GetStreamAsync(u.AssetUrl))
            await using (var dst = File.Create(file))
                await src.CopyToAsync(dst);
            if (u.Sha256 != null)
            {
                await using var fs = File.OpenRead(file);
                string actual = Convert.ToHexString(await SHA256.HashDataAsync(fs));
                if (!actual.Equals(u.Sha256, StringComparison.OrdinalIgnoreCase)) { File.Delete(file); return "The downloaded update failed its integrity check."; }
            }
            // UseShellExecute so the installer's UAC prompt works; cancelling it throws and we stay running.
            Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /LAUNCH") { UseShellExecute = true });
            return null;
        }
        catch (System.ComponentModel.Win32Exception) { return "Update cancelled."; }
        catch (Exception ex) { return "Update failed: " + ex.Message; }
    }
}
