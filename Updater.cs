using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace Twin;

// Self-update from GitHub Releases.
// GET /repos/{Repository}/releases/latest returns the newest release that is neither a draft nor a pre-release. The
// release workflow publishes every version tag as a PRE-release, so nothing reaches installed copies until the release
// is promoted on GitHub ("Set as the latest release"). One small HTTPS request a minute after start and every 12 hours.
// Install: download the zip, verify its SHA-256 (the asset's "digest" field, else the .sha256 asset next to it), extract
// the exe next to the running one, rename the running exe to .old (Windows allows renaming a running image) and move the
// new one into place. The running window is NOT restarted (it is a file manager with state): the new version starts
// with the next launch; the leftover .old file is deleted then.
internal sealed class Updater : IDisposable
{
    public const string Repository = "poulicek/twin";
    public const string AssetName = "Twin-win-x64.zip";
    public const string InstallerAppId = "{B7C1E0A4-6D52-4F0B-9A3E-2C8D5F71A9E6}";   // installer/Twin.iss
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1), Interval = TimeSpan.FromHours(12);

    private readonly System.Windows.Forms.Timer _timer = new();
    private bool _busy;

    public bool Enabled { get; set; }
    public event Action<string>? Result;                   // text for the user (an installed update, or the answer to a manual check)

    public static Version Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

    public static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public Updater(bool enabled)
    {
        Enabled = enabled;
        _timer.Interval = (int)FirstCheck.TotalMilliseconds;
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = (int)Interval.TotalMilliseconds;
            if (Enabled) await CheckAsync(manual: false);
        };
        _timer.Start();
    }

    // The version of the exe in place: a newer one than the running one after an update.
    private static Version OnDisk()
    {
        try { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(ExePath); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart); }
        catch { return Current; }
    }

    // Removes the previous exe left behind by an update (it could not be deleted while it was running).
    public static void CleanUp()
    {
        foreach (var old in Directory.GetFiles(Path.GetDirectoryName(ExePath)!, Path.GetFileName(ExePath) + ".old*")) try { File.Delete(old); } catch { /* still running in another window: next start */ }
        try { File.Delete(ExePath + ".new"); } catch { }
    }

    public async Task CheckAsync(bool manual)
    {
        if (_busy) return;
        if (TestBuild.Name is { } test) { if (manual) Result?.Invoke($"This is the test build \"{test}\": it does not update itself."); return; }
        _busy = true;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2), MaxResponseContentBufferSize = 100L << 20 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"Twin-Updater/{Current}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            using var response = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { Done(manual, "No release has been published yet."); return; }
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;

            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) throw new InvalidDataException($"unexpected tag '{tag}'");
            latest = new Version(latest.Major, latest.Minor, Math.Max(latest.Build, 0));
            if (latest <= Current) { Done(manual, $"You have the latest version ({Current})."); return; }

            if (latest <= OnDisk()) { if (manual) Result?.Invoke($"Twin {latest} is installed - restart Twin to use it."); return; }      // by this window or another one

            string? url = null, digest = null, hashUrl = null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString();
                var download = asset.GetProperty("browser_download_url").GetString();
                if (name == AssetName)
                {
                    url = download;
                    if (asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String) digest = d.GetString();
                }
                else if (name == AssetName + ".sha256") hashUrl = download;
            }
            if (url == null) throw new InvalidDataException($"release {tag} has no {AssetName}");
            if (!FromGitHub(url) || (hashUrl != null && !FromGitHub(hashUrl))) throw new InvalidDataException("unexpected download address");

            var expected = digest is { } dg && dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? dg[7..]
                         : hashUrl != null ? (await http.GetStringAsync(hashUrl)).Trim().Split(' ', '\t')[0]
                         : throw new InvalidDataException($"release {tag} has no checksum");

            Log($"{Current} -> {latest}, downloading");
            var zip = await http.GetByteArrayAsync(url);
            var actual = Convert.ToHexString(SHA256.HashData(zip));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("checksum mismatch - update discarded");

            var exe = ExePath;
            var fresh = exe + ".new";
            using (var archive = new ZipArchive(new MemoryStream(zip)))
            {
                var entry = archive.Entries.FirstOrDefault(e => e.FullName.Equals("Twin.exe", StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidDataException("no Twin.exe in the update");
                entry.ExtractToFile(fresh, overwrite: true);
            }

            var old = exe + ".old";
            for (int i = 2; File.Exists(old); i++) { try { File.Delete(old); break; } catch { old = exe + ".old" + i; } }      // an earlier version may still be running from it
            File.Move(exe, old);
            try { File.Move(fresh, exe); }
            catch { File.Move(old, exe); throw; }        // put the running version back

            Log($"{latest} installed");
            SyncInstalledVersion(latest);
            Result?.Invoke($"Twin {latest} is installed - restart Twin to use it.");
        }
        catch (Exception ex)
        {
            Log("failed: " + ex.Message);
            if (manual) Result?.Invoke("Update failed: " + ex.Message);
        }
        finally { _busy = false; }
    }

    // Release assets of this repository only, over HTTPS (GitHub then redirects to its own download host).
    private static bool FromGitHub(string url) =>
        url.StartsWith($"https://github.com/{Repository}/releases/download/", StringComparison.OrdinalIgnoreCase);

    private void Done(bool manual, string message)
    {
        Log(message);
        if (manual) Result?.Invoke(message);
    }

    // Installed with the setup: keep the version shown in Settings > Apps current after a self-update.
    private static void SyncInstalledVersion(Version v)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{InstallerAppId}_is1", writable: true);
            key?.SetValue("DisplayVersion", v.ToString());
        }
        catch (Exception ex) { Log("installer version not updated: " + ex.Message); }
    }

    private static void Log(string text)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "update.log"), $"{DateTime.Now:s} {text}\n");
        }
        catch { }
    }

    public void Dispose() => _timer.Dispose();
}
