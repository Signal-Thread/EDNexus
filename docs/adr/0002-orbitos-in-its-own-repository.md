# ADR 0002: OrbitOS and the shared code in their own repositories

- Status: accepted (2026-12-25)
- Changes [ADR 0001](0001-split-elite-and-star-citizen-apps.md): repo layout, release cadence, site and legal pages

## Context
EDNexus and OrbitOS shared a repository, a release tag and one site. The repository and its site are named after
EDNexus, every release of one app was a release of the other, and OrbitOS could not have its own privacy policy and terms.

## Decisions

| Question | Decision |
|---|---|
| Repositories | OrbitOS moves to [Signal-Thread/OrbitOS](https://github.com/Signal-Thread/OrbitOS) with its history. EDNexus keeps this one. |
| Shared code | `Nexus.Core`, `Nexus.UI`, their tests, `LibraryFaults.cs` and `CrashReporting.targets` move to [Signal-Thread/Nexus](https://github.com/Signal-Thread/Nexus) with their history. Each app has it as a git submodule, `external/Nexus`, pinned to a commit, and references the projects in it. |
| Game libraries | `SignalThread.Elite` stays here, `SignalThread.Orbit` goes to OrbitOS. Each repository publishes its own to NuGet. |
| Releases | Each repository tags its own versions. |
| Identity | `AppIdentity` derives the repository (`Signal-Thread/<name>`) and the privacy policy's address from the app's name. |
| Site | One GitHub Pages site per repository, each with its own privacy policy and terms. |

### Why a submodule, not NuGet packages
`Nexus.*` is the inside of two apps, not a public API: it changes with them and has no compatibility promise. A
published package id or version can never be deleted, and every shared fix would need a package release before
either app could use it. With a submodule a fix is made once, in Nexus, and each app takes it by moving its pin, when
it is ready. If someone else ever needs these libraries, packing them is still possible.

The cost: a clone needs `--recurse-submodules`, GitHub's source zip lacks the shared code, and a change to shared code
and an app takes two PRs.

## Moving installed copies of OrbitOS
OrbitOS 1.4 and older look for updates only in this repository's **latest** release, and accept only an installer
attached to it. Keeping an old release around is not enough: the next EDNexus release becomes the latest one. So
`release.yml` attaches the newest OrbitOS installer to every EDNexus release. An old copy installs it, and from then
on looks in OrbitOS's repository. The step can go once hardly anyone runs OrbitOS 1.4 or older.

That needs a published OrbitOS release, so the first one comes before the next EDNexus release.
