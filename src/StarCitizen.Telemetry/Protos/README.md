# Official telemetry schemas

`sc/game/telemetry/v1/api.proto` and `types.proto` are unmodified copies of the schemas in the
Star Citizen SDK, <https://github.com/cig-oss/starcitizen-sdk>, release `sc-5.0.4`
(game version Star Citizen Alpha 5.0).

They are not covered by this repository's MIT licence. Copyright Cloud Imperium Games; licensed under
the Star Citizen Developer Terms and Licence (`LicenseRef-StarCitizen-Developer-Terms`), included here
as `LicenseRef-StarCitizen-Developer-Terms.txt`. The C# that Grpc.Tools generates from them at build
time is an adaptation under the same terms.

EDNexus is unofficial and independent. It is neither endorsed nor supported by Roberts Space
Industries or Cloud Imperium Games.

To update: copy both files from the SDK release that matches the live game and change the release
named above. Schemas can change in any game patch (see the SDK's SCHEMAS.md).
