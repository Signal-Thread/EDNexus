This wiki documents **SignalThread.Elite**, the .NET library behind [EDNexus](https://github.com/Signal-Thread/EDNexus). It reads the Elite Dangerous player journal and talks to the community services around the game. It has no dependency on EDNexus or on any package.

Start with [Getting started](Getting-started.md), then read the guide for the part you need:

| Guide | Namespace | Use it to |
|---|---|---|
| [Journal](Journal.md) | `SignalThread.Elite.Journal` | Find the journal, replay the current session and follow live events |
| [EDDN](EDDN.md) | `SignalThread.Elite.Eddn` | Turn journal events into EDDN messages and upload them |
| [Inara](Inara.md) | `SignalThread.Elite.Inara` | Send a commander's events to Inara, and read from it |
| [Spansh](Spansh.md) | `SignalThread.Elite.Spansh` | Search stations, systems and bodies, and plot routes |
| [EDSM, EDAstro, EliteBGS and Galnet](Lookups.md) | `Edsm`, `EliteBgs`, `Galnet` | Look up systems, points of interest, factions and news |
| [Raven Colonial](Raven-Colonial.md) | `SignalThread.Elite.RavenColonial` | Read colonisation projects and carriers, and report deliveries |
| [Results and errors](Results-and-errors.md) | all | Handle failures, limits and cancellation |

The [API reference](https://github.com/Signal-Thread/EDNexus/wiki/API-reference) lists every public type and member.

## Looking for something else?

- Using the EDNexus app: the [README](https://github.com/Signal-Thread/EDNexus#readme).
- Writing an EDNexus plugin: the [plugin guide](https://github.com/Signal-Thread/EDNexus/blob/main/docs/PLUGINS.md). Plugins use `EDNexus.Plugins.Abstractions`, not this library.
- Working on the code: [CONTRIBUTING](https://github.com/Signal-Thread/EDNexus/blob/main/CONTRIBUTING.md).
- Star Citizen: [SignalThread.Orbit](https://github.com/Signal-Thread/OrbitOS/wiki), in OrbitOS's wiki.

SignalThread.Elite is unofficial and MIT licensed. It is not affiliated with or endorsed by Frontier Developments.
