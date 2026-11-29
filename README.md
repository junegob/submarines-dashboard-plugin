# Submarines Dashboard — Dalamud plugin

Dalamud plugin that reports a character's free company submarine fleet to a
[Submarines Dashboard](https://github.com/junegob/submarines-dashboard-plugin) backend,
using ingest contract **v1** (`POST {baseUrl}/api/v1/ingest`).

> **Status: functional, pending in-game verification.** The HTTP, contract, opt-in,
> workshop-reading and UI layers are implemented and tested; the reader compiles against
> Dalamud API 15 but has not run inside a live client yet. See
> [Game-state reading](#game-state-reading).

## What it does

- Registers `/sdispatch`, which sends a report for the current character.
- Hooks `IClientState.Login` and attempts a report automatically after login.
- Polls the workshop while the client is running and reports whenever the fleet state
  changes, which covers dispatching and collecting submarines. Polling is throttled
  (default 15 s), main-thread only, and sends nothing unless the character is opted in.
- Caches the last snapshot it could read and, on logout, sends it if it differs from what
  the server already has. This closes the "dispatch then log out within one poll" gap; the
  workshop pointer is usually gone by then, so no fresh read is attempted.
- Builds a v1 payload from a fresh workshop snapshot and posts it with
  `Authorization: Bearer <token>`.
- Retries transient failures (network errors, timeouts, HTTP 408/429/5xx) up to three
  attempts with exponential backoff. Never retries 4xx responses.

## Opt-in behaviour

Reporting is **opt-in per character and off by default**.

- `Configuration.AllowedCharacters` starts as an **empty list**. An empty list means every
  character is opted out.
- A character is identified by home world id **and** character name (`CharacterKey`).
- A character that is not on the list causes **zero HTTP requests**. The opt-in check runs
  before the workshop state is read, so no game data is collected for opted-out characters.
- Nothing is cached between reports. Each report re-reads the character identity and the
  workshop state, and the identity is checked again after the payload is built. If the
  character changed while the payload was being built, the payload is discarded. A payload
  captured for one character can never be sent for another.

To opt a character in:

1. Log in with that character and run `/sdispatch whoami`. It prints the character name,
   world name and numeric **world id**, plus the current opt-in state.
2. Edit `%APPDATA%\XIVLauncher\pluginConfigs\SubmarinesDashboard.json` and add an entry:

   ```json
   "AllowedCharacters": [
     { "WorldId": 4028, "Name": "Aether Sailor" }
   ]
   ```

3. Reload the plugin (or restart the game). `/sdispatch whoami` should now say `opted IN`.

Name matching is exact (case-sensitive). A different world id or a different spelling is
not a match.

## Configuration

The plugin writes defaults to `%APPDATA%\XIVLauncher\pluginConfigs\SubmarinesDashboard.json`
on first load. Edit that file and reload the plugin.

| Key | Default | Meaning |
| --- | --- | --- |
| `BaseUrl` | `""` | Backend origin, e.g. `https://submarines.example.com`. Must be absolute `http`/`https`. |
| `IngestToken` | `""` | Bearer token for the ingest endpoint. |
| `TimeoutSeconds` | `15` | Per-attempt HTTP timeout, clamped to 5–120 seconds. |
| `AllowedCharacters` | `[]` | Explicit per-character opt-in allowlist. |

Token handling:

- The token comes only from configuration; nothing is hardcoded.
- It is sent only to `{BaseUrl}/api/v1/ingest`.
- It is never written to logs or chat. Log messages contain attempt numbers and status
  codes only.
- Dalamud stores plugin configuration as plain text. Use a dedicated ingest token, keep the
  config file private, and rotate the token if it is exposed.

If `BaseUrl` or `IngestToken` is missing, the plugin skips the report and makes no request.

## Contract (v1)

Request: `POST {baseUrl}/api/v1/ingest` with header `Authorization: Bearer <token>` and
`Content-Type: application/json`.

```json
{
  "batchId": "sd-20261129100000-0123456789abcdef0123456789abcdef",
  "capturedAt": "2026-11-29T10:00:00.000Z",
  "fc": { "name": "Crimson Fleet", "world": "Ragnarok", "character": "Aether Sailor" },
  "submarines": [
    {
      "slot": 1,
      "name": "Unsinkable II",
      "rank": 96,
      "sectors": ["A-1", "B-2"],
      "routeLabel": "O-9 loop",
      "ceruleumTanks": 140,
      "repairKits": 8,
      "departedAt": "2026-11-29T04:00:00.000Z",
      "returnAt": "2026-11-29T16:00:00.000Z"
    }
  ]
}
```

- `sectors`, `routeLabel`, `departedAt` and `returnAt` are optional and are omitted when
  unknown. `departedAt`/`returnAt` are always sent together, with `returnAt` after
  `departedAt`.
- Timestamps are UTC ISO 8601 with millisecond precision.
- One to four submarines, unique slots 1–4, at most five sector codes per submarine.
- The payload builder validates these rules locally and refuses to send an invalid payload
  instead of letting the backend return 422.
- Response: `200 {"data":{"createdFc":bool,"accepted":int,"skipped":int}}`. `401`, `413` and
  `422` are terminal failures.

The read-only fixtures copied from the backend live in `fixtures/ingest/v1/` and are used by
the contract tests.

## Build

Requirements:

- .NET SDK 10 (built with 10.0.404).
- Dalamud installed, or `DALAMUD_HOME` pointing at a Dalamud dev directory.
- `Dalamud.NET.Sdk` **15.0.0** from nuget.org (restored automatically).

```powershell
dotnet build -c Release
```

Output: `bin\Release\SubmarinesDashboard\latest.zip`, plus the unpacked manifest and
assembly in `bin\Release`.

### Target framework

The project targets **`net10.0-windows`**, not `net9.0`. The installed Dalamud is API 15
(`Dalamud.dll` 15.0.4.1), which is built for .NET 10. Building the plugin for `net9.0`
fails with:

```
error CS1705: Assembly 'Dalamud' ... uses 'System.Runtime, Version=10.0.0.0' ...
which has a higher version than referenced assembly 'System.Runtime'
with identity 'System.Runtime, Version=9.0.0.0'
```

So `net10.0-windows` (the Dalamud.NET.Sdk default for API 15) is required to match current
Dalamud.

## Install

### From the custom plugin repository

1. In game, open `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Add:
   `https://junegob.eu/submarines/dalamud/repo.private.json`
3. Save, then open `/xlplugins`, search for **Submarines Dashboard** and install it.

Dalamud fetches the manifest from this site; the plugin itself comes from the
GitHub release asset
`https://github.com/junegob/submarines-dashboard-plugin/releases/latest/download/latest.zip`.
**The repository must be public**, because Dalamud downloads the asset without
credentials.

Publishing an update means: bump `<Version>` in the project file, build in
Release, tag a release, upload `bin\Release\SubmarinesDashboard\latest.zip` as
`latest.zip`, then bump `AssemblyVersion` and `LastUpdate` in the manifest.
Dalamud offers the update once the manifest version is newer than the installed
one.

> The manifest is `repo.private.json`, which sets `IsHide: true`: the plugin is
> installed but stays out of the installer list unless hidden plugins are shown.
> The public `repo.json` on the same site lists another plugin (No More Crafting
> Noises) and deliberately does not contain this one.

### Manual / dev install

1. Build in Release.
2. Copy `SubmarinesDashboard.dll` and `SubmarinesDashboard.json` into
   `%APPDATA%\XIVLauncher\devPlugins\SubmarinesDashboard\`.
3. Enable dev plugins in `/xlsettings` if they are disabled, then load the plugin in
   `/xlplugins`.

## Commands

| Command | Action |
| --- | --- |
| `/sdispatch` | Send a report now. |
| `/sdispatch whoami` | Show current character, world id and opt-in status. |
| `/sdispatch help` | Show command help. |

The login hook attempts one report automatically after login. If the character is not opted
in, nothing is read and no request is made.

## Tests

```powershell
dotnet test tests\SubmarinesDashboard.Tests\SubmarinesDashboard.Tests.csproj
```

The test project links the Dalamud-free source files, so it does not need a game client or a
Dalamud installation. It covers:

- round-tripping both backend fixtures through the DTOs byte-for-byte (field names,
  optional-field omission, UTC timestamp format);
- payload validation rules (slots, sectors, timers, ranges);
- empty-by-default allowlist and exact `CharacterKey` matching;
- the coordinator's zero-request behaviour for opted-out characters, missing config and a
  stubbed reader;
- discarding a payload when the character changes before sending;
- no reuse of a previous character's payload;
- bearer header, endpoint path, retry limits, non-retryable 401, and token-free logs.

Current result: **33 passed, 0 failed**.

## Game-state reading

`GameSubmarineStateReader` reads, in one pass per report:

| Value | Source |
| --- | --- |
| FC name and id | `InfoProxyFreeCompany.Instance()` |
| Four workshop slots | `HousingManager.Instance()->WorkshopTerritory->Submersible.Data` |
| Name, rank | `HousingWorkshopSubmersibleSubData.Name`, `.RankId` |
| Voyage timers | `.RegisterTime`, `.ReturnTime` (unix seconds; both or neither) |
| Sectors | `.CurrentExplorationPoints` bytes → `SubmarineExploration` destination → the short code in parentheses (e.g. `J`), falling back to the row id |
| Tanks and kits | items 10155 and 10373 counted in the four player bags |

Compile-time verification only. The following need a live client:

- whether `WorkshopTerritory` is populated outside the workshop zone (if not, the report
  fails and logs a debug line, which is the safe outcome);
- whether the exploration bytes are sheet row ids on the current patch;
- whether tanks and kits should be counted from the player bags or the FC chest. The
  current choice matches the stated "in the character" requirement.

`StubSubmarineStateReader` remains in the repo, used by unit tests and as a reference.

## Windows

- **Settings** (`/sdispatch config`, the plugin's settings button, or the config UI callback):
  backend URL, ingest token, timeout, and the per-character allowlist with an "add current
  character" button. Saving writes the plugin config immediately.
- **Status** (main UI callback): shows whether the backend is configured and whether the
  current character is opted in, with "Report now" and "Settings" buttons.

Both windows satisfy Dalamud's plugin validation; there is no separate settings file to edit.

## Not implemented


- **`routeLabel` capture.** The field is supported by the DTO and sent when set, but there is
  no in-game source for it yet.
- **Scheduled/queued reporting.** The change watcher only runs while the game is open; there
  is no report queue, no retry across game sessions and no offline persistence.
- **History/backfill.** Only the current state is reported.
- **Telemetry.** None. The only network destination is the configured backend.

## What was verified

- The project restores and builds against the locally installed Dalamud 15.0.4.1.
- All API members used by `Plugin`, `Configuration` and `DalamudCharacterIdentityProvider`
  were checked by compiling against that assembly (for example `IClientState.Login`,
  `IPlayerState.CharacterName` / `HomeWorld`, `ICommandManager`, `IChatGui.Print`,
  `IPluginLog`).
- Unit tests pass without Dalamud installed.
- Not verified: behaviour inside a running game client (no game client was used), including
  whether the character identity provider returns the expected values at login, and the
  actual workshop-reading implementation, which does not exist yet.





