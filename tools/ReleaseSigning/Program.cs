using System.Security.Cryptography;
using EDNexus.Core.Updates;

// Release-signing helper for the EDNexus updater (issue #104). See docs/RELEASE_SIGNING.md.
//
//   keygen [--out <file>]                                  new P-256 key: private PEM to <file>, public key to stdout
//   pubkey [--key-file <file>]                             print the public key (SPKI base64) of a private key
//   sign   [--key-file <file>] [--no-embedded-check] <asset>...   write <asset>.sig for each asset
//   verify [--key <spki-base64>]... <asset>...             check <asset>.sig against the embedded (or given) keys
//
// The private key is read from --key-file, else from the RELEASE_SIGNING_KEY environment variable (PEM).
// Exit status: 0 ok, 1 verification/signing failure, 2 usage error.

return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0) return Usage();
    var rest = args.Skip(1).ToList();
    try
    {
        return args[0] switch
        {
            "keygen" => Keygen(rest),
            "pubkey" => PubKey(rest),
            "sign" => Sign(rest),
            "verify" => Verify(rest),
            _ => Usage(),
        };
    }
    catch (UsageException ex)
    {
        Console.Error.WriteLine($"error: {ex.Message}");
        return 2;
    }
}

static int Usage()
{
    Console.Error.WriteLine("""
        usage:
          ReleaseSigning keygen [--out <file>]
          ReleaseSigning pubkey [--key-file <file>]
          ReleaseSigning sign   [--key-file <file>] [--no-embedded-check] <asset>...
          ReleaseSigning verify [--key <spki-base64>]... <asset>...
        The private key comes from --key-file, else the RELEASE_SIGNING_KEY environment variable (PEM).
        """);
    return 2;
}

static int Keygen(List<string> args)
{
    var outPath = TakeOption(args, "--out") ?? "release-signing-key.pem";
    if (args.Count > 0) throw new UsageException($"unexpected argument '{args[0]}'");
    if (File.Exists(outPath)) throw new UsageException($"{outPath} already exists; refusing to overwrite a key");

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var pem = key.ExportPkcs8PrivateKeyPem();

    var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
    if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    using (var w = new StreamWriter(new FileStream(outPath, options)))
        w.Write(pem);

    Console.WriteLine($"Private key written to {Path.GetFullPath(outPath)}");
    Console.WriteLine("  -> paste its full contents (including the BEGIN/END lines) into the RELEASE_SIGNING_KEY");
    Console.WriteLine("     GitHub Actions secret, keep an offline backup, then delete this file.");
    Console.WriteLine();
    Console.WriteLine("Public key (SPKI, base64) - put this in src/EDNexus.Core/Updates/ReleaseSigningKeys.cs:");
    Console.WriteLine(ReleaseSignature.ExportPublicKey(key));
    return 0;
}

static int PubKey(List<string> args)
{
    using var key = LoadPrivateKey(TakeOption(args, "--key-file"));
    if (args.Count > 0) throw new UsageException($"unexpected argument '{args[0]}'");
    Console.WriteLine(ReleaseSignature.ExportPublicKey(key));
    return 0;
}

static int Sign(List<string> args)
{
    var keyFile = TakeOption(args, "--key-file");
    var skipEmbedded = TakeFlag(args, "--no-embedded-check");
    if (args.Count == 0) throw new UsageException("no assets to sign");

    using var key = LoadPrivateKey(keyFile);
    var publicKey = ReleaseSignature.ExportPublicKey(key);
    if (!skipEmbedded && !ReleaseSigningKeys.Trusted.Contains(publicKey))
    {
        Console.Error.WriteLine("error: this signing key's public key is not in ReleaseSigningKeys.Trusted, so the");
        Console.Error.WriteLine("       updater would reject everything it signs. Embed it first (docs/RELEASE_SIGNING.md),");
        Console.Error.WriteLine("       or pass --no-embedded-check for a local experiment.");
        return 1;
    }

    foreach (var asset in args)
    {
        byte[] sig;
        using (var fs = File.OpenRead(asset))
            sig = ReleaseSignature.Sign(key, Path.GetFileName(asset), fs);
        File.WriteAllBytes(asset + ReleaseSignature.SignatureSuffix, sig);
        Console.WriteLine($"signed {asset}");
    }
    return 0;
}

static int Verify(List<string> args)
{
    var keys = new List<string>();
    while (TakeOption(args, "--key") is { } k) keys.Add(k);
    if (keys.Count == 0) keys.AddRange(ReleaseSigningKeys.Trusted);
    if (args.Count == 0) throw new UsageException("no assets to verify");

    if (!ReleaseSigningKeys.AnyUsable(keys))
    {
        Console.Error.WriteLine("error: no usable public key (is ReleaseSigningKeys.Trusted still the placeholder?)");
        return 1;
    }

    var failed = 0;
    foreach (var asset in args)
    {
        var sigPath = asset + ReleaseSignature.SignatureSuffix;
        if (!File.Exists(sigPath))
        {
            Console.Error.WriteLine($"FAIL {asset}: no {Path.GetFileName(sigPath)}");
            failed++;
            continue;
        }
        var sig = File.ReadAllBytes(sigPath);
        using var fs = ReleaseSignature.OpenVerified(Path.GetFullPath(asset), sig, keys);
        if (fs is null)
        {
            Console.Error.WriteLine($"FAIL {asset}: signature does not verify against the trusted key(s)");
            failed++;
        }
        else
        {
            Console.WriteLine($"ok   {asset}");
        }
    }
    return failed == 0 ? 0 : 1;
}

static ECDsa LoadPrivateKey(string? keyFile)
{
    string pem;
    if (keyFile is not null)
    {
        pem = File.ReadAllText(keyFile);
    }
    else
    {
        pem = Environment.GetEnvironmentVariable("RELEASE_SIGNING_KEY") ?? "";
        if (string.IsNullOrWhiteSpace(pem))
            throw new UsageException("no private key: pass --key-file or set RELEASE_SIGNING_KEY");
    }

    var key = ECDsa.Create();
    try
    {
        key.ImportFromPem(pem);
    }
    catch (Exception ex) when (ex is ArgumentException or CryptographicException)
    {
        key.Dispose();
        throw new UsageException("the private key is not a valid PEM EC key");
    }
    if (!ReleaseSignature.IsP256(key))
    {
        key.Dispose();
        throw new UsageException("the private key is not on P-256");
    }
    return key;
}

static string? TakeOption(List<string> args, string name)
{
    var i = args.IndexOf(name);
    if (i < 0) return null;
    if (i + 1 >= args.Count) throw new UsageException($"{name} needs a value");
    var value = args[i + 1];
    args.RemoveRange(i, 2);
    return value;
}

static bool TakeFlag(List<string> args, string name) => args.Remove(name);

sealed class UsageException(string message) : Exception(message);
