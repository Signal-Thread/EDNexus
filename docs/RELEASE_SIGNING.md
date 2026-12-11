# Release signing (updater authenticity)

The Windows auto-updater installs nothing unless the installer carries a valid signature from a
release-signing key whose **public** half is compiled into the app. The **private** half lives only in
the `RELEASE_SIGNING_KEY` GitHub Actions secret. This is a plain ECDSA P-256 keypair: no certificate,
no cost. It is separate from Authenticode / SmartScreen, which it neither needs nor replaces.

> **Until the setup below is done, every update fails closed and every release fails.**
> `ReleaseSigningKeys.Trusted` ships with a placeholder, so the updater reports "this build has no
> release-signing key configured" and offers nothing. The release workflow refuses to publish without
> the secret, and its verify step rejects signatures that don't match the embedded key.

## How it works

- **CI** (`.github/workflows/release.yml`, `sign` job): for every artifact it signs the message
  `"EDNexus release signature v1\n<asset name>\n<sha256 hex>\n"` with `openssl dgst -sha256 -sign`
  and uploads the DER signature as `<asset>.sig`. Then it checks every signature with the app's own
  code (`tools/ReleaseSigning verify`) against the keys in `ReleaseSigningKeys.Trusted`.
- **Updater** (`src/EDNexus.Core/Updates/UpdateChecker.cs`): it downloads `<installer>.sig` and the
  installer into a fresh, randomly named directory that only the current user can access, under
  `%LOCALAPPDATA%\EDNexus\updates\`. It checks the signature and only then offers the install. Just
  before launching, it reopens the file so nobody else can write, rename or delete it, verifies the
  signature again from that handle, and keeps the handle open while starting the installer.
- **Downgrades**: the installer name carries its version, and the name is part of what's signed. A
  release isn't offered unless both the tag and the installer's version are newer than the running
  app, so an old signed installer can't be re-uploaded under a new name.

## One-time setup

1. **Generate the keypair** on a trusted machine. Either of these works:

   ```sh
   dotnet run --project tools/ReleaseSigning -- keygen --out release-signing-key.pem
   ```

   or, with OpenSSL:

   ```sh
   openssl ecparam -name prime256v1 -genkey -noout | openssl pkcs8 -topk8 -nocrypt -out release-signing-key.pem
   openssl pkey -in release-signing-key.pem -pubout -outform DER | base64 -w0   # the public key
   ```

   `keygen` prints the public key (SPKI, base64, starting with `MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE`).

2. **Store the private key as a secret.** Go to GitHub, then **Settings → Secrets and variables →
   Actions → New repository secret**. Name it `RELEASE_SIGNING_KEY`. For the value, paste the whole
   contents of `release-signing-key.pem`, including the `-----BEGIN PRIVATE KEY-----` and
   `-----END PRIVATE KEY-----` lines.

3. **Embed the public key.** In `src/EDNexus.Core/Updates/ReleaseSigningKeys.cs`, replace the
   `Placeholder` entry in `Trusted` with the base64 public key string. Commit and merge this before
   you tag the next release.

4. **Back up the private key offline**, for example in a password manager. Then delete the local
   `.pem` file. Anyone who has this key can sign updates that every installed copy will accept.

5. **Check it** (optional) before tagging. Sign a scratch file with the key and verify it against
   the embedded key:

   ```sh
   RELEASE_SIGNING_KEY="$(cat release-signing-key.pem)" dotnet run --project tools/ReleaseSigning -- sign some-file
   dotnet run --project tools/ReleaseSigning -- verify some-file
   ```

   `sign` refuses to run if the key's public half isn't embedded. Pass `--no-embedded-check` to
   experiment with a throwaway key.

### Bootstrapping

Versions released before this change still check the `.sha256` sidecar, not a `.sig`. The workflow
keeps publishing sidecars, so those versions can still update to the first signed release, and from
then on signatures are required. No release can ship with the placeholder key, because the verify
step would fail. Do not drop the `.sha256` step until you no longer need to support pre-signing
versions.

## Rotating or replacing the key

`Trusted` is a list, and a signature by any key in it is accepted.

1. Generate a new keypair and **add** its public key to `Trusted`, keeping the old one.
2. Ship a release that is still signed with the **old** key, so existing installs accept it and
   learn the new key.
3. Switch the `RELEASE_SIGNING_KEY` secret to the new private key.
4. In a later release, remove the old public key.

If the private key leaks, remove its public key from `Trusted` immediately, generate a new key, and
ship a fixed release. Users on builds that still trust the leaked key are exposed until they update.
Tell them to install the fixed release manually.

## Verifying a download by hand

```sh
dotnet run --project tools/ReleaseSigning -- verify EDNexus-1.2.3-setup.exe   # expects EDNexus-1.2.3-setup.exe.sig beside it
```
