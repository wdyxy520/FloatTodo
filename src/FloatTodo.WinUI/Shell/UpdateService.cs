using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FloatTodo.Core.Services;

namespace FloatTodo.WinUI.Shell;

public enum UpdateStatus
{
    Idle,
    Checking,
    Downloading,
    ReadyToInstall,
    Failed
}

public static class UpdateService
{
    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private static CancellationTokenSource? _checkCts;
    private static CancellationTokenSource? _downloadCts;
    private static int _installStarted;
    private static readonly SemaphoreSlim Operations = new(1, 1);

    public static void CancelAll()
    {
        try { _checkCts?.Cancel(); } catch { }
        try { _downloadCts?.Cancel(); } catch { }
    }

    public static event Action<UpdateStatus>? StatusChanged;
    public static event Action<double>? DownloadProgressChanged;

    public static UpdateStatus Status { get; private set; } = UpdateStatus.Idle;
    public static double DownloadProgress { get; private set; }
    public static string? ReadyInstallerPath { get; private set; }
    public static UpdateCheckResult? CachedResult { get; private set; }

    static UpdateService()
    {
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("FloatTodo-WinUI-App");
    }

    public static string GetCurrentVersionString()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        return ver != null ? $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : "0.3.8";
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        await Operations.WaitAsync(ct);
        try { return await CheckAsync(ct); }
        finally { Operations.Release(); }
    }

    private static async Task<UpdateCheckResult> CheckAsync(CancellationToken ct)
    {
        ReadyInstallerPath = null;
        CachedResult = null;
        var currentVersionStr = GetCurrentVersionString();
        Version.TryParse(currentVersionStr, out var currentVersion);
        currentVersion ??= new Version(0, 3, 5);

        SetStatus(UpdateStatus.Checking);

        _checkCts?.Cancel();
        _checkCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _checkCts.Token;

        try
        {
            using var response = await _httpClient.GetAsync(UpdateChecker.DefaultApiUrl, token);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(token);
            var result = UpdateChecker.ParseRelease(json, currentVersion);
            CachedResult = result;

            if (result.HasUpdate)
            {
                var targetPath = GetTargetInstallerPath(result.LatestVersion);
                if (File.Exists(targetPath) && await VerifyFileAsync(targetPath, result, token))
                {
                    ReadyInstallerPath = targetPath;
                    SetStatus(UpdateStatus.ReadyToInstall);
                }
                else
                {
                    SetStatus(UpdateStatus.Idle);
                }
            }
            else
            {
                SetStatus(UpdateStatus.Idle);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            SetStatus(UpdateStatus.Idle);
            return new UpdateCheckResult(
                HasUpdate: false,
                LatestVersion: string.Empty,
                CurrentVersion: currentVersionStr,
                Changelog: string.Empty,
                ReleaseUrl: "https://github.com/wdyxy520/FloatTodo/releases",
                InstallerDownloadUrl: null,
                MirrorDownloadUrl: null
            );
        }
        catch (Exception ex)
        {
            SetStatus(UpdateStatus.Failed);
            return new UpdateCheckResult(
                HasUpdate: false,
                LatestVersion: string.Empty,
                CurrentVersion: currentVersionStr,
                Changelog: string.Empty,
                ReleaseUrl: "https://github.com/wdyxy520/FloatTodo/releases",
                InstallerDownloadUrl: null,
                MirrorDownloadUrl: null,
                ErrorMessage: ex.Message
            );
        }
    }

    public static string GetTargetInstallerPath(string latestVersion)
    {
        var dir = Path.Combine(Path.GetTempPath(), "FloatTodo_Updates");
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        return Path.Combine(dir, $"FloatTodo-Setup-{latestVersion}.exe");
    }

    private static FileStream OpenPackage(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task<bool> VerifyFileAsync(string path, UpdateCheckResult release, CancellationToken ct)
    {
        using var stream = OpenPackage(path);
        return await UpdateChecker.VerifyAssetAsync(stream, release.Sha256, ct);
    }

    public static async Task<string?> DownloadUpdateAsync(UpdateCheckResult result, CancellationToken ct = default, bool preferMirror = true)
    {
        await Operations.WaitAsync(ct);
        try
        {
            if (!result.HasUpdate || result != CachedResult) return null;
            ReadyInstallerPath = null;
            if (result.Sha256 is null) { SetStatus(UpdateStatus.Failed); return null; }
            return await DownloadAsync(result, ct, preferMirror);
        }
        catch (Exception e) { Debug.WriteLine(e.Message); SetStatus(UpdateStatus.Failed); return null; }
        finally { Operations.Release(); }
    }

    private static async Task<string?> DownloadAsync(UpdateCheckResult result, CancellationToken ct, bool preferMirror)
    {
        if (string.IsNullOrEmpty(result.LatestVersion)) return null;

        var targetPath = GetTargetInstallerPath(result.LatestVersion);
        if (File.Exists(targetPath) && await VerifyFileAsync(targetPath, result, ct))
        {
            ReadyInstallerPath = targetPath;
            SetStatus(UpdateStatus.ReadyToInstall);
            return targetPath;
        }

        _downloadCts?.Cancel();
        _downloadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _downloadCts.Token;

        SetStatus(UpdateStatus.Downloading);
        SetProgress(0);

        var candidateUrls = preferMirror ? new[] { result.MirrorDownloadUrl, result.InstallerDownloadUrl } : [result.InstallerDownloadUrl];

        foreach (var url in candidateUrls)
        {
            if (string.IsNullOrWhiteSpace(url)) continue;
            var tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".download";

            try
            {
                using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength ?? -1L;

                await using var stream = await response.Content.ReadAsStreamAsync(token);
                await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true))
                {
                    var buffer = new byte[16384];
                    long totalRead = 0;
                    int read;

                    while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), token)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), token);
                        totalRead += read;

                        if (totalBytes > 0)
                        {
                            var pct = Math.Clamp((double)totalRead / totalBytes * 100.0, 0, 100);
                            SetProgress((int)pct);
                        }
                    }
                }

                if (await VerifyFileAsync(tempPath, result, token))
                {
                    File.Move(tempPath, targetPath, overwrite: true);
                    ReadyInstallerPath = targetPath;
                    SetProgress(100);
                    SetStatus(UpdateStatus.ReadyToInstall);
                    return targetPath;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                SetStatus(UpdateStatus.Idle);
                return null;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
            {
                Debug.WriteLine(e.Message);
            }
            finally { try { File.Delete(tempPath); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        SetStatus(UpdateStatus.Failed);
        return null;
    }

    public static void ApplyUpdateAndRestart() => App.CurrentWindow?.RequestUpdateRestart();

    internal static async Task<bool> TryStartInstallerAsync(bool restart)
    {
        await Operations.WaitAsync();
        try
        {
            if (ReadyInstallerPath is not { } installerPath || CachedResult is not { } release || _installStarted != 0) return false;
            // Keep the verified file open without write/delete sharing until Setup has started.
            using var package = OpenPackage(installerPath);
            if (!await UpdateChecker.VerifyAssetAsync(package, release.Sha256))
                throw new InvalidDataException("Installer digest mismatch");
            var psi = new ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true
            };
            psi.ArgumentList.Add("/SILENT");
            psi.ArgumentList.Add("/NORESTART");
            psi.ArgumentList.Add($"/WAITFORPID={Environment.ProcessId}");
            if (restart) psi.ArgumentList.Add("/RESTARTAPP=1");
            psi.ArgumentList.Add($"/LOG={installerPath}.install.log");
            using var installer = Process.Start(psi);
            if (installer is null) throw new InvalidOperationException("Could not start the update installer.");
            _installStarted = 1;
            return true;
        }
        catch (Exception ex)
        {
            ReadyInstallerPath = null;
            Debug.WriteLine($"[Update] Failed to start installer: {ex}");
            SetStatus(UpdateStatus.Failed);
            return false;
        }
        finally { Operations.Release(); }
    }

    public static void OpenUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 忽略启动异常
        }
    }

    private static void SetStatus(UpdateStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }

    private static void SetProgress(double progress)
    {
        if (DownloadProgress == progress) return;
        DownloadProgress = progress;
        DownloadProgressChanged?.Invoke(progress);
    }
}
