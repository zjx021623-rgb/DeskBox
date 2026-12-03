using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace DeskBox.Services;

public sealed class ReleaseAssetInfo
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

public sealed class GitHubReleaseInfo
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; set; } = string.Empty;

    [JsonPropertyName("assets")]
    public List<ReleaseAssetInfo> Assets { get; set; } = new();
}

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public bool HasUpdate { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public string LatestVersion { get; init; } = string.Empty;
    public string ReleaseNotes { get; init; } = string.Empty;
    public string? DownloadUrl { get; init; }
    public string? AssetName { get; init; }
    public long AssetSize { get; init; }
    public string? ErrorMessage { get; init; }
}

public static class UpdateService
{
    private const string ReleasesApiUrl = "https://api.github.com/repos/zjx021623-rgb/DeskBox/releases?per_page=5";
    private const long MinValidExeBytes = 1024 * 1024; // 1 MB

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeskBox-Updater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

            using var response = await Http.GetAsync(ReleasesApiUrl, timeoutCts.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                LogService.Info("Update check returned 404 (no releases published yet).");
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    ErrorMessage = "仓库暂未发布任何版本（404）。"
                };
            }

            if (!response.IsSuccessStatusCode)
            {
                LogService.Warn($"Update check HTTP error: {(int)response.StatusCode} {response.ReasonPhrase}");
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    ErrorMessage = $"检查更新失败（HTTP {(int)response.StatusCode}）。"
                };
            }

            string json = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            var releases = JsonSerializer.Deserialize<List<GitHubReleaseInfo>>(json);
            var latest = releases?.Find(r => !r.Draft && !string.IsNullOrWhiteSpace(r.TagName));

            if (latest == null)
            {
                return new UpdateCheckResult
                {
                    Success = true,
                    HasUpdate = false,
                    CurrentVersion = currentVersion,
                    LatestVersion = currentVersion
                };
            }

            bool hasUpdate = CompareVersions(latest.TagName, currentVersion) > 0;
            var asset = SelectPreferredAsset(latest.Assets);

            return new UpdateCheckResult
            {
                Success = true,
                HasUpdate = hasUpdate,
                CurrentVersion = currentVersion,
                LatestVersion = latest.TagName,
                ReleaseNotes = string.IsNullOrWhiteSpace(latest.Body) ? "暂无更新说明。" : latest.Body.Trim(),
                DownloadUrl = asset?.BrowserDownloadUrl,
                AssetName = asset?.Name,
                AssetSize = asset?.Size ?? 0
            };
        }
        catch (OperationCanceledException)
        {
            LogService.Warn("Update check timed out or was cancelled.");
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = currentVersion,
                ErrorMessage = "检查更新超时，请检查网络连接后重试。"
            };
        }
        catch (Exception ex)
        {
            LogService.Warn("Update check failed.", ex);
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = currentVersion,
                ErrorMessage = $"检查更新失败：{ex.Message}"
            };
        }
    }

    private static ReleaseAssetInfo? SelectPreferredAsset(List<ReleaseAssetInfo>? assets)
    {
        if (assets == null || assets.Count == 0)
            return null;

        var zipAsset = assets.Find(a =>
            !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl) &&
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (zipAsset != null)
            return zipAsset;

        return assets.Find(a =>
            !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl) &&
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
    }

    public static int CompareVersions(string versionA, string versionB)
    {
        var (coreA, preA) = ParseSemVer(versionA);
        var (coreB, preB) = ParseSemVer(versionB);

        int maxCore = Math.Max(coreA.Length, coreB.Length);
        for (int i = 0; i < maxCore; i++)
        {
            int numA = i < coreA.Length ? coreA[i] : 0;
            int numB = i < coreB.Length ? coreB[i] : 0;
            if (numA != numB)
                return numA.CompareTo(numB);
        }

        bool hasPreA = preA.Length > 0;
        bool hasPreB = preB.Length > 0;
        if (!hasPreA && !hasPreB) return 0;
        if (!hasPreA) return 1;  // Stable > Pre-release
        if (!hasPreB) return -1;

        int maxPre = Math.Max(preA.Length, preB.Length);
        for (int i = 0; i < maxPre; i++)
        {
            if (i >= preA.Length) return -1;
            if (i >= preB.Length) return 1;

            string idA = preA[i];
            string idB = preB[i];
            bool isNumA = int.TryParse(idA, out int nA);
            bool isNumB = int.TryParse(idB, out int nB);

            if (isNumA && isNumB)
            {
                if (nA != nB) return nA.CompareTo(nB);
            }
            else if (isNumA != isNumB)
            {
                return isNumA ? -1 : 1;
            }
            else
            {
                int cmp = string.Compare(idA, idB, StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp;
            }
        }

        return 0;
    }

    private static (int[] Core, string[] PreRelease) ParseSemVer(string raw)
    {
        string trimmed = raw.Trim().TrimStart('v', 'V');
        int plusIdx = trimmed.IndexOf('+');
        if (plusIdx >= 0)
            trimmed = trimmed[..plusIdx];

        int dashIdx = trimmed.IndexOf('-');
        string corePart = dashIdx >= 0 ? trimmed[..dashIdx] : trimmed;
        string prePart = dashIdx >= 0 ? trimmed[(dashIdx + 1)..] : string.Empty;

        var coreStrings = corePart.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var core = new int[coreStrings.Length];
        for (int i = 0; i < coreStrings.Length; i++)
        {
            int.TryParse(coreStrings[i], out core[i]);
        }

        var pre = string.IsNullOrWhiteSpace(prePart)
            ? Array.Empty<string>()
            : prePart.Split('.', StringSplitOptions.RemoveEmptyEntries);

        return (core, pre);
    }

    public static async Task<string?> DownloadUpdateAsync(
        UpdateCheckResult release,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl) || string.IsNullOrWhiteSpace(release.AssetName))
            throw new InvalidOperationException("该版本未提供可下载的安装包资源。");

        string updateDir = Path.Combine(Path.GetTempPath(), "DeskBoxUpdate");
        Directory.CreateDirectory(updateDir);

        string safeAssetName = Path.GetFileName(release.AssetName);
        if (string.IsNullOrWhiteSpace(safeAssetName))
            throw new InvalidOperationException("安装包文件名无效。");

        string downloadPath = Path.Combine(updateDir, safeAssetName);
        string extractedExePath = Path.Combine(updateDir, "DeskBox.exe");

        TryDeleteFile(downloadPath);
        if (!string.Equals(downloadPath, extractedExePath, StringComparison.OrdinalIgnoreCase))
            TryDeleteFile(extractedExePath);

        try
        {
            using var response = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            long totalBytes = response.Content.Headers.ContentLength ?? release.AssetSize;

            await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var fileStream = new FileStream(downloadPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await contentStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                totalRead += read;
                if (totalBytes > 0)
                {
                    progress?.Report(Math.Min(100.0, totalRead * 100.0 / totalBytes));
                }
            }
        }
        catch
        {
            TryDeleteFile(downloadPath);
            throw;
        }

        string finalExePath;
        if (safeAssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(downloadPath);
            ZipArchiveEntry? exeEntry = null;
            foreach (var entry in archive.Entries)
            {
                if (string.Equals(Path.GetFileName(entry.FullName), "DeskBox.exe", StringComparison.OrdinalIgnoreCase))
                {
                    exeEntry = entry;
                    break;
                }
            }

            if (exeEntry == null)
                throw new InvalidDataException("更新压缩包中未找到 DeskBox.exe。");

            exeEntry.ExtractToFile(extractedExePath, overwrite: true);
            TryDeleteFile(downloadPath);
            finalExePath = extractedExePath;
        }
        else
        {
            finalExePath = downloadPath;
        }

        var fileInfo = new FileInfo(finalExePath);
        if (!fileInfo.Exists || fileInfo.Length <= MinValidExeBytes)
            throw new InvalidDataException("下载的 DeskBox.exe 文件不完整或体积异常。");

        progress?.Report(100.0);
        LogService.Info($"Update downloaded and verified: '{finalExePath}' ({fileInfo.Length} bytes).");
        return finalExePath;
    }

    public static void LaunchApplyScriptAndExit(string newExePath, Action shutdownAction)
    {
        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe))
            throw new InvalidOperationException("无法获取当前 DeskBox.exe 路径。");

        string updateDir = Path.GetDirectoryName(newExePath) ?? Path.Combine(Path.GetTempPath(), "DeskBoxUpdate");
        string scriptPath = Path.Combine(updateDir, "apply_update.cmd");
        int pid = Environment.ProcessId;

        var script = new StringBuilder();
        script.AppendLine("@echo off");
        script.AppendLine("chcp 65001 >nul");
        script.AppendLine($"set \"PID={pid}\"");
        script.AppendLine($"set \"SRC={newExePath}\"");
        script.AppendLine($"set \"DST={currentExe}\"");
        script.AppendLine("set /a WAIT_COUNT=0");
        script.AppendLine(":wait_loop");
        script.AppendLine("tasklist /FI \"PID eq %PID%\" 2>nul | find /I \"%PID%\" >nul");
        script.AppendLine("if not errorlevel 1 (");
        script.AppendLine("    set /a WAIT_COUNT+=1");
        script.AppendLine("    if %WAIT_COUNT% GEQ 30 exit /b 1");
        script.AppendLine("    timeout /t 1 /nobreak >nul");
        script.AppendLine("    goto wait_loop");
        script.AppendLine(")");
        script.AppendLine("set /a RETRIES=0");
        script.AppendLine(":copy_loop");
        script.AppendLine("copy /Y \"%SRC%\" \"%DST%\" >nul 2>&1");
        script.AppendLine("if errorlevel 1 (");
        script.AppendLine("    set /a RETRIES+=1");
        script.AppendLine("    if %RETRIES% LSS 10 (");
        script.AppendLine("        timeout /t 1 /nobreak >nul");
        script.AppendLine("        goto copy_loop");
        script.AppendLine("    )");
        script.AppendLine("    exit /b 1");
        script.AppendLine(")");
        script.AppendLine("start \"\" \"%DST%\"");
        script.AppendLine("del /f /q \"%SRC%\" >nul 2>&1");
        script.AppendLine("del /f /q \"%~f0\" >nul 2>&1");

        File.WriteAllText(scriptPath, script.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        LogService.Info($"Launching update script '{scriptPath}' for PID={pid}.");

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{scriptPath}\"\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });

        shutdownAction();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            LogService.Warn($"Failed to delete temp file '{path}'", ex);
        }
    }
}
