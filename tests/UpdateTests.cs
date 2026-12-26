using Xunit;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using AirPodsTray;

public sealed class UpdateTests : IDisposable
{
    private static readonly string[] Files =
    [
        "AirPodsTray.exe", "LICENSE", "licenses/third-party.md", "licenses/dotnet-LICENSE.txt",
        "licenses/dotnet-THIRD-PARTY-NOTICES.txt", "licenses/windowsdesktop-LICENSE.txt"
    ];
    private const string Settings = "KeepAwake=True\nCheckForUpdates=False\n";
    private readonly string _root = Directory.CreateTempSubdirectory("AirPodsTray-test-").FullName;
    private static readonly Version Current = new(DiagnosticSnapshot.Version.Split('-')[0]);

    private static string Manifest(string tag = "v1.2.0", bool draft = false, bool pre = false,
        string? url = null, string? sha = null, int size = 120, int copies = 1)
    {
        string name = $"AirPodsTray-{tag}-win-x64.zip";
        var asset = new
        {
            name, state = "uploaded", size,
            browser_download_url = url ?? $"https://github.com/kouki-arc/AirPodsTray/releases/download/{tag}/{name}",
            digest = sha ?? "sha256:" + new string('b', 64)
        };
        return JsonSerializer.Serialize(new
        {
            tag_name = tag, draft, prerelease = pre, assets = Enumerable.Repeat(asset, copies).ToArray()
        });
    }

    [Theory]
    [InlineData("1.1.99", true)]
    [InlineData("1.2.0", false)]
    [InlineData("1.2.0+abc", false)]
    [InlineData("1.2.0-rc.2", true)]
    [InlineData("1.2.1-rc.1", false)]
    [InlineData("1.10.0", false)]
    public void ComparesVersionsNumerically(string current, bool newer)
    {
        Assert.Equal(newer, UpdateRelease.Parse(Manifest(), current) != null);
    }

    [Fact]
    public void IgnoresDraftsAndPreviewBuilds()
    {
        Assert.Null(UpdateRelease.Parse(Manifest(draft: true), "1.0.0"));
        Assert.Null(UpdateRelease.Parse(Manifest("v1.3.0-rc.9", pre: true), "1.0.0"));
    }

    [Theory]
    [InlineData("v1.2.3.4")]
    [InlineData("v1.02.0")]
    [InlineData("v1.2")]
    [InlineData("1.2.0")]
    [InlineData("v1.2.3/other")]
    [InlineData("v1.2.0-rc.1")]
    public void RejectsMalformedVersions(string tag) =>
        Assert.Throws<InvalidDataException>(() => UpdateRelease.Parse(Manifest(tag), "1.0.0"));

    [Fact]
    public void OnlyAcceptsSingleBoundedAssetFromProjectWithDigest()
    {
        foreach (var json in new[] { Manifest(copies: 2), Manifest(copies: 0), Manifest(sha: "sha256:1234"),
            Manifest(url: "https://example.org/wrong.zip"), Manifest(size: 0), Manifest(size: int.MaxValue),
            Manifest(sha: "sha256:" + new string('z', 64)) })
            Assert.Throws<InvalidDataException>(() => UpdateRelease.Parse(json, "1.0.0"));
    }

    [Fact]
    public void AutomaticCheckPreferenceSurvivesRestartAndOldSettingsStillLoad()
    {
        var old = AppSettings.Parse(["AutoPause=False", "KeepAwake=True"]);
        Assert.True(old.CheckForUpdates);
        old.CheckForUpdates = false;
        var loaded = AppSettings.Parse(old.Format());
        Assert.False(loaded.CheckForUpdates);
        Assert.False(loaded.AutoPause);
        Assert.True(loaded.KeepAwake);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Requests++;
            Assert.Null(message.Headers.Authorization);
            Assert.Null(message.Headers.Referrer);
            return Task.FromResult(send(message));
        }
    }

    [Fact]
    public async Task CheckingReadsMetadataOnceWithoutFetchingZip()
    {
        var network = new Stub(request =>
        {
            Assert.Equal("https://api.github.com/repos/kouki-arc/AirPodsTray/releases/latest", request.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new StringContent(Manifest()) };
        });
        using var client = new UpdateClient(network);
        var result = await client.CheckAsync("1.0.0", default);
        Assert.Equal(new Version(1, 2, 0), result!.Version);
        Assert.Equal(1, network.Requests);
    }

    [Theory]
    [InlineData("https://github.com.example.org/file")]
    [InlineData("https://release-assets.githubusercontent.com.example.org/file")]
    [InlineData("http://release-assets.githubusercontent.com/file")]
    [InlineData("https://release-assets.githubusercontent.com:81/file")]
    public async Task BlocksOtherDownloadHostsAndPlainHttp(string location)
    {
        var network = new Stub(_ => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } });
        using var client = new UpdateClient(network);
        var offer = UpdateRelease.Parse(Manifest(), "1.0.0")!;
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(offer, _root, null, default));
        Assert.Equal(1, network.Requests);
    }

    public UpdateTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "licenses"));
        foreach (var name in Files) File.WriteAllText(Path.Combine(_root, name), "original");
        File.WriteAllText(Path.Combine(_root, "settings.ini"), Settings);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private void OriginalIntact()
    {
        foreach (var name in Files) Assert.Equal("original", File.ReadAllText(Path.Combine(_root, name)));
        Assert.Equal(Settings, File.ReadAllText(Path.Combine(_root, "settings.ini")));
        Assert.Single(Directory.GetDirectories(_root));
    }

    private static byte[] Zip(string? extra = null, string? omit = null, bool link = false)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("AirPodsTray/");
            archive.CreateEntry("AirPodsTray/licenses/");
            foreach (var name in Files)
            {
                if (name == omit) continue;
                var entry = archive.CreateEntry("AirPodsTray/" + name);
                if (link) entry.ExternalAttributes = unchecked((int)0xa1ff0000);
                using var output = entry.Open();
                if (name == "AirPodsTray.exe") output.Write(File.ReadAllBytes(typeof(TrayApp).Assembly.Location));
                else output.Write("new"u8);
            }
            if (extra != null) archive.CreateEntry(extra).Open().Dispose();
        }
        return stream.ToArray();
    }

    private static UpdateRelease For(byte[] zip) =>
        new(Current, zip.Length, Convert.ToHexString(SHA256.HashData(zip)));

    private static UpdateClient Serve(byte[] zip) => new(new Stub(message =>
        message.RequestUri!.Host == "github.com" ?
            new HttpResponseMessage(HttpStatusCode.Found)
            { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/test") } } :
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) }));

    [Theory]
    [InlineData("AirPodsTray/../settings.ini")]
    [InlineData("AirPodsTray/settings.ini")]
    [InlineData("AirPodsTray/LICENSE")]
    [InlineData("AirPodsTray/LICENSE:extra")]
    [InlineData("AirPodsTray/extra")]
    [InlineData("AirPodsTray\\other.exe")]
    public async Task RejectsUnexpectedOrDuplicateFiles(string extra)
    {
        var bytes = Zip(extra);
        using var client = Serve(bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(For(bytes), _root, null, default));
        OriginalIntact();
    }

    [Fact]
    public async Task BadHashWrongVersionMissingFilesLinksTruncationAndCancellationNeverInstall()
    {
        var bytes = Zip();
        using var client = Serve(bytes);
        var release = For(bytes);
        foreach (var bad in new[] { release with { Size = bytes.Length + 1 },
            release with { Sha256 = new string('0', 64) }, release with { Version = new Version(99, 99, 99) } })
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(bad, _root, null, default));
        foreach (var bad in new[] { Zip(omit: "LICENSE"), Zip(link: true) })
        {
            using var server = Serve(bad);
            await Assert.ThrowsAsync<InvalidDataException>(() => server.DownloadAsync(For(bad), _root, null, default));
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.DownloadAsync(release, _root, null, new CancellationToken(true)));
        OriginalIntact();
    }

    [Fact]
    public async Task ReplacesOnlySixFilesAndKeepsSettings()
    {
        var bytes = Zip();
        using var client = Serve(bytes);
        int starts = 0;
        using (var package = await client.DownloadAsync(For(bytes), _root, null, default))
        {
            Assert.Equal("original", File.ReadAllText(Path.Combine(_root, "LICENSE")));
            package.Install((exe, _) =>
            {
                Assert.Equal(Path.Combine(_root, "AirPodsTray.exe"), exe);
                Assert.Equal(File.ReadAllBytes(typeof(TrayApp).Assembly.Location), File.ReadAllBytes(exe));
                starts++;
            });
        }
        Assert.Equal(1, starts);
        Assert.Equal("new", File.ReadAllText(Path.Combine(_root, "LICENSE")));
        Assert.Equal(Settings, File.ReadAllText(Path.Combine(_root, "settings.ini")));
        Assert.Single(Directory.GetDirectories(_root));
    }

    [Fact]
    public async Task StartupFailureRestoresAllOldFiles()
    {
        var bytes = Zip();
        using var client = Serve(bytes);
        using (var package = await client.DownloadAsync(For(bytes), _root, null, default))
            Assert.Throws<IOException>(() => package.Install((_, _) => throw new IOException("failed startup")));
        OriginalIntact();
    }

    [Fact]
    public async Task LockedExecutableRestoresAlreadyReplacedNotices()
    {
        var bytes = Zip();
        using var client = Serve(bytes);
        using (var package = await client.DownloadAsync(For(bytes), _root, null, default))
        using (File.Open(Path.Combine(_root, "AirPodsTray.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Record.Exception(() => package.Install((_, _) => Assert.Fail("Unexpected launch")));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        OriginalIntact();
    }
}
