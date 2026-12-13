using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace PoE2CampaignOverlay.Services;

public class UpdateInfo
{
    public Version LatestVersion { get; set; } = new(1, 0, 0);
    public string TagName { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string ReleasePageUrl { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
}

public static class UpdateService
{
    public const string RepoOwner = "Peacerabbit";
    public const string RepoName = "PoE2CampaignOverlay";
    private const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"PoE2CampaignOverlay/{GetCurrentVersion()}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v != null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);
    }

    public static async Task<UpdateInfo?> CheckForUpdateAsync()
    {
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApiUrl);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
            string cleanVer = tag.Trim().TrimStart('v', 'V');
            if (!Version.TryParse(cleanVer, out var latestVer))
                return null;

            var currentVer = GetCurrentVersion();
            if (latestVer <= currentVer)
                return null;

            string releaseUrl = root.TryGetProperty("html_url", out var htmlEl) ? (htmlEl.GetString() ?? "") : "";
            string notes = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? "") : "";
            string downloadUrl = string.Empty;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? "") : "";
                    string url = asset.TryGetProperty("browser_download_url", out var urlEl) ? (urlEl.GetString() ?? "") : "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(url))
                    {
                        downloadUrl = url;
                        if (name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                            break;
                    }
                }
            }

            return new UpdateInfo
            {
                LatestVersion = latestVer,
                TagName = string.IsNullOrEmpty(tag) ? $"v{latestVer}" : tag,
                DownloadUrl = downloadUrl,
                ReleasePageUrl = releaseUrl,
                ReleaseNotes = notes
            };
        }
        catch
        {
            return null;
        }
    }

    public static async Task<bool> DownloadAndApplyUpdateAsync(UpdateInfo update, Action<int>? onProgress = null)
    {
        if (string.IsNullOrEmpty(update.DownloadUrl))
        {
            if (!string.IsNullOrEmpty(update.ReleasePageUrl))
            {
                Process.Start(new ProcessStartInfo { FileName = update.ReleasePageUrl, UseShellExecute = true });
            }
            return false;
        }

        string tempExe = Path.Combine(Path.GetTempPath(), $"PoE2CampaignOverlay_Update_{update.TagName}.exe");

        using (var resp = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            long? totalBytes = resp.Content.Headers.ContentLength;

            using var srcStream = await resp.Content.ReadAsStreamAsync();
            using var dstStream = File.Create(tempExe);

            var buffer = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await srcStream.ReadAsync(buffer)) > 0)
            {
                await dstStream.WriteAsync(buffer.AsMemory(0, read));
                readTotal += read;
                if (totalBytes.HasValue && totalBytes.Value > 0)
                {
                    int pct = (int)Math.Clamp(readTotal * 100 / totalBytes.Value, 0, 100);
                    onProgress?.Invoke(pct);
                }
            }
        }

        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(currentExe))
            return false;

        int pid = Environment.ProcessId;
        // Wait for current PID to exit and retry copy until file lock is released, then relaunch
        string batchPath = Path.Combine(Path.GetTempPath(), "poe2_overlay_update.cmd");
        string script = $"""
            @echo off
            setlocal
            set RETRIES=0
            :waitloop
            tasklist /FI "PID eq {pid}" 2>nul | find /I "{pid}" >nul
            if not errorlevel 1 (
                set /a RETRIES+=1
                if %RETRIES% LSS 30 (
                    ping 127.0.0.1 -n 2 > nul
                    goto waitloop
                )
                taskkill /F /PID {pid} > nul 2>&1
                ping 127.0.0.1 -n 2 > nul
            )
            set COPYTRIES=0
            :copyloop
            copy /Y "{tempExe}" "{currentExe}" > nul 2>&1
            if errorlevel 1 (
                set /a COPYTRIES+=1
                if %COPYTRIES% LSS 20 (
                    ping 127.0.0.1 -n 2 > nul
                    goto copyloop
                )
            )
            del /F /Q "{tempExe}" > nul 2>&1
            start "" "{currentExe}"
            del /F /Q "%~f0" > nul 2>&1
            """;
        File.WriteAllText(batchPath, script);

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/C \"{batchPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });

        return true;
    }
}
