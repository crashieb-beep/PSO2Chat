# Snowcloak bridge checks

From the repository root, run `dotnet run --project tests/Snow/SnowChecks.csproj` with the .NET 10 SDK. This console project links the production bridge directly and supplies a small in-memory substitute for the Dalamud call gates. It has no external dependencies and makes no network calls.

Checks cover opt-in and opt-out, missing or incompatible providers, token and event naming, grants, connection changes, callback queuing, pair identity and visibility, payload limits, both extension callbacks, duplicate notifications, redraw retries, pauses during a retry, throttling and shutdown. A failing check throws an exception and returns a nonzero exit code.

The mock represents Snowcloak V1.4. It does not check real game rendering, server delivery or another player's settings.

