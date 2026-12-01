using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Accounting.DesktopShell.Services;

public static class WebView2RuntimeHelper
{
    private const string BrowserExecutableEnvVar = "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER";

    /// <summary>
    /// Làm sạch biến môi trường WEBVIEW2_BROWSER_EXECUTABLE_FOLDER nếu trỏ tới thư mục cũ không còn tồn tại
    /// (thường gặp sau khi Microsoft Edge WebView2 tự động nâng cấp phiên bản), đồng thời dò tìm
    /// runtime hợp lệ trên máy nếu registry HKCU bị lệch phiên bản.
    /// </summary>
    public static void SanitizeEnvironmentVariables()
    {
        string? configuredFolder = Environment.GetEnvironmentVariable(BrowserExecutableEnvVar);
        if (string.IsNullOrWhiteSpace(configuredFolder))
        {
            return;
        }

        string exePath = Path.Combine(configuredFolder.Trim(), "msedgewebview2.exe");
        if (!File.Exists(exePath))
        {
            Environment.SetEnvironmentVariable(BrowserExecutableEnvVar, null);
        }
    }

    public static async Task<CoreWebView2Environment> CreateEnvironmentAsync(string userDataFolder)
    {
        SanitizeEnvironmentVariables();

        try
        {
            return await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
        }
        catch (Exception ex) when (
            ex is WebView2RuntimeNotFoundException
            or FileNotFoundException
            or DirectoryNotFoundException
            or COMException)
        {
            string? fallbackFolder = FindInstalledRuntimeFolder();
            if (!string.IsNullOrWhiteSpace(fallbackFolder))
            {
                return await CoreWebView2Environment.CreateAsync(
                    browserExecutableFolder: fallbackFolder,
                    userDataFolder: userDataFolder);
            }

            throw;
        }
    }

    public static string? FindInstalledRuntimeFolder()
    {
        string localFixed = Path.Combine(AppContext.BaseDirectory, "WebView2Runtime");
        if (File.Exists(Path.Combine(localFixed, "msedgewebview2.exe")))
        {
            return localFixed;
        }

        string? registryFolder = TryFindFromRegistry();
        if (!string.IsNullOrWhiteSpace(registryFolder))
        {
            return registryFolder;
        }

        string[] baseRoots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "EdgeWebView", "Application"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "EdgeWebView", "Application"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "EdgeWebView", "Application"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application")
        ];

        List<(Version Version, string Path)> candidates = [];

        foreach (string root in baseRoots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string subDir in Directory.EnumerateDirectories(root))
            {
                string folderName = Path.GetFileName(subDir);
                if (!Version.TryParse(folderName, out Version? parsedVersion))
                {
                    continue;
                }

                string exePath = Path.Combine(subDir, "msedgewebview2.exe");
                if (File.Exists(exePath))
                {
                    candidates.Add((parsedVersion, subDir));
                }
            }
        }

        return candidates
            .OrderByDescending(c => c.Version)
            .Select(c => c.Path)
            .FirstOrDefault();
    }

    private static string? TryFindFromRegistry()
    {
        const string clientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        string[] subKeys =
        [
            $@"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{clientGuid}",
            $@"SOFTWARE\Microsoft\EdgeUpdate\Clients\{clientGuid}"
        ];

        foreach ((RegistryHive hive, string subKey) in new[]
        {
            (RegistryHive.LocalMachine, subKeys[0]),
            (RegistryHive.LocalMachine, subKeys[1]),
            (RegistryHive.CurrentUser, subKeys[1])
        })
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                using RegistryKey? key = baseKey.OpenSubKey(subKey);
                string? location = key?.GetValue("location") as string;
                string? pv = key?.GetValue("pv") as string;
                if (string.IsNullOrWhiteSpace(location) || string.IsNullOrWhiteSpace(pv))
                {
                    continue;
                }

                string versionDir = Path.Combine(location.Trim(), pv.Trim());
                if (File.Exists(Path.Combine(versionDir, "msedgewebview2.exe")))
                {
                    return versionDir;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                // Bỏ qua nếu không đủ quyền đọc nhánh registry này
            }
        }

        return null;
    }
}
