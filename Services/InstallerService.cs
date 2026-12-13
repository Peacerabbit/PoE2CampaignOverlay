using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace PoE2CampaignOverlay.Services;

public static class InstallerService
{
    public const string AppName = "PoE2 Campaign Overlay";
    public const string ExeName = "PoE2CampaignOverlay.exe";
    private const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PoE2CampaignOverlay";

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoE2CampaignOverlay");

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk");

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");

    public static void EnsureAssetsExtracted(string targetBaseDir)
    {
        var asm = Assembly.GetExecutingAssembly();
        string currentVer = UpdateService.GetCurrentVersion().ToString();
        string verFile = Path.Combine(targetBaseDir, "Assets", ".version");
        bool versionChanged = !File.Exists(verFile) || !string.Equals(File.ReadAllText(verFile).Trim(), currentVer, StringComparison.Ordinal);

        (string resName, string relPath)[] files =
        {
            ("PoE2CampaignOverlay.Assets.data.guide_poe2source.json", Path.Combine("Assets", "data", "guide_poe2source.json")),
            ("PoE2CampaignOverlay.Assets.data.areas_poe2.json", Path.Combine("Assets", "data", "areas_poe2.json")),
            ("PoE2CampaignOverlay.Assets.data.quest_map_poe2.json", Path.Combine("Assets", "data", "quest_map_poe2.json")),
            ("PoE2CampaignOverlay.Assets.data.zone_layouts_poe2.json", Path.Combine("Assets", "data", "zone_layouts_poe2.json")),
            ("PoE2CampaignOverlay.Assets.data.level_milestones_poe2.json", Path.Combine("Assets", "data", "level_milestones_poe2.json")),
            ("PoE2CampaignOverlay.Assets.data.zone_maps.zip", Path.Combine("Assets", "data", "zone_maps.zip")),
            ("PoE2CampaignOverlay.Assets.app.ico", Path.Combine("Assets", "app.ico"))
        };

        foreach (var (resName, relPath) in files)
        {
            string fullPath = Path.Combine(targetBaseDir, relPath);
            if (!versionChanged && File.Exists(fullPath)) continue;

            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using var stream = asm.GetManifestResourceStream(resName);
            if (stream == null) continue;
            using var fs = File.Create(fullPath);
            stream.CopyTo(fs);
        }

        // Unpack zone_maps.zip into Assets/zone_maps/ on first run or version upgrade
        string zipPath = Path.Combine(targetBaseDir, "Assets", "data", "zone_maps.zip");
        string mapsDir = Path.Combine(targetBaseDir, "Assets", "zone_maps");
        if (File.Exists(zipPath) && (versionChanged || !File.Exists(Path.Combine(mapsDir, "explanation.jpg"))))
        {
            try
            {
                Directory.CreateDirectory(mapsDir);
                ZipFile.ExtractToDirectory(zipPath, mapsDir, overwriteFiles: true);
            }
            catch { }
        }

        try
        {
            Directory.CreateDirectory(Path.Combine(targetBaseDir, "Assets"));
            File.WriteAllText(verFile, currentVer);
        }
        catch { }
    }

    public static string Install(string installDir, bool createDesktopShortcut, bool createStartMenuShortcut)
    {
        Directory.CreateDirectory(installDir);

        // Stop any running instance of the installed overlay
        int currentPid = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("PoE2CampaignOverlay"))
        {
            if (p.Id == currentPid) continue;
            try { p.Kill(); p.WaitForExit(1500); } catch { }
        }

        string currentExe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Nem sikerült meghatározni a telepítő elérési útját.");
        string targetExe = Path.Combine(installDir, ExeName);

        if (!string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(targetExe), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(currentExe, targetExe, overwrite: true);
        }

        EnsureAssetsExtracted(installDir);
        string iconPath = Path.Combine(installDir, "Assets", "app.ico");

        if (createDesktopShortcut)
            CreateShortcut(DesktopShortcutPath, targetExe, installDir, iconPath, "Path of Exile 2 Campaign Overlay");

        if (createStartMenuShortcut)
            CreateShortcut(StartMenuShortcutPath, targetExe, installDir, iconPath, "Path of Exile 2 Campaign Overlay");

        // Register Windows Uninstall entry (per-user HKCU, no admin required)
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegPath);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", "1.3.0");
        key.SetValue("Publisher", "PoE2 Campaign Overlay");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", iconPath);
        key.SetValue("UninstallString", $"\"{targetExe}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

        return targetExe;
    }

    public static void Uninstall()
    {
        try { if (File.Exists(DesktopShortcutPath)) File.Delete(DesktopShortcutPath); } catch { }
        try { if (File.Exists(StartMenuShortcutPath)) File.Delete(StartMenuShortcutPath); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, throwOnMissingSubKey: false); } catch { }

        string? installDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(installDir) && Directory.Exists(installDir))
        {
            // Schedule self-deletion after process exits
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C ping 127.0.0.1 -n 2 > nul & rmdir /S /Q \"{installDir}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string iconPath, string description)
    {
        // Create Windows .lnk shortcut via PowerShell WScript.Shell COM (zero extra dependencies)
        string ps = $"$ws = New-Object -ComObject WScript.Shell; " +
                    $"$sc = $ws.CreateShortcut('{EscapePs(shortcutPath)}'); " +
                    $"$sc.TargetPath = '{EscapePs(targetPath)}'; " +
                    $"$sc.WorkingDirectory = '{EscapePs(workingDir)}'; " +
                    $"$sc.IconLocation = '{EscapePs(iconPath)}'; " +
                    $"$sc.Description = '{EscapePs(description)}'; " +
                    $"$sc.Save()";

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi);
        proc?.WaitForExit(5000);
    }

    private static string EscapePs(string s) => s.Replace("'", "''");
}
