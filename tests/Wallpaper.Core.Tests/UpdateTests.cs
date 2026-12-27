using System.Net;
using System.Security.Cryptography;
using System.Text;
using Wallpaper.Core;
using Wallpaper.Core.Updates;

namespace Wallpaper.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Name = "WallpaperSwitcher-2026.12.27-osx-arm64.zip";

    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Dictionary<string, byte[]> _release = [];

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Updater Create(string current = "2026.12.26", string tag = "v2026.12.27", string? publicKey = null)
    {
        var http = new HttpClient(new FakeHandler(request =>
        {
            var file = Path.GetFileName(request.RequestUri!.AbsolutePath);
            var content = request.RequestUri.Host == "api.github.com"
                ? new StringContent($$"""{"tag_name":"{{tag}}"}""")
                : _release.TryGetValue(file, out var bytes) ? new ByteArrayContent(bytes) : (HttpContent?)null;
            return content is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        return new Updater(http, publicKey ?? _key.ExportSubjectPublicKeyInfoPem(), "osx-arm64", current, Path.Combine(_root, "updates"));
    }

    private void Publish(string listedName = Name)
    {
        byte[] archive = [1, 2, 3];
        var sums = Encoding.UTF8.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(archive))}  {listedName}\n");
        _release[Name] = archive;
        _release["SHA256SUMS"] = sums;
        _release["SHA256SUMS.sig"] = _key.SignData(sums, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    [Theory]
    [InlineData("2026.12.26", "v2026.12.27", "2026.12.27")]
    [InlineData("2026.12.26", "v2026.12.26.2", "2026.12.26.2")]
    [InlineData("2026.12.26", "v2026.12.26", null)]
    [InlineData("2026.12.26", "v2026.01.01", null)]
    [InlineData("2026.12.26", "v../../evil", null)]
    [InlineData("0.0.0", "v2026.12.27", null)]
    public async Task Offers_only_newer_releases(string current, string tag, string? expected) =>
        Assert.Equal(expected, await Create(current, tag).CheckAsync(TestContext.Current.CancellationToken));

    [Fact]
    public async Task Stages_a_signed_download()
    {
        Publish();
        var updater = Create();

        await updater.DownloadAsync("2026.12.27");

        Assert.Equal("2026.12.27", updater.Staged()?.Version);
    }

    [Fact]
    public async Task Rejects_a_changed_archive()
    {
        Publish();
        _release[Name] = [9];

        await AssertRejected(Create());
    }

    [Fact]
    public async Task Rejects_another_key()
    {
        Publish();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        await AssertRejected(Create(publicKey: other.ExportSubjectPublicKeyInfoPem()));
    }

    [Fact]
    public async Task Rejects_an_older_release_passed_off_as_new()
    {
        Publish("WallpaperSwitcher-2026.01.01-osx-arm64.zip");

        await AssertRejected(Create());
    }

    [Fact]
    public async Task An_interrupted_download_is_not_staged()
    {
        Publish();
        _release.Remove(Name);
        var updater = Create();

        await Assert.ThrowsAsync<SourceException>(() => updater.DownloadAsync("2026.12.27"));

        Assert.Null(updater.Staged());
    }

    [Fact]
    public async Task A_stalled_download_gives_up()
    {
        var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Stalled()) }));
        var updater = new Updater(http, _key.ExportSubjectPublicKeyInfoPem(), "osx-arm64", "2026.12.26",
            Path.Combine(_root, "updates"), TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => updater.DownloadAsync("2026.12.27"));
    }

    [Fact]
    public async Task A_staged_archive_changed_on_disk_is_refused()
    {
        Publish();
        var updater = Create();
        await updater.DownloadAsync("2026.12.27");

        File.WriteAllBytes(updater.Staged()!.Value.Archive, [9]);

        Assert.Null(updater.Staged());
        Assert.Null(Create(current: "2026.12.27").Staged());
    }

    [Fact]
    public void A_failed_version_is_remembered_after_discarding()
    {
        var updater = Create();
        updater.MarkFailed("2026.12.27");
        updater.Discard();

        Assert.True(updater.HasFailed("2026.12.27"));
        Assert.False(updater.HasFailed("2026.12.28"));
    }

    [Fact]
    public void Cleaning_up_keeps_the_old_copy_when_nothing_is_installed()
    {
        var target = Path.Combine(_root, "installed");
        File.WriteAllText(target + ".update-old", "old");

        CreateInstaller(target, "2").Confirm();

        Assert.True(File.Exists(target + ".update-old"));
    }

    [Fact]
    public void The_committed_public_key_loads()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "packaging", "update-key.pub.pem")))
        {
            folder = folder.Parent;
        }

        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(Path.Combine(folder!.FullName, "packaging", "update-key.pub.pem")));
        Assert.Equal(256, key.KeySize);
    }

    private sealed class Stalled : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override bool CanSeek => false;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_previous_app_can_be_put_back(bool swapping)
    {
        var target = Path.Combine(_root, "installed");
        File.WriteAllText(target, "old");
        Action<string, string>? exchange = swapping
            ? (a, b) => { File.Move(a, a + ".t"); File.Move(b, a); File.Move(a + ".t", b); }
            : null;
        var installer = new Installer(target, "app", "app",
            (_, folder) => File.WriteAllText(Path.Combine(folder, "app"), "new"), _ => "2", exchange);
        installer.Install("archive", "2");

        Assert.True(installer.RollBack());

        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFileSystemEntries(_root));
        Assert.False(installer.RollBack());
    }

    [Fact]
    public void A_new_version_that_never_stays_up_runs_out_of_chances()
    {
        var probation = new Probation(Path.Combine(_root, "new.txt"));
        probation.Begin("2");

        for (var start = 0; start < 3; start++)
        {
            Assert.False(probation.StartFailsTooOften("2"));
        }

        Assert.True(probation.StartFailsTooOften("2"));
        probation.End();
        Assert.False(probation.StartFailsTooOften("2"));
    }

    [Fact]
    public void Updating_an_unproven_version_keeps_the_copy_from_before_it()
    {
        var target = Path.Combine(_root, "installed");
        File.WriteAllText(target, "bad");
        File.WriteAllText(target + ".update-old", "good");

        CreateInstaller(target, "3").Install("archive", "3", keepPrevious: true);

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal("good", File.ReadAllText(target + ".update-old"));
    }

    private static async Task AssertRejected(Updater updater)
    {
        await Assert.ThrowsAsync<SourceException>(() => updater.DownloadAsync("2026.12.27"));
        Assert.Null(updater.Staged());
    }

    private Installer CreateInstaller(string target, string reportedVersion, string payload = "app") =>
        new(target, payload, payload, (_, folder) => File.WriteAllText(Path.Combine(folder, "app"), "new"), _ => reportedVersion);

    [Fact]
    public void Replaces_the_installed_app()
    {
        var target = Path.Combine(_root, "installed");
        File.WriteAllText(target, "old");
        var installer = CreateInstaller(target, "2");

        installer.Install("archive", "2");
        installer.CleanUp();
        installer.Confirm();

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFileSystemEntries(_root));
    }

    [Theory]
    [InlineData("1", "app")]
    [InlineData("2", "missing")]
    public void A_failed_install_keeps_the_old_app(string reportedVersion, string payload)
    {
        var target = Path.Combine(_root, "installed");
        File.WriteAllText(target, "old");

        Assert.ThrowsAny<Exception>(() => CreateInstaller(target, reportedVersion, payload).Install("archive", "2"));

        Assert.Equal("old", File.ReadAllText(target));
    }

    [Theory]
    [InlineData("/Applications/Wallpaper Switcher.app/Contents/MacOS/WallpaperSwitcher", true, "/Applications/Wallpaper Switcher.app")]
    [InlineData("/home/me/publish/WallpaperSwitcher", true, null)]
    [InlineData("/apps/WallpaperSwitcher.exe", false, "/apps/WallpaperSwitcher.exe")]
    [InlineData("/usr/bin/dotnet", false, null)]
    public void Knows_what_an_installed_copy_is(string executable, bool mac, string? expected) =>
        Assert.Equal(expected?.Replace('/', Path.DirectorySeparatorChar), Installer.Target(executable.Replace('/', Path.DirectorySeparatorChar), mac));
}
