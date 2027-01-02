# .NET libraries

The Elite Dangerous part of EDNexus that other .NET developers can use is a library with no app dependency,
packed for NuGet (#372) but not on nuget.org yet: one package and one assembly, with a namespace per part. Its Star Citizen counterpart,
`SignalThread.Orbit`, is in [OrbitOS's repository](https://github.com/Signal-Thread/OrbitOS/blob/main/docs/libraries.md).

| Package | Project | What's in it | Licence |
|---|---|---|---|
| `SignalThread.Elite` | `src/SignalThread.Elite` | Elite Dangerous: `Journal` (journal and status file reader, event bus) and clients for the community services: `Eddn`, `Edsm`, `EliteBgs`, `Galnet`, `Inara`, `RavenColonial`, `Spansh`. No package dependencies. | MIT |

SignalThread.Elite is unofficial and not affiliated with or endorsed by
Frontier Developments.

How to use it, from source for now, is on the [wiki](https://github.com/Signal-Thread/EDNexus/wiki/Getting-started). The
[package's README](../src/SignalThread.Elite/README.md) has a short version.

## Documentation

The guides and the API reference are on the [wiki](https://github.com/Signal-Thread/EDNexus/wiki). Don't edit them there: the guides are the
files in [`docs/wiki`](wiki), and the reference is written from the doc comments. `.github/workflows/wiki.yml` builds and
link-checks the pages on a pull request, and publishes them when the change reaches `main`. A public member without a doc
comment fails the build. To build the pages locally into `artifacts/wiki`:

```sh
dotnet publish src/SignalThread.Elite -c Release -o artifacts/lib
dotnet run tools/BuildWiki.cs -- artifacts/lib/SignalThread.Elite.dll docs/wiki artifacts/wiki https://github.com/Signal-Thread/EDNexus/wiki
```

The wiki has to exist before the workflow can publish to it: turn on **Settings → General → Features → Wikis**, then save a
first page on the wiki tab. The workflow replaces it.

## Errors

The library doesn't log. A client returns a result that says what went wrong, and a failure it recovers from by itself is
also written to a [`DiagnosticListener`](https://learn.microsoft.com/dotnet/api/system.diagnostics.diagnosticlistener)
named `SignalThread`, as the event `SignalThread.Fault` with a `KeyValuePair<string, Exception>`: where it happened and
what was thrown. Nothing is written unless an application subscribes. API keys are never in it.
`external/Nexus/src/Nexus.Core/Telemetry/LibraryFaultListener.cs` is a complete subscriber.

## Releasing

`.github/workflows/libraries.yml` runs on a tag; the library has its own version:

```sh
git tag elite-lib-v0.1.0-preview.1 && git push origin elite-lib-v0.1.0-preview.1
```

The tag must point at a commit on `main`. The workflow runs the library's tests, packs it with the version from
the tag and uploads the `.nupkg`/`.snupkg` as a workflow artifact. The publish job then waits for approval and
pushes them to nuget.org. A manual run packs only and never publishes. A published id or version can be unlisted
but not deleted or renamed.

### One-time setup

Publishing uses nuget.org [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so
there is no API key to store or renew.

1. On GitHub, **Settings → Environments → New environment**, named `nuget`:
   - **Required reviewers**: the maintainer. Leave **Prevent self-review** off if they also push the tags.
   - **Deployment branches and tags**: selected, with the tag rule `elite-lib-v*`.
   - **Environment variables**: `NUGET_USER`, the nuget.org profile name (not the email address).
2. On nuget.org, **username → Trusted Publishing**, add a policy:
   - Repository owner `Signal-Thread`, repository `EDNexus`, workflow file `libraries.yml`, environment `nuget`.
   - Scope: push new packages and package versions, glob pattern `SignalThread.Elite`.
   - Policy owner: the nuget.org organization, so that the package shows it as its owner. `NUGET_USER` stays the
     profile name of the member who made the policy.

Until `NUGET_USER` exists on the environment, the publish job fails instead of publishing without approval.

## Follow-ups

- Public API tracking (`Microsoft.CodeAnalysis.PublicApiAnalyzers`, `PublicAPI.Shipped.txt`) before 1.0.
- `net8.0` target if it turns out to be cheap.
