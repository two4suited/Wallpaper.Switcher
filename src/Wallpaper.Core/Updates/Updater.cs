using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wallpaper.Core.Updates;

/// <summary>
/// Finds newer releases of this app and downloads them. A download is kept only if the release's checksum list
/// carries a signature made with the project's key and names this exact version and file.
/// </summary>
public sealed class Updater(HttpClient http, string? publicKey, string runtimeId, string currentVersion, string folder,
    TimeSpan? stallTimeout = null)
{
    public const string ReleasesPage = "https://github.com/two4suited/Wallpaper.Switcher/releases/latest";

    private const string LatestApi = "https://api.github.com/repos/two4suited/Wallpaper.Switcher/releases/latest";
    private const string Downloads = "https://github.com/two4suited/Wallpaper.Switcher/releases/download/";
    private const long MaxArchiveBytes = 300 * 1024 * 1024;

    /// <summary>False for a build from source, which has no release to compare with.</summary>
    public bool IsRelease => Parse(currentVersion) is { } v && v > new Version(0, 0, 0);

    /// <summary>False when the build carries no key, so downloads can't be verified.</summary>
    public bool CanVerify => !string.IsNullOrWhiteSpace(publicKey);

    private string ArchiveName(string version) => $"WallpaperSwitcher-{version}-{runtimeId}.zip";

    /// <summary>The latest released version if it is newer than this one, else null.</summary>
    public async Task<string?> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (!IsRelease)
        {
            return null;
        }

        using var response = await http.GetAsync(LatestApi, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw SourceException.Answered("GitHub", response.StatusCode);
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var tag = document.RootElement.TryGetProperty("tag_name", out var name) ? name.GetString() : null;
        return tag is ['v', .. var version] && IsNewer(version) ? version : null;
    }

    /// <summary>Downloads and verifies a release, ready to install.</summary>
    public async Task DownloadAsync(string version, CancellationToken cancellationToken = default)
    {
        if (!CanVerify || !IsNewer(version))
        {
            throw new SourceException("This update can't be verified.");
        }

        if (Verified(version) is not null)
        {
            return;
        }

        // The client's own timeout doesn't cover reading the body, so give up when nothing arrives.
        var patience = stallTimeout ?? TimeSpan.FromMinutes(2);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Built under another name, so an interrupted download is never mistaken for a finished one.
        var partial = Path.Combine(folder, "partial");
        Delete(folder);
        Directory.CreateDirectory(partial);
        foreach (var file in new[] { "SHA256SUMS", "SHA256SUMS.sig", ArchiveName(version) })
        {
            stall.CancelAfter(patience);
            using var response = await http.GetAsync($"{Downloads}v{version}/{file}", HttpCompletionOption.ResponseHeadersRead, stall.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw SourceException.Answered("GitHub", response.StatusCode);
            }

            await using var source = await response.Content.ReadAsStreamAsync(stall.Token);
            await using var target = File.Create(Path.Combine(partial, file));
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, stall.Token)) > 0)
            {
                if ((total += read) > MaxArchiveBytes)
                {
                    throw new SourceException("The update is too large.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                stall.CancelAfter(patience);
            }
        }

        if (!Verify(partial, version))
        {
            Delete(folder);
            throw new SourceException("The update failed verification.");
        }

        Directory.Move(partial, Path.Combine(folder, version));
    }

    /// <summary>The newest downloaded version that still verifies, or null.</summary>
    public (string Version, string Archive)? Staged()
    {
        if (!IsRelease || !CanVerify || !Directory.Exists(folder))
        {
            return null;
        }

        var version = Directory.GetDirectories(folder)
            .Select(d => Path.GetFileName(d))
            .Where(IsNewer)
            .OrderByDescending(Parse)
            .FirstOrDefault();
        return version is not null && Verified(version) is { } archive ? (version, archive) : null;
    }

    /// <summary>Throws away anything downloaded, as far as it can.</summary>
    public void Discard()
    {
        try
        {
            Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Kept beside the download folder, so discarding doesn't forget it.
    private string FailedPath => folder + "-failed.txt";

    /// <summary>Remembers a version that wouldn't install, so it isn't fetched over and over.</summary>
    public void MarkFailed(string version)
    {
        try
        {
            File.WriteAllText(FailedPath, version);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public bool HasFailed(string version)
    {
        try
        {
            return File.Exists(FailedPath) && File.ReadAllText(FailedPath) == version;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string? Verified(string version)
    {
        var directory = Path.Combine(folder, version);
        return Verify(directory, version) ? Path.Combine(directory, ArchiveName(version)) : null;
    }

    private bool Verify(string directory, string version)
    {
        var archive = Path.Combine(directory, ArchiveName(version));
        var sums = Path.Combine(directory, "SHA256SUMS");
        var signature = sums + ".sig";
        if (!File.Exists(archive) || !File.Exists(sums) || !File.Exists(signature))
        {
            return false;
        }

        var list = File.ReadAllBytes(sums);
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKey);
        if (!key.VerifyData(list, File.ReadAllBytes(signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
        {
            return false;
        }

        // The file name carries the version, so an older signed release can't be passed off as this one.
        using var stream = File.OpenRead(archive);
        var expected = $"{Convert.ToHexStringLower(SHA256.HashData(stream))}  {ArchiveName(version)}";
        return Encoding.UTF8.GetString(list).Split('\n').Any(line => line.TrimEnd('\r') == expected);
    }

    private bool IsNewer(string version) => Parse(version) is { } other && Parse(currentVersion) is { } current && other > current;

    // Only digits and dots, so a version is always safe to use in a path or address.
    private static Version? Parse(string version) =>
        version.All(c => char.IsAsciiDigit(c) || c == '.') && Version.TryParse(version, out var parsed) ? parsed : null;

    private static void Delete(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
