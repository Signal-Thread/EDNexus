using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static EDNexus.Plugins.Hosting.Tests.TestPackages;
using static EDNexus.Plugins.Hosting.Tests.TestPlugins;

namespace EDNexus.Plugins.Hosting.Tests;

/// <summary>
/// Author signatures (#294): <c>plugin.sig</c> signs the same manifest fingerprint and content hashes a
/// consent grant is bound to. A signed folder verifies; any change to the manifest, the entry assembly
/// or another file makes it invalid; no file is unsigned; and nothing is ever refused because of it.
/// </summary>
public sealed class PluginSignatureTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Install(string id, string ns)
        => WriteFolder(_dir.Path, id, Manifest(id, ns + ".dll", ns + ".Plugin"),
            (ns + ".dll", Standard(ns)), ("lib/Dep.dll", [1, 2, 3]), ("assets/readme.txt", Encoding.UTF8.GetBytes("hello")));

    private static PluginSignatureInfo Check(string folder)
    {
        Assert.True(PluginConsentRequest.TryRead(folder, out var request, out var problem), problem);
        return request!.Signature;
    }

    private static string SigPath(string folder) => Path.Combine(folder, PluginSignature.FileName);

    [Fact]
    public void ASignedPlugin_Verifies_WithTheKeyFingerprintAndSigner()
    {
        var folder = Install("com.test.sig.ok", "SigOk");
        using var key = PluginSignature.CreateKey();

        var written = PluginSignature.Sign(folder, key, "Jane Author");
        var read = Check(folder);

        Assert.Equal(PluginSignatureStatus.Signed, written.Status);
        Assert.Equal(PluginSignatureStatus.Signed, read.Status);
        Assert.Equal(PluginSignature.KeyFingerprint(key), read.KeyFingerprint);
        Assert.Equal(64, read.KeyFingerprint!.Length);
        Assert.Equal(read.KeyFingerprint[..16], read.KeyId);
        Assert.Equal("Jane Author", read.Signer);
        Assert.Null(read.Problem);
    }

    [Fact]
    public void ASignatureWithoutASignerName_Verifies()
    {
        var folder = Install("com.test.sig.noname", "SigNoName");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);

        var read = Check(folder);

        Assert.Equal(PluginSignatureStatus.Signed, read.Status);
        Assert.Null(read.Signer);
    }

    [Fact]
    public void NoSignatureFile_IsUnsigned()
    {
        var folder = Install("com.test.sig.none", "SigNone");

        var read = Check(folder);

        Assert.Equal(PluginSignatureStatus.Unsigned, read.Status);
        Assert.Null(read.KeyFingerprint);
        Assert.Null(read.Problem);
    }

    [Fact]
    public void ATamperedDependencyFile_IsInvalid()
    {
        var folder = Install("com.test.sig.dep", "SigDep");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);

        File.WriteAllBytes(Path.Combine(folder, "lib", "Dep.dll"), [1, 2, 4]);
        var read = Check(folder);

        Assert.Equal(PluginSignatureStatus.Invalid, read.Status);
        Assert.Null(read.KeyFingerprint);
        Assert.Contains("does not match", read.Problem);
    }

    [Fact]
    public void AnAddedFile_IsInvalid()
    {
        var folder = Install("com.test.sig.added", "SigAdded");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);

        File.WriteAllBytes(Path.Combine(folder, "extra.dll"), [9]);

        Assert.Equal(PluginSignatureStatus.Invalid, Check(folder).Status);
    }

    [Fact]
    public void ATamperedEntryAssembly_IsInvalid()
    {
        var folder = Install("com.test.sig.entry", "SigEntry");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);

        File.WriteAllBytes(Path.Combine(folder, "SigEntry.dll"), Compile("SigEntry", PluginSource("SigEntry", ctorBody: "_ = 42;")));

        Assert.Equal(PluginSignatureStatus.Invalid, Check(folder).Status);
    }

    [Fact]
    public void ATamperedManifest_IsInvalid()
    {
        var folder = Install("com.test.sig.manifest", "SigManifest");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);

        var manifestPath = Path.Combine(folder, "plugin.json");
        File.WriteAllText(manifestPath, File.ReadAllText(manifestPath).Replace("\"events\"", "\"events\",\"network\"", StringComparison.Ordinal));
        var read = Check(folder);

        Assert.Equal(PluginSignatureStatus.Invalid, read.Status);
        Assert.Contains("does not match", read.Problem);
    }

    [Fact]
    public void ReformattingTheManifestWithoutChangingAField_StillVerifies()
    {
        var folder = Install("com.test.sig.format", "SigFormat");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);

        var manifestPath = Path.Combine(folder, "plugin.json");
        File.WriteAllText(manifestPath, "\n\n" + File.ReadAllText(manifestPath).Replace("  ", "    ", StringComparison.Ordinal));

        Assert.Equal(PluginSignatureStatus.Signed, Check(folder).Status);
    }

    [Fact]
    public void ChangesUnderData_DoNotAffectTheSignature()
    {
        var folder = Install("com.test.sig.data", "SigData");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);

        Directory.CreateDirectory(Path.Combine(folder, "data"));
        File.WriteAllText(Path.Combine(folder, "data", "state.json"), "{}");

        Assert.Equal(PluginSignatureStatus.Signed, Check(folder).Status);
    }

    [Fact]
    public void ASignatureCopiedFromAnotherPlugin_IsInvalid()
    {
        var signed = Install("com.test.sig.src", "SigSrc");
        var other = Install("com.test.sig.dst", "SigDst");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(signed, key, "Jane");

        File.Copy(SigPath(signed), SigPath(other));

        Assert.Equal(PluginSignatureStatus.Invalid, Check(other).Status);
    }

    [Fact]
    public void SwappingInAnotherPublicKeyOrSignerName_IsInvalid()
    {
        var folder = Install("com.test.sig.swap", "SigSwap");
        using var key = PluginSignature.CreateKey();
        using var attacker = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key, "Jane");
        var original = File.ReadAllText(SigPath(folder));

        var otherKey = JsonNode.Parse(original)!.AsObject();
        otherKey["publicKey"] = Convert.ToBase64String(attacker.ExportSubjectPublicKeyInfo());
        File.WriteAllText(SigPath(folder), otherKey.ToJsonString());
        Assert.Equal(PluginSignatureStatus.Invalid, Check(folder).Status);

        var otherName = JsonNode.Parse(original)!.AsObject();
        otherName["signer"] = "EDNexus Official";
        File.WriteAllText(SigPath(folder), otherName.ToJsonString());
        Assert.Equal(PluginSignatureStatus.Invalid, Check(folder).Status);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"format\":\"EDNexus.PluginSignature.v9\",\"algorithm\":\"ECDSA-P256-SHA256\"}")]
    [InlineData("{\"format\":\"EDNexus.PluginSignature.v1\",\"algorithm\":\"RSA\"}")]
    [InlineData("{\"format\":\"EDNexus.PluginSignature.v1\",\"algorithm\":\"ECDSA-P256-SHA256\"}")]
    [InlineData("{\"format\":\"EDNexus.PluginSignature.v1\",\"algorithm\":\"ECDSA-P256-SHA256\",\"publicKey\":\"%%%\",\"signature\":\"%%%\"}")]
    [InlineData("{\"format\":\"EDNexus.PluginSignature.v1\",\"algorithm\":\"ECDSA-P256-SHA256\",\"publicKey\":\"AAAA\",\"signature\":\"AAAA\"}")]
    [InlineData("{\"format\":\"EDNexus.PluginSignature.v1\",\"algorithm\":\"ECDSA-P256-SHA256\",\"signer\":42,\"publicKey\":\"AAAA\",\"signature\":\"AAAA\"}")]
    public void AMalformedSignatureFile_IsInvalid_AndNeverThrows(string content)
    {
        var folder = Install("com.test.sig.bad" + Math.Abs(content.GetHashCode()), "SigBad" + Math.Abs(content.GetHashCode()));
        File.WriteAllText(SigPath(folder), content);

        var read = Check(folder);

        Assert.Equal(PluginSignatureStatus.Invalid, read.Status);
        Assert.False(string.IsNullOrEmpty(read.Problem));
    }

    [Fact]
    public void AnOversizedSignatureFile_IsInvalid()
    {
        var folder = Install("com.test.sig.big", "SigBig");
        File.WriteAllBytes(SigPath(folder), new byte[PluginSignature.MaxFileBytes + 1]);

        var read = Check(folder);

        Assert.Equal(PluginSignatureStatus.Invalid, read.Status);
        Assert.Contains("larger", read.Problem);
    }

    [Fact]
    public void ANonP256Key_IsRefusedForSigning_AndInvalidWhenFound()
    {
        var folder = Install("com.test.sig.p384", "SigP384");
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<ArgumentException>(() => PluginSignature.Sign(folder, p384));

        // Hand-made file with a P-384 key and a 96-byte signature over the right message.
        Assert.True(PluginConsentRequest.TryRead(folder, out var request, out _));
        var sig = p384.SignData(PluginSignature.Message(request!, null), HashAlgorithmName.SHA384, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        File.WriteAllText(SigPath(folder), new JsonObject
        {
            ["format"] = PluginSignature.Format,
            ["algorithm"] = PluginSignature.Algorithm,
            ["publicKey"] = Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo()),
            ["signature"] = Convert.ToBase64String(sig),
        }.ToJsonString());

        Assert.Equal(PluginSignatureStatus.Invalid, Check(folder).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Bad\nName")]
    [InlineData("Zero​Width")]
    public void AnUnacceptableSignerName_IsRefusedForSigning(string signer)
    {
        var folder = Install("com.test.sig.name" + Math.Abs(signer.GetHashCode()), "SigName" + Math.Abs(signer.GetHashCode()));
        using var key = PluginSignature.CreateKey();

        Assert.Throws<ArgumentException>(() => PluginSignature.Sign(folder, key, signer));
        Assert.False(File.Exists(SigPath(folder)));
    }

    [Fact]
    public void APublicOnlyKey_CannotSign()
    {
        var folder = Install("com.test.sig.pub", "SigPub");
        using var key = PluginSignature.CreateKey();
        using var publicOnly = ECDsa.Create();
        publicOnly.ImportSubjectPublicKeyInfo(key.ExportSubjectPublicKeyInfo(), out _);

        Assert.Throws<ArgumentException>(() => PluginSignature.Sign(folder, publicOnly));
    }

    [Fact]
    public void Signing_LeavesTheFilesHashAndAnExistingGrantUnchanged()
    {
        const string id = "com.test.sig.grant";
        var folder = Install(id, "SigGrant");
        Assert.True(PluginConsentRequest.TryRead(folder, out var before, out _));
        var store = new InMemoryPluginGrantStore();
        store.Grant(before!, ["events"]);

        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(folder, key);
        Assert.True(PluginConsentRequest.TryRead(folder, out var after, out _));

        Assert.Equal(before!.FilesHash, after!.FilesHash);
        Assert.Equal(before.EntryAssemblyHash, after.EntryAssemblyHash);
        using var host = new RecordingContexts().Host(_dir.Path, consent: PluginConsent.FromGrants(store));
        var result = host.LoadPlugin(id);
        Assert.Equal(PluginLoadStatus.Loaded, result.Status);
        Assert.Equal(PluginSignatureStatus.Signed, result.Signature?.Status);
    }

    [Fact]
    public void TheHost_RecordsTheSignature_AndHandsItToConsent_ButLoadsUnsignedAndInvalidPluginsAlike()
    {
        var signed = Install("com.test.sig.hsigned", "SigHostSigned");
        Install("com.test.sig.hunsigned", "SigHostUnsigned");
        var invalid = Install("com.test.sig.hinvalid", "SigHostInvalid");
        using var key = PluginSignature.CreateKey();
        PluginSignature.Sign(signed, key, "Jane");
        PluginSignature.Sign(invalid, key);
        File.WriteAllBytes(Path.Combine(invalid, "lib", "Dep.dll"), [7]);

        var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, PluginSignatureStatus>();
        using var host = new RecordingContexts().Host(_dir.Path, consent: request =>
        {
            seen[request.Manifest.Id] = request.Signature.Status;
            return request.Manifest.Capabilities;
        });
        var report = host.LoadAll();
        var byId = report.Plugins.ToDictionary(p => p.Manifest!.Id);

        Assert.All(report.Plugins, p => Assert.Equal(PluginLoadStatus.Loaded, p.Status));
        Assert.Equal(PluginSignatureStatus.Signed, byId["com.test.sig.hsigned"].Signature!.Status);
        Assert.Equal("Jane", byId["com.test.sig.hsigned"].Signature!.Signer);
        Assert.Equal(PluginSignatureStatus.Unsigned, byId["com.test.sig.hunsigned"].Signature!.Status);
        Assert.Equal(PluginSignatureStatus.Invalid, byId["com.test.sig.hinvalid"].Signature!.Status);
        Assert.Equal(PluginSignatureStatus.Signed, seen["com.test.sig.hsigned"]);
        Assert.Equal(PluginSignatureStatus.Unsigned, seen["com.test.sig.hunsigned"]);
        Assert.Equal(PluginSignatureStatus.Invalid, seen["com.test.sig.hinvalid"]);
    }

    [Fact]
    public void ARejectedPlugin_HasNoSignatureResult()
    {
        WriteFolder(_dir.Path, "com.test.sig.wrongfolder", Manifest("com.test.sig.other", "X.dll", "X.Plugin"));
        using var host = new RecordingContexts().Host(_dir.Path);

        var result = Assert.Single(host.LoadAll().Plugins);

        Assert.Equal(PluginLoadStatus.Rejected, result.Status);
        Assert.Null(result.Signature);
    }
}
