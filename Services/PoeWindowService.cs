using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PoE2CampaignOverlay.Services;

public static class PoeWindowService
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    public const int WM_HOTKEY = 0x0312;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    public static void ConfigureOverlayStyles(IntPtr hwnd, bool clickThrough)
    {
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW;
        if (clickThrough)
            exStyle |= WS_EX_TRANSPARENT | WS_EX_NOACTIVATE;
        else
            exStyle &= ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);

        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
    }

    public static bool IsPoeOrOverlayForeground(IntPtr overlayHwnd, IntPtr? settingsHwnd = null)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (fg == overlayHwnd) return true;
        if (settingsHwnd.HasValue && fg == settingsHwnd.Value) return true;

        var sb = new StringBuilder(256);
        if (GetClassName(fg, sb, sb.Capacity) > 0)
        {
            string cls = sb.ToString();
            if (cls.Equals("POEWindowClass", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsPoeRunning()
    {
        return FindWindow("POEWindowClass", null) != IntPtr.Zero;
    }

    public static string? TryDetectClientLogFromRunningProcess()
    {
        IntPtr poeHwnd = FindWindow("POEWindowClass", null);
        if (poeHwnd == IntPtr.Zero) return null;

        GetWindowThreadProcessId(poeHwnd, out uint pid);
        if (pid == 0) return null;

        string? exePath = GetProcessPath(pid);
        if (string.IsNullOrEmpty(exePath)) return null;

        string? dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(dir)) return null;

        string clientTxt = Path.Combine(dir, "logs", "Client.txt");
        if (File.Exists(clientTxt)) return clientTxt;

        string kakaoTxt = Path.Combine(dir, "logs", "KakaoClient.txt");
        if (File.Exists(kakaoTxt)) return kakaoTxt;

        return null;
    }

    public static string? TryAutoDiscoverClientLog()
    {
        // 1. Check running PoE2 process first
        string? running = TryDetectClientLogFromRunningProcess();
        if (!string.IsNullOrEmpty(running)) return running;

        // 2. Check common Steam and Standalone paths across all fixed drives
        string[] relativeCandidates =
        {
            @"Program Files (x86)\Steam\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"SteamLibrary\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"Steam\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"Games\Steam\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"Program Files (x86)\Grinding Gear Games\Path of Exile 2\logs\Client.txt",
            @"Program Files\Grinding Gear Games\Path of Exile 2\logs\Client.txt",
            @"Games\Path of Exile 2\logs\Client.txt"
        };

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            foreach (var rel in relativeCandidates)
            {
                string full = Path.Combine(drive.RootDirectory.FullName, rel);
                if (File.Exists(full)) return full;
            }
        }

        return null;
    }

    private static string? GetProcessPath(uint pid)
    {
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            if (QueryFullProcessImageName(handle, 0, sb, ref size))
                return sb.ToString();
        }
        finally
        {
            CloseHandle(handle);
        }
        return null;
    }
}
