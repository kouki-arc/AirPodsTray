using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace AirPodsTray;

/// <summary>僅接受原始儲存庫正式版的免安裝包。下載網址用已驗證的版本組成。</summary>
internal sealed record UpdateRelease(Version Version, long Size, string Sha256)
{
    internal const string Repository = "kouki-arc/AirPodsTray";
    internal const string Latest = $"https://api.github.com/repos/{Repository}/releases/latest";
    internal string Url => AssetUrl(Version);
    private static string FileName(Version v) => $"AirPodsTray-v{v}-win-x64.zip";
    private static string AssetUrl(Version v) =>
        $"https://github.com/{Repository}/releases/download/v{v}/{FileName(v)}";

    internal static UpdateRelease? Parse(string json, string current)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 24 });
        var release = doc.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
            return null;
        var tag = release.GetProperty("tag_name").GetString();
        if (tag is not ['v', ..] || !Version.TryParse(tag[1..], out var v) ||
            v.Build < 0 || v.Revision >= 0 || $"v{v}" != tag)
            throw new InvalidDataException("無法辨識發行版本。");
        var local = Version.Parse(current.Split('-', '+')[0]);
        if (v < local || (v == local && !current.Split('+')[0].Contains('-'))) return null;

        var matches = release.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == FileName(v)).ToArray();
        if (matches.Length != 1) throw new InvalidDataException("找不到唯一的 Windows x64 免安裝包。");
        var asset = matches[0];
        var size = asset.GetProperty("size").GetInt64();
        var digest = asset.GetProperty("digest").GetString();
        if (asset.GetProperty("browser_download_url").GetString() != AssetUrl(v) ||
            asset.GetProperty("state").GetString() != "uploaded" || size is <= 0 or > 128 * 1024 * 1024 ||
            digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
            !digest[7..].All(char.IsAsciiHexDigit))
            throw new InvalidDataException("更新包的來源、大小或 SHA-256 不符。");
        return new UpdateRelease(v, size, digest[7..]);
    }
}

internal sealed class UpdateClient : IDisposable
{
    private readonly HttpClient _http;
    internal UpdateClient(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 1024 * 1024
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AirPodsTray");
    }

    internal async Task<UpdateRelease?> CheckAsync(string current, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        using var reply = await _http.GetAsync(UpdateRelease.Latest, limit.Token).ConfigureAwait(false);
        if (reply.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidDataException("目前找不到公開的正式版，請稍後再試。");
        reply.EnsureSuccessStatusCode();
        return UpdateRelease.Parse(await reply.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false), current);
    }

    internal async Task<UpdatePackage> DownloadAsync(UpdateRelease release, string directory,
        IProgress<int>? progress, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        var ct = limit.Token;
        using var first = await _http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        using var redirected = first.StatusCode is HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect
            ? await FollowGitHubRedirect(first.Headers.Location, ct).ConfigureAwait(false) : null;
        var reply = redirected ?? first;
        if (reply.StatusCode != HttpStatusCode.OK ||
            (reply.Content.Headers.ContentLength is long length && length != release.Size))
            throw new InvalidDataException("下載失敗或更新包大小不符。");

        await using var input = await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var zip = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        var buffer = new byte[81920];
        int previous = -1;
        while (true)
        {
            int read = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            if (zip.Position + read > release.Size) throw new InvalidDataException("更新包超過預期大小。");
            await zip.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            int percent = (int)(zip.Position * 100 / release.Size);
            if (percent != previous) progress?.Report(previous = percent);
        }
        if (zip.Length != release.Size) throw new InvalidDataException("更新包下載不完整。");
        zip.Position = 0;
        var hash = await SHA256.HashDataAsync(zip, ct).ConfigureAwait(false);
        if (!Convert.ToHexString(hash).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新包的 SHA-256 不符，已取消安裝。");
        zip.Position = 0;
        return await UpdatePackage.PrepareAsync(zip, directory, release.Version, ct).ConfigureAwait(false);
    }

    private Task<HttpResponseMessage> FollowGitHubRedirect(Uri? target, CancellationToken token)
    {
        if (target is not { IsAbsoluteUri: true, Scheme: "https", Port: 443, UserInfo.Length: 0 } ||
            target.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or
                "github-releases.githubusercontent.com"))
            throw new InvalidDataException("下載重新導向的網址不在允許清單內。");
        return _http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, token);
    }

    public void Dispose() => _http.Dispose();
}
