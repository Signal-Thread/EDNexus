using System.Net;
using System.Security.Cryptography;
using System.Text;
using EDNexus.Core.Updates;

namespace EDNexus.Tests.Updates;

public class SemVerTests
{
    [Theory]
    [InlineData("v0.0.12", "0.0.11")]
    [InlineData("0.1.0", "0.1.0-beta")]
    [InlineData("0.1.0-beta.2", "0.1.0-beta.1")]
    [InlineData("0.1.0-beta.10", "0.1.0-beta.9")]
    [InlineData("0.1.0-beta", "0.1.0-alpha")]
    [InlineData("0.1.0-alpha.1", "0.1.0-alpha")]
    [InlineData("0.1.0-alpha", "0.1.0-1")]
    [InlineData("1.0", "0.9.9")]
    [InlineData("0.1.0", "0.0.9")]
    public void Orders_Correctly(string greater, string lesser)
    {
        Assert.True(SemVer.TryParse(greater, out var g));
        Assert.True(SemVer.TryParse(lesser, out var l));
        Assert.True(g > l);
        Assert.True(l < g);
    }

    [Fact]
    public void Prerelease_IsNotTreatedAsZero()
    {
        // Regression: "0.1.0-beta" used to parse to 0.0.0, so a beta build always looked outdated.
        Assert.True(SemVer.TryParse("0.1.0-beta", out var beta));
        Assert.True(beta > SemVer.ParseOrZero("0.0.12"));
        Assert.True(beta.IsPrerelease);
    }

    [Fact]
    public void BuildMetadata_IsIgnored()
        => Assert.Equal(SemVer.ParseOrZero("1.2.3"), SemVer.ParseOrZero("1.2.3+abcdef"));

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1.x")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.2.3-")]
    public void Garbage_DoesNotParse(string raw) => Assert.False(SemVer.TryParse(raw, out _));
}

public sealed class UpdateCheckerTests : IDisposable
{
    private const string Repo = "Signal-Thread/EDNexus";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-update-tests-" + Guid.NewGuid().ToString("N"));

    // Test-only keypairs, generated per run. The production key is never in the repo (docs/RELEASE_SIGNING.md).
    private static readonly ECDsa ReleaseKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly ECDsa OtherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly string[] Trusted = [ReleaseSignature.ExportPublicKey(ReleaseKey)];

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static byte[] SignAs(ECDsa key, string assetName, byte[] data)
    {
        using var ms = new MemoryStream(data);
        return ReleaseSignature.Sign(key, assetName, ms);
    }

    private static string AssetUrl(string tag, string name) => $"https://github.com/{Repo}/releases/download/{tag}/{name}";

    private string[] FilesUnderDir() => Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*", SearchOption.AllDirectories) : [];

    /// <summary>Scripted GitHub: serves <c>/releases/latest</c> JSON and any registered asset URLs.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public Dictionary<string, Func<HttpResponseMessage>> Routes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            // Redirect tracking: expose the final URL like HttpClient would after following redirects.
            var key = request.RequestUri!.GetLeftPart(UriPartial.Path);
            var resp = Routes.TryGetValue(key, out var make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound);
            resp.RequestMessage ??= request;
            return Task.FromResult(resp);
        }

        public void Json(string tag, params (string name, string url)[] assets)
        {
            var arr = string.Join(",", assets.Select(a => $"{{\"name\":\"{a.name}\",\"browser_download_url\":\"{a.url}\"}}"));
            var json = $"{{\"tag_name\":\"{tag}\",\"assets\":[{arr}]}}";
            Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] =
                () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }

        public void Bytes(string url, byte[] data)
            => Routes[url] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

        public int Hits(string url) => Requests.Count(r => r.RequestUri!.GetLeftPart(UriPartial.Path).Equals(url, StringComparison.OrdinalIgnoreCase));
    }

    private UpdateChecker Make(FakeGitHub gh, string current = "0.1.0", UpdatePlatform platform = UpdatePlatform.Windows, long max = 1024 * 1024, IReadOnlyList<string>? keys = null)
        => new(new HttpClient(gh), SemVer.ParseOrZero(current), platform, _dir, Repo, TimeSpan.Zero, max, keys ?? Trusted);

    /// <summary>
    /// A release <paramref name="tag"/> with an installer and its <c>.sig</c>. By default the installer is
    /// named for the tag and signed with the release key; each part can be overridden to model an attack.
    /// </summary>
    private static (FakeGitHub gh, byte[] installer, string exeUrl, string exeName) ReleaseWith(
        string tag, ECDsa? signer = null, byte[]? served = null, byte[]? signature = null,
        string? exeName = null, string? signedName = null, string sigSuffix = ".sig", bool publishSig = true)
    {
        var ver = tag.TrimStart('v');
        exeName ??= $"EDNexus-{ver}-setup.exe";
        var installer = Encoding.UTF8.GetBytes("MZ pretend installer " + tag);
        var gh = new FakeGitHub();
        var exeUrl = AssetUrl(tag, exeName);
        var sigName = exeName + sigSuffix;
        var sigUrl = AssetUrl(tag, sigName);
        if (publishSig) gh.Json(tag, (exeName, exeUrl), (sigName, sigUrl));
        else gh.Json(tag, (exeName, exeUrl));
        gh.Bytes(exeUrl, served ?? installer);
        gh.Bytes(sigUrl, signature ?? SignAs(signer ?? ReleaseKey, signedName ?? exeName, installer));
        return (gh, installer, exeUrl, exeName);
    }

    [Fact]
    public async Task ValidSignature_DownloadsAndVerifies_IntoFreshPrivateRunDirectory()
    {
        var (gh, installer, _, exeName) = ReleaseWith("v0.2.0");
        var res = await Make(gh).CheckAsync();

        Assert.Equal(UpdateStatus.Downloaded, res.Status);
        Assert.Equal(Sha(installer), res.Sha256);
        Assert.NotNull(res.Signature);
        Assert.NotNull(res.Path);
        Assert.Equal(exeName, Path.GetFileName(res.Path));
        var runDir = Path.GetDirectoryName(res.Path)!;
        Assert.Equal(Path.GetFullPath(_dir), Path.GetFullPath(Path.GetDirectoryName(runDir)!));
        Assert.Matches("^[0-9a-f]{32}$", Path.GetFileName(runDir));   // random, not predictable
        Assert.Equal(installer, await File.ReadAllBytesAsync(res.Path!));

        if (OperatingSystem.IsWindows())
        {
            var acl = new DirectoryInfo(runDir).GetAccessControl();
            Assert.True(acl.AreAccessRulesProtected);   // no inherited ACEs
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(runDir));
        }
    }

    [Fact]
    public async Task MixedCaseSignatureAssetName_IsAccepted()
    {
        var (gh, _, _, _) = ReleaseWith("v0.2.0", sigSuffix: ".SIG");
        Assert.Equal(UpdateStatus.Downloaded, (await Make(gh).CheckAsync()).Status);
    }

    [Fact]
    public async Task TamperedInstaller_IsRejected_AndFileDeleted()
    {
        var (gh, _, _, _) = ReleaseWith("v0.2.0", served: Encoding.UTF8.GetBytes("MZ tampered"));
        var res = await Make(gh).CheckAsync();

        Assert.Equal(UpdateStatus.Unverified, res.Status);
        Assert.Null(res.Path);
        Assert.Contains("could not be verified", res.Message);
        Assert.Empty(FilesUnderDir());
    }

    [Fact]
    public async Task MissingSignature_IsNotDownloadedOrOffered()
    {
        var (gh, _, exeUrl, _) = ReleaseWith("v0.2.0", publishSig: false);
        var res = await Make(gh).CheckAsync();

        Assert.Equal(UpdateStatus.Unverified, res.Status);
        Assert.Null(res.Path);
        Assert.Equal(0, gh.Hits(exeUrl));
        Assert.Contains("no signature", res.Message);
    }

    [Fact]
    public async Task ChecksumSidecarAlone_IsNotEnough()
    {
        // The old trust anchor: a .sha256 from the same release proves integrity, not authenticity.
        var gh = new FakeGitHub();
        var installer = Encoding.UTF8.GetBytes("MZ x");
        var exeUrl = AssetUrl("v0.2.0", "EDNexus-0.2.0-setup.exe");
        gh.Json("v0.2.0", ("EDNexus-0.2.0-setup.exe", exeUrl), ("EDNexus-0.2.0-setup.exe.sha256", exeUrl + ".sha256"));
        gh.Bytes(exeUrl, installer);
        gh.Bytes(exeUrl + ".sha256", Encoding.UTF8.GetBytes(Sha(installer)));

        Assert.Equal(UpdateStatus.Unverified, (await Make(gh).CheckAsync()).Status);
        Assert.Equal(0, gh.Hits(exeUrl));
    }

    [Fact]
    public async Task WrongKey_IsRejected()
    {
        var (gh, _, _, _) = ReleaseWith("v0.2.0", signer: OtherKey);
        var res = await Make(gh).CheckAsync();

        Assert.Equal(UpdateStatus.Unverified, res.Status);
        Assert.Null(res.Path);
        Assert.Empty(FilesUnderDir());
    }

    [Fact]
    public async Task GarbageSignature_IsRejected()
    {
        var (gh, _, _, _) = ReleaseWith("v0.2.0", signature: Encoding.UTF8.GetBytes("not a signature"));
        Assert.Equal(UpdateStatus.Unverified, (await Make(gh).CheckAsync()).Status);
        Assert.Empty(FilesUnderDir());
    }

    [Fact]
    public async Task PlaceholderKey_FailsClosed_WithoutDownloading()
    {
        var (gh, _, exeUrl, _) = ReleaseWith("v0.2.0");
        var res = await Make(gh, keys: [ReleaseSigningKeys.Placeholder]).CheckAsync();

        Assert.Equal(UpdateStatus.Unverified, res.Status);
        Assert.Contains("no release-signing key", res.Message);
        Assert.Equal(0, gh.Hits(exeUrl));
    }

    [Fact]
    public async Task OlderSignedInstaller_RenamedAsNewer_IsRejected()
    {
        // Replay: a genuinely signed 0.1.0 installer re-uploaded as the 0.3.0 asset. Its signature binds the old name.
        var (gh, _, _, _) = ReleaseWith("v0.3.0", signedName: "EDNexus-0.1.0-setup.exe");
        var res = await Make(gh, current: "0.2.0").CheckAsync();

        Assert.Equal(UpdateStatus.Unverified, res.Status);
        Assert.Empty(FilesUnderDir());
    }

    [Fact]
    public async Task OlderInstaller_UnderNewerTag_IsRefused_WithoutDownloading()
    {
        // Downgrade via a new tag carrying an old (correctly signed, correctly named) installer.
        var (gh, _, exeUrl, _) = ReleaseWith("v0.3.0", exeName: "EDNexus-0.1.0-setup.exe");
        var res = await Make(gh, current: "0.2.0").CheckAsync();

        Assert.Equal(UpdateStatus.Unverified, res.Status);
        Assert.Contains("not a newer version", res.Message);
        Assert.Equal(0, gh.Hits(exeUrl));
    }

    [Theory]
    [InlineData("0.2.0")]   // same version
    [InlineData("0.3.0")]   // channel rolled back to an older release
    public async Task SameOrOlderRelease_IsNotOffered(string current)
    {
        var (gh, _, exeUrl, _) = ReleaseWith("v0.2.0");
        var res = await Make(gh, current: current).CheckAsync();

        Assert.Equal(UpdateStatus.UpToDate, res.Status);
        Assert.Equal(0, gh.Hits(exeUrl));
    }

    [Fact]
    public async Task BetaBuild_IsOutdatedOnlyByAHigherRelease()
    {
        var (gh, _, _, _) = ReleaseWith("v0.1.0");
        Assert.Equal(UpdateStatus.Downloaded, (await Make(gh, current: "0.1.0-beta").CheckAsync()).Status);

        var (gh2, _, _, _) = ReleaseWith("v0.1.0-beta");
        Assert.Equal(UpdateStatus.UpToDate, (await Make(gh2, current: "0.1.0").CheckAsync()).Status);
    }

    [Fact]
    public async Task Linux_ReportsAvailability_WithoutDownloading()
    {
        var (gh, _, exeUrl, _) = ReleaseWith("v0.2.0");
        var res = await Make(gh, platform: UpdatePlatform.Linux).CheckAsync();

        Assert.Equal(UpdateStatus.AvailableManualInstall, res.Status);
        Assert.Contains("Flatpak", res.Message);
        Assert.Equal(0, gh.Hits(exeUrl));
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public async Task VerifiedDownload_IsReusedOnNextCheck()
    {
        var (gh, _, exeUrl, _) = ReleaseWith("v0.2.0");
        var checker = Make(gh);
        var first = await checker.CheckAsync();
        var second = await checker.CheckAsync();
        Assert.Equal(UpdateStatus.Downloaded, second.Status);
        Assert.Equal(first.Path, second.Path);
        Assert.Equal(1, gh.Hits(exeUrl));
    }

    [Fact]
    public async Task ModifiedEarlierDownload_IsNotReused_AndANewRunDirectoryIsUsed()
    {
        var (gh, installer, exeUrl, _) = ReleaseWith("v0.2.0");
        var checker = Make(gh);
        var first = await checker.CheckAsync();
        await File.WriteAllTextAsync(first.Path!, "MZ swapped on disk");

        var second = await checker.CheckAsync();

        Assert.Equal(UpdateStatus.Downloaded, second.Status);
        Assert.Equal(2, gh.Hits(exeUrl));
        Assert.NotEqual(Path.GetDirectoryName(first.Path), Path.GetDirectoryName(second.Path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(first.Path)));   // old run directory pruned
        Assert.Equal(installer, await File.ReadAllBytesAsync(second.Path!));
    }

    [Fact]
    public async Task OversizeInstaller_IsRefused()
    {
        var (gh, _, _, _) = ReleaseWith("v0.2.0");
        var res = await Make(gh, max: 4).CheckAsync();

        Assert.Equal(UpdateStatus.Failed, res.Status);
        Assert.Null(res.Path);
        Assert.Empty(FilesUnderDir());
    }

    [Fact]
    public async Task Requests_NeverCarryAuthorization_AndUserAgentDoesNotGrow()
    {
        Environment.SetEnvironmentVariable("GITHUB_TOKEN", "stale-token");
        try
        {
            var (gh, _, _, _) = ReleaseWith("v0.2.0");
            var checker = Make(gh);
            await checker.CheckAsync();
            await checker.CheckAsync();

            Assert.All(gh.Requests, r => Assert.Null(r.Headers.Authorization));
            Assert.All(gh.Requests, r => Assert.Single(r.Headers.UserAgent));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUB_TOKEN", null);
        }
    }

    [Fact]
    public async Task AssetsFromOtherHosts_AreIgnored()
    {
        var gh = new FakeGitHub();
        gh.Json("v0.2.0", ("EDNexus-0.2.0-setup.exe", "https://evil.example/Signal-Thread/EDNexus/releases/download/v0.2.0/EDNexus-0.2.0-setup.exe"));
        var res = await Make(gh).CheckAsync();
        Assert.Equal(UpdateStatus.NoInstaller, res.Status);
    }

    [Fact]
    public async Task Api404_FallsBackToReleasesPage_WithHtmlDecodedHrefs()
    {
        var gh = new FakeGitHub();
        var installer = Encoding.UTF8.GetBytes("fallback installer");
        var exeUrl = AssetUrl("v0.2.0", "EDNexus-0.2.0-setup.exe");
        var sigUrl = exeUrl + ".sig";
        gh.Routes[$"https://github.com/{Repo}/releases/latest"] = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, $"https://github.com/{Repo}/releases/tag/v0.2.0"),
            Content = new StringContent(
                $"<a href=\"/{Repo}/releases/download/v0.2.0/EDNexus-0.2.0-setup.exe?x=1&amp;y=2\">exe</a>" +
                $"<a href=\"/{Repo}/releases/download/v0.2.0/EDNexus-0.2.0-setup.exe.sig\">sig</a>" +
                "<a href=\"https://evil.example/x/releases/download/v0.2.0/EDNexus-9-setup.exe\">evil</a>" +
                $"<a href=\"/{Repo}/releases/download/v0.1.0/EDNexus-0.1.0-setup.exe\">old tag</a>"),
        };
        gh.Bytes(exeUrl, installer);
        gh.Bytes(sigUrl, SignAs(ReleaseKey, "EDNexus-0.2.0-setup.exe", installer));

        var res = await Make(gh).CheckAsync();

        Assert.Equal(UpdateStatus.Downloaded, res.Status);
        Assert.Equal("EDNexus-0.2.0-setup.exe", Path.GetFileName(res.Path));
    }
}

public sealed class ReleaseSignatureTests : IDisposable
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly string[] Trusted = [ReleaseSignature.ExportPublicKey(Key)];
    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-sig-tests-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private (string path, byte[] sig) SignedFile(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        using var fs = File.OpenRead(path);
        return (path, ReleaseSignature.Sign(Key, name, fs));
    }

    [Fact]
    public void Message_Format_IsStable()
    {
        // CI signs this exact byte sequence with openssl (release.yml); changing it breaks every client.
        var sha = SHA256.HashData("abc"u8);
        var msg = Encoding.UTF8.GetString(ReleaseSignature.BuildMessage("EDNexus-1.2.3-setup.exe", sha));
        Assert.Equal("EDNexus release signature v1\nEDNexus-1.2.3-setup.exe\nba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad\n", msg);
    }

    [Fact]
    public void ValidSignature_Passes()
    {
        var (path, sig) = SignedFile("EDNexus-1.0.0-setup.exe", "MZ good");
        using var fs = ReleaseSignature.OpenVerified(path, sig, Trusted, out var sha);
        Assert.NotNull(fs);
        Assert.Equal(0, fs!.Position);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes("MZ good")), sha);
    }

    [Fact]
    public void TamperedFile_Fails()
    {
        var (path, sig) = SignedFile("EDNexus-1.0.0-setup.exe", "MZ good");
        File.AppendAllText(path, "!");
        Assert.Null(ReleaseSignature.OpenVerified(path, sig, Trusted));
    }

    [Fact]
    public void MissingOrEmptySignature_Fails()
    {
        var (path, _) = SignedFile("EDNexus-1.0.0-setup.exe", "MZ good");
        Assert.Null(ReleaseSignature.OpenVerified(path, ReadOnlySpan<byte>.Empty, Trusted));
        Assert.Null(ReleaseSignature.OpenVerified(Path.Combine(_dir, "missing.exe"), new byte[64], Trusted));
    }

    [Fact]
    public void WrongKey_Fails_AndAnyTrustedKeyPasses()
    {
        var (path, sig) = SignedFile("EDNexus-1.0.0-setup.exe", "MZ good");
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var otherPub = ReleaseSignature.ExportPublicKey(other);
        Assert.Null(ReleaseSignature.OpenVerified(path, sig, [otherPub]));

        // Rotation: the old key stays trusted next to the new one.
        using var fs = ReleaseSignature.OpenVerified(path, sig, [otherPub, Trusted[0]]);
        Assert.NotNull(fs);
    }

    [Fact]
    public void RenamedFile_Fails()
    {
        var (path, sig) = SignedFile("EDNexus-1.0.0-setup.exe", "MZ good");
        var renamed = Path.Combine(_dir, "EDNexus-9.0.0-setup.exe");
        File.Move(path, renamed);
        Assert.Null(ReleaseSignature.OpenVerified(renamed, sig, Trusted));
    }

    [Theory]
    [InlineData(ReleaseSigningKeys.Placeholder)]
    [InlineData("")]
    [InlineData("bm90IGEga2V5")]
    public void UnusableKeys_AreRejected(string key)
    {
        Assert.Null(ReleaseSignature.TryImportPublicKey(key));
        Assert.False(ReleaseSigningKeys.AnyUsable([key]));
    }

    [Fact]
    public void NonP256Key_IsRejected()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Null(ReleaseSignature.TryImportPublicKey(ReleaseSignature.ExportPublicKey(p384)));
        Assert.NotNull(ReleaseSignature.TryImportPublicKey(Trusted[0]));
    }

    [Fact]
    public void VerifiedFile_CannotBeModifiedOrDeleted_WhileHeld()
    {
        if (!OperatingSystem.IsWindows()) return;   // share-mode locking is mandatory only on Windows (the only self-updating platform)
        var (path, sig) = SignedFile("EDNexus-1.0.0-setup.exe", "MZ good");
        using (var held = ReleaseSignature.OpenVerified(path, sig, Trusted))
        {
            Assert.NotNull(held);
            Assert.ThrowsAny<IOException>(() => File.OpenWrite(path).Dispose());
            Assert.ThrowsAny<IOException>(() => File.Delete(path));
            Assert.ThrowsAny<IOException>(() => File.Move(path, path + ".x"));
            using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);   // readers (the launcher) still can
        }
        File.Delete(path);
    }
}
