// OrbitOS.Cli: headless harness for the Star Citizen libraries (EXPERIMENTAL). Read-only on the
// game's files; --sc-ship and --sc-trade use the network.
//
// Usage: dotnet run --project src/OrbitOS.Cli -- [options]
//   [--sc-log <Game.log>] [--watch] [--events]
//               replay Star Citizen's Game.log (auto-detected, or the given file, e.g. one from logbackups)
//               and print the derived session; --watch then follows the live file, --events prints every
//               recognised event.
//   --sc-telemetry [port] [seconds] [--sc-passphrase <p>] [--dump <file>]
//               probe the game's local gRPC telemetry (127.0.0.1:2942 by default) and stream it for a while
//               (default 15 s), printing a summary each second; --dump writes every raw frame as JSON lines.
//   --sc-ship <name or class>
//               look a vehicle up on the Star Citizen Wiki API and print its specs.
//   --sc-trade [scu] [budget] [--from <place>]
//               print the most profitable single-hop UEX trade runs (default 96 SCU, 100000 aUEC), then a route
//               that starts at <place> (e.g. Area18, or "Pyro > Checkmate"; unset: anywhere) and ends in a loop.
//   --sc        accepted and ignored, for commands written for the old `EDNexus.Cli --sc` mode.
// Exit status: 0 ok; 1 nothing found (no Game.log, game not answering, no vehicle/route); 2 usage error.

return await OrbitOS.Cli.StarCitizenHarness.RunAsync(args);
