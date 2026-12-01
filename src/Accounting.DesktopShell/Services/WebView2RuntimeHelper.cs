using System.IO;
using Microsoft.Web.WebView2.Core;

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
        catch (WebView2RuntimeNotFoundException)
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
        string[] baseRoots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "EdgeWebView", "Application"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "EdgeWebView", "Application"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "EdgeWebView", "Application")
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
}
