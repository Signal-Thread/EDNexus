using System.Security.Cryptography;
using System.Text;

namespace EDNexus.Core.Updates;

/// <summary>
/// The release-signing scheme the updater trusts (issue #104): an ECDSA P-256 signature, made in CI with a
/// private key held only in the <c>RELEASE_SIGNING_KEY</c> Actions secret, published as a
/// <c>&lt;asset&gt;.sig</c> sibling of each release asset, and checked here against the public keys
/// compiled into the app (<see cref="ReleaseSigningKeys"/>). No certificate is involved.
/// <para>
/// <b>What is signed.</b> Not the raw file but a short message binding the asset's <i>name</i> to its
/// SHA-256 (see <see cref="BuildMessage"/>). Installer names carry the version
/// (<c>EDNexus-0.2.0-setup.exe</c>), so an old, genuinely signed installer cannot be re-uploaded under a
/// newer name to push a downgrade. The signature is DER-encoded (RFC 3279), which is what
/// <c>openssl dgst -sha256 -sign</c> produces, so CI can sign with stock openssl.
/// </para>
/// This file has no dependency on the rest of EDNexus.Core: <c>tools/ReleaseSigning</c> compiles it
/// directly, so the app and the tooling can never disagree on the format.
/// </summary>
public static class ReleaseSignature
{
    /// <summary>First line of every signed message; versioned so the format can change without ambiguity.</summary>
    public const string Context = "EDNexus release signature v1";

    /// <summary>Suffix of the signature asset published beside each release file.</summary>
    public const string SignatureSuffix = ".sig";

    /// <summary>A DER P-256 signature is at most 72 bytes; anything far larger is not one.</summary>
    public const int MaxSignatureBytes = 1024;

    private const string P256Oid = "1.2.840.10045.3.1.7";

    /// <summary>
    /// The exact bytes that are signed: <c>"EDNexus release signature v1\n" + assetName + "\n" + sha256hex + "\n"</c>
    /// (UTF-8, lowercase hex, LF line endings). CI reproduces this with
    /// <c>printf 'EDNexus release signature v1\n%s\n%s\n' "$name" "$sha256"</c>.
    /// </summary>
    public static byte[] BuildMessage(string assetName, ReadOnlySpan<byte> sha256)
    {
        if (sha256.Length != SHA256.HashSizeInBytes)
            throw new ArgumentException("Expected a SHA-256 digest.", nameof(sha256));
        ValidateAssetName(assetName);
        return Encoding.UTF8.GetBytes($"{Context}\n{assetName}\n{Convert.ToHexStringLower(sha256)}\n");
    }

    /// <summary>Signs <paramref name="content"/> as release asset <paramref name="assetName"/>; returns the DER signature.</summary>
    public static byte[] Sign(ECDsa privateKey, string assetName, Stream content)
    {
        var message = BuildMessage(assetName, SHA256.HashData(content));
        return privateKey.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    /// <summary>
    /// True when <paramref name="signature"/> is a valid signature, by any of <paramref name="trustedKeys"/>
    /// (SPKI, base64), over asset <paramref name="assetName"/> having SHA-256 <paramref name="sha256"/>.
    /// Malformed input and unusable keys (placeholders, wrong curve) yield false, never an exception.
    /// </summary>
    public static bool Verify(string assetName, ReadOnlySpan<byte> sha256, ReadOnlySpan<byte> signature, IEnumerable<string> trustedKeys)
    {
        if (signature.IsEmpty || signature.Length > MaxSignatureBytes) return false;
        byte[] message;
        try { message = BuildMessage(assetName, sha256); }
        catch (ArgumentException) { return false; }

        foreach (var spki in trustedKeys)
        {
            using var key = TryImportPublicKey(spki);
            if (key is null) continue;
            try
            {
                if (key.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                    return true;
            }
            catch (CryptographicException) { /* malformed signature: not valid under this key */ }
        }
        return false;
    }

    /// <summary>
    /// Opens <paramref name="path"/> so that nobody else can write, replace or delete it while the returned
    /// stream is open (<see cref="FileShare.Read"/> only), then verifies the signature over the bytes read
    /// through that same handle. Returns the open stream (positioned at 0) when valid, or null.
    /// Keep the stream open until the file has been launched: what was verified is then what runs.
    /// The asset name in the signed message is the file's own name.
    /// </summary>
    public static FileStream? OpenVerified(string path, ReadOnlySpan<byte> signature, IEnumerable<string> trustedKeys)
        => OpenVerified(path, signature, trustedKeys, out _);

    /// <inheritdoc cref="OpenVerified(string, ReadOnlySpan{byte}, IEnumerable{string})"/>
    /// <param name="path">File to verify.</param>
    /// <param name="signature">DER signature published as <c>&lt;asset&gt;.sig</c>.</param>
    /// <param name="trustedKeys">Accepted public keys (SPKI, base64).</param>
    /// <param name="sha256">The verified file's SHA-256, or empty when verification failed.</param>
    public static FileStream? OpenVerified(string path, ReadOnlySpan<byte> signature, IEnumerable<string> trustedKeys, out byte[] sha256)
    {
        sha256 = [];
        FileStream? fs = null;
        try
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
            var digest = SHA256.HashData(fs);
            if (!Verify(Path.GetFileName(path), digest, signature, trustedKeys))
            {
                fs.Dispose();
                return null;
            }
            fs.Position = 0;
            sha256 = digest;
            return fs;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            fs?.Dispose();
            return null;
        }
    }

    /// <summary>Imports a base64 SPKI public key, or returns null if it is not a usable P-256 key.</summary>
    public static ECDsa? TryImportPublicKey(string? spkiBase64)
    {
        if (string.IsNullOrWhiteSpace(spkiBase64)) return null;
        byte[] der;
        try { der = Convert.FromBase64String(spkiBase64.Trim()); }
        catch (FormatException) { return null; }

        var key = ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(der, out var read);
            if (read != der.Length || !IsP256(key))
            {
                key.Dispose();
                return null;
            }
            return key;
        }
        catch (CryptographicException)
        {
            key.Dispose();
            return null;
        }
    }

    /// <summary>The base64 SPKI form of <paramref name="key"/>'s public half (what goes in <see cref="ReleaseSigningKeys"/>).</summary>
    public static string ExportPublicKey(ECDsa key) => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

    /// <summary>True when <paramref name="key"/> is on NIST P-256.</summary>
    public static bool IsP256(ECDsa key)
    {
        try
        {
            if (key.KeySize != 256) return false;
            var oid = key.ExportParameters(false).Curve.Oid;
            // Windows reports the curve by friendly name, OpenSSL by OID value; accept either spelling of P-256.
            return oid?.Value == P256Oid
                || oid?.FriendlyName is "nistP256" or "ECDSA_P256" or "prime256v1" or "secp256r1";
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static void ValidateAssetName(string assetName)
    {
        if (string.IsNullOrEmpty(assetName) || assetName.IndexOfAny(['\n', '\r', '/', '\\']) >= 0)
            throw new ArgumentException("Invalid asset name.", nameof(assetName));
    }
}
