using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace FloatTodo.Core.Services;

public sealed record UpdateCheckResult(
    bool HasUpdate,
    string LatestVersion,
    string CurrentVersion,
    string Changelog,
    string ReleaseUrl,
    string? InstallerDownloadUrl,
    string? MirrorDownloadUrl,
    string? ErrorMessage = null
)
{
    public string? Sha256 { get; init; }
}

public static class UpdateChecker
{
    public const string DefaultApiUrl = "https://api.github.com/repos/wdyxy520/FloatTodo/releases/latest";
    public const string DefaultMirrorPrefix = "https://ghproxy.net/";

    public static async Task<bool> VerifyAssetAsync(Stream stream, string? sha256, CancellationToken token = default)
    {
        if (sha256 is not { Length: 64 } || !sha256.All(Uri.IsHexDigit)) return false;
        var actual = await SHA256.HashDataAsync(stream, token).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(sha256));
    }

    public static UpdateCheckResult ParseRelease(string json, Version currentVersion, string mirrorPrefix = DefaultMirrorPrefix)
    {
        var currentVersionStr = $"{currentVersion.Major}.{currentVersion.Minor}.{Math.Max(0, currentVersion.Build)}";

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
            var body = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? "" : "";
            var htmlUrl = "https://github.com/wdyxy520/FloatTodo/releases";

            var cleanTag = tagName.TrimStart('v', 'V');
            if (!Version.TryParse(cleanTag, out var latestVersion))
            {
                return new UpdateCheckResult(false, cleanTag, currentVersionStr, body, htmlUrl, null, null, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "Unrecognized version format" : "未能识别的版本号格式");
            }

            string? installerUrl = null;
            string? digest = null;
            htmlUrl += "/tag/" + Uri.EscapeDataString(tagName);
            var expectedName = $"FloatTodo-Setup-{cleanTag}.exe";
            var expectedUrl = $"https://github.com/wdyxy520/FloatTodo/releases/download/{tagName}/{expectedName}";
            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    if (!asset.TryGetProperty("name", out var name) || name.GetString() != expectedName ||
                        !asset.TryGetProperty("browser_download_url", out var url) || url.GetString() != expectedUrl) continue;
                    installerUrl = expectedUrl;
                    var raw = asset.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
                    if (raw is { Length: 71 } && raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                        && raw[7..].All(Uri.IsHexDigit)) digest = raw[7..];
                    break;
                }
            }

            var hasUpdate = latestVersion > currentVersion;
            var mirrorUrl = !string.IsNullOrEmpty(installerUrl) ? mirrorPrefix + installerUrl : null;

            return new UpdateCheckResult(
                HasUpdate: hasUpdate,
                LatestVersion: cleanTag,
                CurrentVersion: currentVersionStr,
                Changelog: body,
                ReleaseUrl: htmlUrl,
                InstallerDownloadUrl: installerUrl,
                MirrorDownloadUrl: mirrorUrl
            ) { Sha256 = digest };
        }
        catch (Exception ex)
        {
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
}
