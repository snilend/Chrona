using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenTimeTracker.Services;

internal sealed record AppRelease(string Version, Uri Installer, Uri Checksums, Uri Page);

// Updates come from this repository's GitHub releases, and only when asked.
internal static class UpdateChecker
{
    internal const string InstallerName = "Chrona-Setup-x64.exe";
    internal const string ChecksumsName = "SHA256SUMS.txt";
    private const string Repository = "snilend/Chrona";
    private const long MaximumInstallerBytes = 500L * 1024 * 1024;
    internal static readonly Uri ReleasesPage = new($"https://github.com/{Repository}/releases");

    internal static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? "0.0.0";

    // 1.8.0-preview.7 < 1.8.0-preview.10 < 1.8.0 < 1.8.1-preview.1
    internal static (Version Core, int Preview)? Parse(string tag)
    {
        var match = Regex.Match(tag, @"^v?(\d+\.\d+\.\d+)(?:-preview\.(\d{1,6}))?$");
        return match.Success && Version.TryParse(match.Groups[1].Value, out var core)
            ? (core, match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : int.MaxValue)
            : null;
    }

    // Returns the newest complete release above the current version, if any.
    internal static AppRelease? FindUpdate(string json, string currentVersion)
    {
        var best = Parse(currentVersion) ?? throw new InvalidDataException("Unknown current version.");
        AppRelease? found = null;
        using var document = JsonDocument.Parse(json);
        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            string tag = release.GetProperty("tag_name").GetString() ?? "";
            if (Parse(tag) is not { } version || version.CompareTo(best) <= 0) continue;
            var assets = release.GetProperty("assets").EnumerateArray().ToArray();
            Uri? Asset(string name) => assets
                .Where(a => a.GetProperty("name").GetString() == name)
                .Select(a => Trusted(a.GetProperty("browser_download_url").GetString()))
                .FirstOrDefault();
            if (Asset(InstallerName) is not { } installer || Asset(ChecksumsName) is not { } checksums) continue;
            best = version;
            found = new(tag.TrimStart('v'), installer, checksums, ReleasesPage);
        }
        return found;
    }

    private static Uri? Trusted(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host == "github.com" && uri.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.OrdinalIgnoreCase)
            ? uri : null;

    internal static string? ExpectedHash(string checksums) => checksums.Split('\n')
        .Select(line => Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(?:.*[/\\])?" + Regex.Escape(InstallerName) + "$"))
        .FirstOrDefault(match => match.Success)?.Groups[1].Value;

    private static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Chrona", null));
        return client;
    }

    internal static async Task<AppRelease?> CheckAsync()
    {
        using var client = Client();
        string json = await client.GetStringAsync($"https://api.github.com/repos/{Repository}/releases?per_page=30");
        return FindUpdate(json, CurrentVersion);
    }

    // Returns the installer's path only after its checksum matched.
    internal static async Task<string> DownloadAsync(AppRelease release, IProgress<int> progress)
    {
        using var client = Client();
        string expected = ExpectedHash(await client.GetStringAsync(release.Checksums))
            ?? throw new InvalidDataException("The release has no checksum for the installer.");
        string folder = Directory.CreateTempSubdirectory("chrona-update-").FullName;
        string file = Path.Combine(folder, InstallerName);
        using var response = await client.GetAsync(release.Installer, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        long length = response.Content.Headers.ContentLength ?? 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var input = await response.Content.ReadAsStreamAsync())
        await using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0)
            {
                if ((total += read) > MaximumInstallerBytes) throw new InvalidDataException("The download is too large.");
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read));
                if (length > 0) progress.Report((int)Math.Min(100, total * 100 / length));
            }
        }
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(file);
            throw new InvalidDataException("The downloaded installer failed verification.");
        }
        return file;
    }
}
