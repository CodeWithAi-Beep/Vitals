using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace Vitals.Core;

/// <summary>A published Vitals release that can be installed in place.</summary>
public sealed class UpdateInfo
{
    public Version Version { get; init; }
    public string Tag { get; init; }
    public string ReleaseUrl { get; init; }
    public string SetupUrl { get; init; }
    public string ChecksumUrl { get; init; }
    public long SetupSize { get; init; }
    public string Notes { get; init; }

    public string DisplayVersion => Version.ToString(3);
}

public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
}

/// <summary>
/// Talks to the public GitHub release page. It runs only when the user asks
/// for an update check; no machine details, settings or history are sent.
/// </summary>
public static class UpdateService
{
    public const string LatestReleasePage = "https://github.com/CodeWithAi-Beep/Vitals/releases/latest";
    const string LatestApi = "https://api.github.com/repos/CodeWithAi-Beep/Vitals/releases/latest";
    const long MaxSetupBytes = 200L * 1024 * 1024;

    static readonly Version AssemblyVersion = typeof(UpdateService).Assembly.GetName().Version
        ?? new Version(1, 0, 0);

    public static Version CurrentVersion { get; } = new(
        AssemblyVersion.Major,
        AssemblyVersion.Minor,
        Math.Max(0, AssemblyVersion.Build));

    public static string DisplayVersion => CurrentVersion.ToString(3);

    static readonly HttpClient Http = CreateHttp(TimeSpan.FromSeconds(45));
    static readonly HttpClient DownloadHttp = CreateHttp(TimeSpan.FromMinutes(15));

    static HttpClient CreateHttp(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Vitals/{DisplayVersion}");
        return client;
    }

    /// <summary>Reads the latest stable GitHub release.</summary>
    public static async Task<UpdateInfo> CheckAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));

        try
        {
            return await CheckCoreAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException("GitHub took too long to answer. Check your connection and try again.");
        }
    }

    static async Task<UpdateInfo> CheckCoreAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var response = await Http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new UpdateException("GitHub is limiting update checks right now. Try again in a little while.");
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new UpdateException("There is no public Vitals release yet.");
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(
            stream, cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = document.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        var version = ParseVersion(tag);
        if (version == null)
            throw new UpdateException("The latest release has an unexpected version name.");

        var releaseUrl = root.TryGetProperty("html_url", out var urlElement)
            ? urlElement.GetString()
            : LatestReleasePage;

        string setupUrl = null;
        string checksumUrl = null;
        long setupSize = 0;

        if (root.TryGetProperty("assets", out var assets))
        {
            var expectedSetup = $"Vitals-{version.ToString(3)}-Setup.exe";

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                var url = asset.TryGetProperty("browser_download_url", out var assetUrlElement)
                    ? assetUrlElement.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

                if (name.Equals(expectedSetup, StringComparison.OrdinalIgnoreCase))
                {
                    setupUrl = url;
                    if (asset.TryGetProperty("size", out var sizeElement))
                        setupSize = sizeElement.GetInt64();
                }
                else if (name.Equals(expectedSetup + ".sha256", StringComparison.OrdinalIgnoreCase))
                {
                    checksumUrl = url;
                }
            }
        }

        if (setupUrl == null || checksumUrl == null)
            throw new UpdateException("The latest release is missing its installer or checksum.");

        EnsureReleaseUrl(setupUrl);
        EnsureReleaseUrl(checksumUrl);

        if (setupSize > MaxSetupBytes)
            throw new UpdateException("The latest installer is larger than Vitals expects.");

        return new UpdateInfo
        {
            Version = version,
            Tag = tag,
            ReleaseUrl = IsWebUrl(releaseUrl) ? releaseUrl : LatestReleasePage,
            SetupUrl = setupUrl,
            ChecksumUrl = checksumUrl,
            SetupSize = setupSize,
            Notes = root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() : null
        };
    }

    public static bool IsNewer(UpdateInfo update) => update != null && update.Version > CurrentVersion;

    /// <summary>
    /// Downloads the setup, verifies it against the SHA-256 file attached to the
    /// same release, and returns the verified path. A partial or mismatched
    /// download is deleted and never run.
    /// </summary>
    public static async Task<string> DownloadAsync(
        UpdateInfo update,
        IProgress<double> progress,
        CancellationToken cancellationToken)
    {
        if (update == null) throw new UpdateException("No update was selected.");

        EnsureReleaseUrl(update.SetupUrl);
        EnsureReleaseUrl(update.ChecksumUrl);

        var directory = Path.Combine(StateStore.Root, "updates");
        Directory.CreateDirectory(directory);

        // Keep the update folder small. A failed download is removed below.
        foreach (var old in Directory.EnumerateFiles(directory, "Vitals-*-Setup.exe*"))
        {
            try { File.Delete(old); } catch { }
        }

        var target = Path.Combine(directory, $"Vitals-{update.DisplayVersion}-Setup.exe");
        var partial = target + ".part";

        try
        {
            using (var response = await DownloadHttp.GetAsync(
                       update.SetupUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                       .ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? update.SetupSize;
                if (total > MaxSetupBytes)
                    throw new UpdateException("The update download is larger than Vitals expects.");

                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using var output = new FileStream(
                    partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                var buffer = new byte[81920];
                long received = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > MaxSetupBytes)
                        throw new UpdateException("The update download is larger than Vitals expects.");

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    if (total > 0)
                        progress?.Report(Math.Clamp((double)received / total, 0, 1));
                }
            }

            var expected = await ReadChecksumAsync(update.ChecksumUrl, cancellationToken).ConfigureAwait(false);

            string actual;
            await using (var file = new FileStream(
                             partial, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            {
                var hash = await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false);
                actual = Convert.ToHexString(hash);
            }

            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException(
                    "The downloaded update did not match its SHA-256 checksum. Your current version was not changed.");

            File.Move(partial, target, overwrite: true);
            progress?.Report(1);
            return target;
        }
        catch
        {
            try { if (File.Exists(partial)) File.Delete(partial); } catch { }
            throw;
        }
    }

    static async Task<string> ReadChecksumAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await DownloadHttp.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var token = text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();

        if (token == null || token.Length != 64 || !token.All(Uri.IsHexDigit))
            throw new UpdateException("The release checksum could not be read.");

        return token;
    }

    /// <summary>
    /// Starts the verified setup. /UPDATING tells the installer to wait for
    /// Vitals to release its single-instance mutex, then reopen the app when
    /// the install finishes.
    /// </summary>
    public static void LaunchInstaller(string setupPath)
    {
        if (!File.Exists(setupPath))
            throw new UpdateException("The downloaded installer is missing.");

        var folder = Path.GetDirectoryName(setupPath) ?? StateStore.Root;
        var log = Path.Combine(folder, "update.log");

        var start = new ProcessStartInfo
        {
            FileName = setupPath,
            Arguments = $"/SILENT /NORESTART /UPDATING /LOG=\"{log}\"",
            WorkingDirectory = folder,
            UseShellExecute = true
        };

        if (Process.Start(start) == null)
            throw new UpdateException("The installer did not start.");
    }

    /// <summary>Removes old setups so an update does not leave 60 MB behind.</summary>
    public static void CleanupDownloads()
    {
        var directory = Path.Combine(StateStore.Root, "updates");
        if (!Directory.Exists(directory)) return;

        var cutoff = DateTime.UtcNow - TimeSpan.FromHours(2);
        foreach (var file in Directory.EnumerateFiles(directory, "Vitals-*-Setup.exe*"))
        {
            try
            {
                // A .part file can only be left by an interrupted download;
                // the app has just started, so nothing is writing to it now.
                if (file.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
                    File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
            catch { }
        }
    }

    public static void OpenReleasePage(string url)
    {
        if (!IsWebUrl(url)) return;
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }

    static void EnsureReleaseUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("The release download address was not a GitHub address.");
    }

    static bool IsWebUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
           (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    static Version ParseVersion(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var text = tag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(text, out var parsed)) return null;

        return new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
    }
}
