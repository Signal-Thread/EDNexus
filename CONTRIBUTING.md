# Contributing to EDNexus

## Getting started

```sh
git clone --recurse-submodules https://github.com/Signal-Thread/EDNexus
dotnet build EDNexus.slnx
dotnet test --solution EDNexus.slnx         # unit tests (xUnit) — keep them green
dotnet run --project src/EDNexus.App        # the desktop app
dotnet run --project src/EDNexus.Cli -- --once   # headless validation
```

In a clone without the submodule nothing builds: run `git submodule update --init`.

Star Citizen support is a separate app, [OrbitOS](https://github.com/Signal-Thread/OrbitOS).

Requires the **.NET 10 SDK**. The journal folder is auto-detected; override with
`EDNEXUS_JOURNAL_DIR` if needed.

## Shared code: `external/Nexus`

`Nexus.Core` and `Nexus.UI` are shared with OrbitOS and live in [Signal-Thread/Nexus](https://github.com/Signal-Thread/Nexus). This repository has
it as a submodule pinned to one commit ([ADR 0002](docs/adr/0002-orbitos-in-its-own-repository.md)). To change shared code:

1. Edit it in `external/Nexus`, try it here, and open a PR in Signal-Thread/Nexus.
2. Once it is merged, move the pin here and commit it with whatever EDNexus needs for it:

   ```sh
   git submodule update --remote external/Nexus     # Nexus's main
   git add external/Nexus
   ```

Dependabot also proposes the newest pin every week. After a pull that moved the pin, run `git submodule update` (or set
`git config submodule.recurse true` once).

## Workflow

1. Pick or open an issue. Roadmap work lives under the [Epic](https://github.com/Signal-Thread/EDNexus/issues/7) and per-phase issues.
2. Branch from `main` (e.g. `phase-3-colonisation`).
3. Make the change, following the conventions in [`AGENTS.md`](AGENTS.md).
4. Validate against real journal data, and run `dotnet test --solution EDNexus.slnx`. Warnings are build
   errors (see `Directory.Build.props`), so the build must be warning-free.
5. Open a PR (the template is applied automatically), reference `Closes #<issue>`.

## Conventions

The authoritative list is in [`AGENTS.md`](AGENTS.md). The load-bearing ones:

- Only `StateTracker` mutates `CommanderState`; everything else reads it.
- Parse journal events defensively — never assume a field exists.
- OS-specific code goes behind an interface with a graceful fallback.
- Never commit journal files, secrets, or build output.

## Handing work to an agent

Tasks labelled `agent-ready` are scoped for AI agents. Use the **🤖 Agent task** issue form to
write new ones, and the agent definitions in [`.claude/agents/`](.claude/agents/) to run them.
