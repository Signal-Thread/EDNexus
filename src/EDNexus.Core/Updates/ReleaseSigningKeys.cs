namespace EDNexus.Core.Updates;

/// <summary>
/// Public keys (SPKI, base64) whose signatures the updater accepts on a release installer. See
/// <c>docs/RELEASE_SIGNING.md</c> for the one-time key setup and for rotation.
/// <para>
/// <b>Until a real key is pasted in here, every update fails closed</b>: <see cref="ReleaseSignature.Verify"/>
/// cannot import the placeholder, so no installer is ever offered, and the release workflow refuses to
/// publish (its verify step checks the CI signature against this list).
/// </para>
/// Rotation: add the new key alongside the old one, ship a release signed with the OLD key (so existing
/// installs accept it and learn the new key), then switch the <c>RELEASE_SIGNING_KEY</c> secret to the new
/// private key and, in a later release, drop the old public key.
/// <para>
/// This file has no dependency on the rest of EDNexus.Core: <c>tools/ReleaseSigning</c> compiles it too.
/// </para>
/// </summary>
public static class ReleaseSigningKeys
{
    /// <summary>
    /// PLACEHOLDER - not a key. Replace with the output of
    /// <c>dotnet run --project tools/ReleaseSigning -- keygen</c> (see docs/RELEASE_SIGNING.md).
    /// </summary>
    public const string Placeholder = "REPLACE_WITH_RELEASE_SIGNING_PUBLIC_KEY_SPKI_BASE64";

    /// <summary>The trusted release-signing public keys, newest first.</summary>
    public static IReadOnlyList<string> Trusted { get; } =
    [
        Placeholder, // TODO(#104): replace with the real production public key before the next release.
    ];

    /// <summary>True when at least one entry of <paramref name="keys"/> is a usable P-256 public key.</summary>
    public static bool AnyUsable(IEnumerable<string> keys)
    {
        foreach (var k in keys)
        {
            using var key = ReleaseSignature.TryImportPublicKey(k);
            if (key is not null) return true;
        }
        return false;
    }
}
