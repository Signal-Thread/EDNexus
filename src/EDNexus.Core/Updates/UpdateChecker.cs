using System.Diagnostics;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EDNexus.Core.Updates;

/// <summary>Operating system family the updater is running on; only Windows self-installs.</summary>
public enum UpdatePlatform { Windows, MacOS, Linux }

/// <summary>Outcome class of an update check.</summary>
public enum UpdateStatus
{
    /// <summary>The running version is the latest (or newer).</summary>
    UpToDate,
    /// <summary>A verified installer was downloaded and is ready to run.</summary>
    Downloaded,
    /// <summary>A newer release exists but this platform updates through its package manager / Flatpak.</summary>
    AvailableManualInstall,
    /// <summary>A newer release exists but its installer is not validly signed by a trusted release key, so nothing is offered for install.</summary>
    Unverified,
    /// <summary>A newer release exists but publishes no installer for this platform.</summary>
    NoInstaller,
    /// <summary>The check itself failed (network, API, malformed data).</summary>
    Failed,
}

/// <summary>
/// Result of <see cref="UpdateChecker.CheckAsync"/>. <see cref="Path"/>, <see cref="Sha256"/> and
/// <see cref="Signature"/> are set only for <see cref="UpdateStatus.Downloaded"/>: the installer at
/// <see cref="Path"/> was verified against <see cref="Signature"/> (and must be re-verified with
/// <see cref="ReleaseSignature.OpenVerified(string, ReadOnlySpan{byte}, IEnumerable{string})"/> right before it is launched).
/// </summary>
public sealed record UpdateCheckResult(UpdateStatus Status, string Message, string? Version = null, string? Path = null, string? Sha256 = null, byte[]? Signature = null);

/// <summary>One downloadable file attached to a release.</summary>
internal sealed record ReleaseAsset(string Name, Uri Url);

/// <summary>
/// GitHub Releases updater core: finds the latest release, and (on Windows only) downloads the
/// installer into a fresh, private per-check directory and offers it only if it carries a valid
/// <c>&lt;installer&gt;.sig</c> made with a release-signing key compiled into this build.
/// <para>
/// <b>Trust model.</b> The signature (see <see cref="ReleaseSignature"/>) proves the installer was signed
/// by whoever holds the release private key (the CI secret), not merely that it arrived intact: someone who
/// can edit the GitHub release but does not have that key cannot get an installer offered. Everything fails
/// closed: no trusted key in the build, no <c>.sig</c>, a bad signature, or an installer whose (signed)
/// name does not carry a newer version than the running one all mean nothing is offered.
/// </para>
/// Instance-based with an injectable <see cref="HttpClient"/> so it is unit-testable; the app uses one
/// shared instance (see <c>AutoUpdateService</c>).
/// </summary>
public sealed class UpdateChecker
{
    /// <summary>Default upper bound on an installer download (the self-contained build is ~100 MB).</summary>
    public const long DefaultMaxInstallerBytes = 500L * 1024 * 1024;

    private const long MaxMetadataBytes = 8L * 1024 * 1024;
    private static readonly Uri GitHubBase = new("https://github.com");
    private static readonly Regex InstallerName = new(@"^EDNexus-(?<v>[0-9A-Za-z._+\-]+)-setup\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly HttpClient _http;
    private readonly SemVer _current;
    private readonly UpdatePlatform _platform;
    private readonly string _downloadDir;
    private readonly string _repo;
    private readonly TimeSpan _retryDelay;
    private readonly long _maxInstallerBytes;
    private readonly IReadOnlyList<string> _trustedKeys;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <param name="http">Client used for every request (headers are set per request, never on the client).</param>
    /// <param name="current">The running app's version.</param>
    /// <param name="platform">Platform to pick an installer for.</param>
    /// <param name="downloadDir">Per-user, app-specific directory; each check downloads into a fresh, randomly named, private subdirectory of it.</param>
    /// <param name="repo"><c>owner/name</c> of the GitHub repository.</param>
    /// <param name="retryDelay">Pause before the single retry of a transient API failure.</param>
    /// <param name="maxInstallerBytes">Refuse installers larger than this.</param>
    /// <param name="trustedKeys">Accepted release-signing public keys (SPKI, base64); defaults to <see cref="ReleaseSigningKeys.Trusted"/>.</param>
    public UpdateChecker(HttpClient http, SemVer current, UpdatePlatform platform, string downloadDir,
        string repo = "Signal-Thread/EDNexus", TimeSpan? retryDelay = null, long maxInstallerBytes = DefaultMaxInstallerBytes,
        IReadOnlyList<string>? trustedKeys = null)
    {
        _http = http;
        _current = current;
        _platform = platform;
        _downloadDir = downloadDir;
        _repo = repo;
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
        _maxInstallerBytes = maxInstallerBytes;
        _trustedKeys = trustedKeys ?? ReleaseSigningKeys.Trusted;
    }

    /// <summary>The release-signing public keys this checker accepts.</summary>
    public IReadOnlyList<string> TrustedKeys => _trustedKeys;

    /// <summary>
    /// Checks for a newer release and (Windows) downloads and verifies its installer. Concurrent calls are
    /// serialised so two checks never write the same file.
    /// </summary>
    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await CheckCoreAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Trace.TraceWarning($"AutoUpdate check failed: {ex}");
            return new UpdateCheckResult(UpdateStatus.Failed, $"Update check failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<UpdateCheckResult> CheckCoreAsync(CancellationToken ct)
    {
        var release = await FetchLatestReleaseAsync(ct).ConfigureAwait(false);
        if (release.Error is not null)
            return new UpdateCheckResult(UpdateStatus.Failed, release.Error);

        var tag = release.Tag!;
        if (!SemVer.TryParse(tag, out var latest))
            return new UpdateCheckResult(UpdateStatus.Failed, $"Unrecognised release version '{tag}'");

        if (!(latest > _current))
        {
            Trace.TraceInformation($"AutoUpdate: already up to date (current={_current}, latest={latest}) - skipping download.");
            return new UpdateCheckResult(UpdateStatus.UpToDate, $"Already up to date ({tag})", tag);
        }

        if (_platform != UpdatePlatform.Windows)
        {
            // Linux builds ship as a Flatpak / tarball and macOS has no published installer: updating is the
            // package manager's (or the user's) job, so we only report that something newer exists.
            var how = _platform == UpdatePlatform.Linux
                ? "update through your package manager or Flatpak"
                : "download it from the GitHub releases page";
            return new UpdateCheckResult(UpdateStatus.AvailableManualInstall, $"Update {tag} is available: {how}.", tag);
        }

        var installer = release.Assets.FirstOrDefault(a => InstallerName.IsMatch(a.Name));
        if (installer is null)
            return new UpdateCheckResult(UpdateStatus.NoInstaller, $"Update {tag} is available but has no Windows installer", tag);

        // The signature covers the installer's name, and the name carries its version: judge the downgrade
        // check on that signed version too, not only on the (unsigned) release tag.
        if (!SemVer.TryParse(InstallerName.Match(installer.Name).Groups["v"].Value, out var installerVersion) || !(installerVersion > _current))
            return Unverified(tag, "its installer is not a newer version than this one");

        if (!ReleaseSigningKeys.AnyUsable(_trustedKeys))
            return Unverified(tag, "this build has no release-signing key configured");

        var sigAsset = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, installer.Name + ReleaseSignature.SignatureSuffix, StringComparison.OrdinalIgnoreCase));
        if (sigAsset is null)
            return Unverified(tag, "no signature was published with the release");

        byte[]? signature;
        try
        {
            signature = await DownloadSmallAsync(sigAsset.Url, ReleaseSignature.MaxSignatureBytes, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Trace.TraceWarning($"AutoUpdate: signature download failed: {ex.Message}");
            signature = null;
        }
        if (signature is null || signature.Length == 0)
            return Unverified(tag, "its signature could not be read");

        CreatePrivateDirectory(_downloadDir);

        // Reuse an earlier verified download instead of fetching ~100 MB on every launch.
        var reused = FindVerifiedDownload(installer.Name, signature);
        if (reused is not null)
        {
            PruneDownloadDir(keepDir: Path.GetDirectoryName(reused.Value.Path)!);
            Trace.TraceInformation($"AutoUpdate: reusing verified download {reused.Value.Path}");
            return Downloaded(tag, reused.Value.Path, reused.Value.Sha256, signature);
        }

        // A fresh, unpredictable, private directory per download: nothing else knows (or can pre-create) the path.
        var runDir = NewRunDirectory();
        PruneDownloadDir(keepDir: runDir);
        var dest = Path.Combine(runDir, installer.Name);
        try
        {
            var ok = await DownloadToFileAsync(installer.Url, dest, ct).ConfigureAwait(false);
            if (!ok)
            {
                TryDeleteDir(runDir);
                return new UpdateCheckResult(UpdateStatus.Failed, $"Update {tag} could not be downloaded", tag);
            }
        }
        catch
        {
            TryDeleteDir(runDir);
            throw;
        }

        byte[] sha;
        using (var verified = ReleaseSignature.OpenVerified(dest, signature, _trustedKeys, out sha))
        {
            if (verified is null)
            {
                TryDeleteDir(runDir);
                Trace.TraceWarning($"AutoUpdate: signature check failed for {installer.Name}; download discarded");
                return Unverified(tag, "the download is not validly signed");
            }
        }

        Trace.TraceInformation($"EDNexus update downloaded and signature-verified: {dest}");
        return Downloaded(tag, dest, sha, signature);
    }

    private static UpdateCheckResult Downloaded(string tag, string path, byte[] sha256, byte[] signature)
        => new(UpdateStatus.Downloaded, $"Update {tag} downloaded and verified", tag, path, Convert.ToHexStringLower(sha256), signature);

    private static UpdateCheckResult Unverified(string tag, string reason)
        => new(UpdateStatus.Unverified, $"Update {tag} could not be verified ({reason}). It was not installed.", tag);

    /// <summary>An earlier check's installer, in one of our run directories, that still verifies.</summary>
    private (string Path, byte[] Sha256)? FindVerifiedDownload(string installerName, byte[] signature)
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(_downloadDir))
            {
                var candidate = Path.Combine(dir, installerName);
                if (!File.Exists(candidate)) continue;
                using var fs = ReleaseSignature.OpenVerified(candidate, signature, _trustedKeys, out var sha);
                if (fs is not null) return (candidate, sha);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    // ---- release discovery ------------------------------------------------------------------

    private sealed record ReleaseInfo(string? Tag, IReadOnlyList<ReleaseAsset> Assets, string? Error);

    private static ReleaseInfo Fail(string error) => new(null, Array.Empty<ReleaseAsset>(), error);

    private async Task<ReleaseInfo> FetchLatestReleaseAsync(CancellationToken ct)
    {
        var apiUrl = new Uri($"https://api.github.com/repos/{_repo}/releases/latest");
        // Anonymous only: the repo is public, and a stale ambient GITHUB_TOKEN would 401 (and leak to GitHub for nothing).
        var resp = await GetAsync(apiUrl, json: true, ct).ConfigureAwait(false);
        Trace.TraceInformation($"AutoUpdate: API response {(int)resp.StatusCode} {resp.StatusCode}");

        // A transient failure (5xx) gets one retry before we give up.
        if (!resp.IsSuccessStatusCode && !IsFallbackStatus(resp.StatusCode))
        {
            resp.Dispose();
            await Task.Delay(_retryDelay, ct).ConfigureAwait(false);
            resp = await GetAsync(apiUrl, json: true, ct).ConfigureAwait(false);
            Trace.TraceInformation($"AutoUpdate: retry response {(int)resp.StatusCode} {resp.StatusCode}");
        }

        using (resp)
        {
            if (resp.IsSuccessStatusCode)
                return await ParseApiReleaseAsync(resp, ct).ConfigureAwait(false);

            if (IsFallbackStatus(resp.StatusCode))
            {
                Trace.TraceWarning($"AutoUpdate: API returned {(int)resp.StatusCode}; falling back to HTML parsing of the releases page.");
                return await FetchFromHtmlAsync(ct).ConfigureAwait(false);
            }
            return Fail($"Update server returned {(int)resp.StatusCode} {resp.StatusCode}");
        }
    }

    // 404 (restricted API), 403/429 (rate limited): the public releases page still works.
    private static bool IsFallbackStatus(HttpStatusCode code)
        => code is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests;

    private async Task<ReleaseInfo> ParseApiReleaseAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var bytes = await ReadCappedAsync(resp, MaxMetadataBytes, ct).ConfigureAwait(false);
        if (bytes is null) return Fail("Release metadata was too large");

        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag))
            return Fail("Release has no tag");

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in arr.EnumerateArray())
            {
                if (!a.TryGetProperty("name", out var n) || n.GetString() is not { Length: > 0 } name) continue;
                if (!a.TryGetProperty("browser_download_url", out var u) || u.GetString() is not { } url) continue;
                if (!TryValidateAssetUrl(url, tag, out var uri)) continue;
                assets.Add(new ReleaseAsset(name, uri));
            }
        }
        return new ReleaseInfo(tag, assets, null);
    }

    private async Task<ReleaseInfo> FetchFromHtmlAsync(CancellationToken ct)
    {
        using var page = await GetAsync(new Uri($"https://github.com/{_repo}/releases/latest"), json: false, ct).ConfigureAwait(false);
        Trace.TraceInformation($"AutoUpdate: HTML page response {(int)page.StatusCode} {page.StatusCode}");
        if (!page.IsSuccessStatusCode)
            return Fail($"Releases page returned {(int)page.StatusCode} {page.StatusCode}");

        // "releases/latest" redirects to "releases/tag/vX.Y.Z", the only place the fallback can read the version from.
        var tag = ExtractTagFromUrl(page.RequestMessage?.RequestUri?.ToString());
        if (tag is null)
            return Fail("Could not determine the latest release version");

        var bytes = await ReadCappedAsync(page, MaxMetadataBytes, ct).ConfigureAwait(false);
        if (bytes is null) return Fail("Releases page was too large");
        var html = System.Text.Encoding.UTF8.GetString(bytes);
        return new ReleaseInfo(tag, ParseHtmlAssets(html, tag), null);
    }

    /// <summary>Pulls "v0.0.12" out of a resolved ".../releases/tag/v0.0.12" URL, or null if it doesn't match.</summary>
    internal static string? ExtractTagFromUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var m = Regex.Match(url, @"/releases/tag/([^/?#]+)");
        return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
    }

    /// <summary>
    /// Extracts release-asset links from the releases page: each href is HTML-decoded, resolved against
    /// github.com, and kept only if it is an https github.com download URL for this repo and <paramref name="tag"/>.
    /// The query string is dropped (it is a signature GitHub re-issues on redirect, not part of the file name).
    /// </summary>
    internal List<ReleaseAsset> ParseHtmlAssets(string html, string tag)
    {
        var result = new List<ReleaseAsset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(html, "href=\"([^\"]+/releases/download/[^\"]+)\"", RegexOptions.IgnoreCase))
        {
            var href = WebUtility.HtmlDecode(m.Groups[1].Value);
            if (!TryValidateAssetUrl(href, tag, out var uri)) continue;
            var name = Uri.UnescapeDataString(uri.Segments[^1]);
            if (name.Length == 0 || name != Path.GetFileName(name)) continue;
            if (seen.Add(name)) result.Add(new ReleaseAsset(name, uri));
        }
        return result;
    }

    /// <summary>Accepts only https://github.com/{repo}/releases/download/{tag}/{file}; strips query/fragment.</summary>
    private bool TryValidateAssetUrl(string raw, string tag, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(GitHubBase, raw, out var resolved)) return false;
        if (resolved.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.Equals(resolved.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
        var prefix = $"/{_repo}/releases/download/{tag}/";
        var path = Uri.UnescapeDataString(resolved.AbsolutePath);
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        if (path.IndexOf('/', prefix.Length) >= 0) return false;
        uri = new Uri(resolved.GetLeftPart(UriPartial.Path));
        return true;
    }

    // ---- HTTP helpers -----------------------------------------------------------------------

    private async Task<HttpResponseMessage> GetAsync(Uri url, bool json, CancellationToken ct)
    {
        // Per-request headers: never mutate the shared client (the old code grew its User-Agent on every check).
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("EDNexus-Updater");
        if (json) req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        return await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
    }

    private async Task<byte[]?> DownloadSmallAsync(Uri url, long max, CancellationToken ct)
    {
        using var resp = await GetAsync(url, json: false, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;
        return await ReadCappedAsync(resp, max, ct).ConfigureAwait(false);
    }

    /// <summary>Reads the body, or returns null if it exceeds <paramref name="max"/> bytes.</summary>
    private static async Task<byte[]?> ReadCappedAsync(HttpResponseMessage resp, long max, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is { } len && len > max) return null;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > max) return null;
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    private async Task<bool> DownloadToFileAsync(Uri url, string path, CancellationToken ct)
    {
        using var resp = await GetAsync(url, json: false, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            Trace.TraceWarning($"AutoUpdate download failed ({resp.StatusCode}) for {url}");
            return false;
        }
        if (resp.Content.Headers.ContentLength is { } len && len > _maxInstallerBytes)
        {
            Trace.TraceWarning($"AutoUpdate: refusing {len}-byte download (cap {_maxInstallerBytes})");
            return false;
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            total += n;
            if (total > _maxInstallerBytes)
            {
                Trace.TraceWarning($"AutoUpdate: download exceeded the {_maxInstallerBytes}-byte cap; aborted");
                return false;
            }
            await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
        }
        return true;
    }

    // ---- file helpers -----------------------------------------------------------------------

    private string NewRunDirectory()
    {
        while (true)
        {
            var dir = Path.Combine(_downloadDir, RandomNumberGenerator.GetHexString(32, lowercase: true));
            if (Directory.Exists(dir) || File.Exists(dir)) continue;
            CreatePrivateDirectory(dir);
            return dir;
        }
    }

    /// <summary>
    /// Creates <paramref name="path"/> readable and writable only by the current user (plus SYSTEM and
    /// Administrators on Windows, which the elevated installer may run as): mode 0700 on Unix, a protected
    /// (non-inherited) ACL on Windows. An existing directory is left as is.
    /// </summary>
    internal static void CreatePrivateDirectory(string path)
    {
        if (Directory.Exists(path)) return;
        if (OperatingSystem.IsWindows())
        {
            var user = WindowsIdentity.GetCurrent().User;
            if (user is not null)
            {
                var acl = new DirectorySecurity();
                acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                foreach (var sid in new[] { user, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                    acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                var parent = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                new DirectoryInfo(path).Create(acl);
                return;
            }
            Directory.CreateDirectory(path);
            return;
        }
        Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>Removes leftovers (older run directories, stray files) other than <paramref name="keepDir"/>.</summary>
    private void PruneDownloadDir(string keepDir)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_downloadDir))
                TryDelete(f);
            foreach (var d in Directory.EnumerateDirectories(_downloadDir))
                if (!string.Equals(Path.GetFullPath(d), Path.GetFullPath(keepDir), StringComparison.OrdinalIgnoreCase))
                    TryDeleteDir(d);
        }
        catch { /* best effort */ }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* best effort */ }
    }

    private static void TryDeleteDir(string path)
    {
        try { Directory.Delete(path, recursive: true); } catch { /* best effort */ }
    }
}
