# Spawn Capacity for SwiftlyS2

An experimental CS2 server plugin for maps that ship with too few native T and CT spawn points. Built for Zombie Escape, Zombie Riot and Zombie Mod, but not tied to a specific game-mode plugin.

- Registers real `info_player_terrorist` / `info_player_counterterrorist` entities with the engine. No player teleport, team-limit patch or fixed 16-unit offset.
- Targets **32 usable T + 32 usable CT** by default. Existing usable points count independently for each side; all original entities are left alone.
- Uses a standing player hull, stable floor checks, cross-team spacing and a short walk-out test. Generated points must have a traversable path back to a same-team map spawn. Manually specified points are checked too.
- Opt-in by exact map name. If neither safe geometry nor configured points can meet the target, it reports a shortfall rather than filling it with invalid spawns.

## Install and verify

Requires **SwiftlyS2 1.5.1** or a compatible API and a .NET 10 build environment.

1. Build with `dotnet build src/SpawnCapacity.csproj -c Release`, or download the build artifact from GitHub Actions.
2. Put `SpawnCapacity.dll` in `game/csgo/addons/swiftlys2/plugins/SpawnCapacity/`. Do not ship a second copy of the SwiftlyS2 runtime with the plugin.
3. Load a map once to create `maps/<exact_map_name>.json`, then review it and set `"Enabled": true`. You can also create it in advance using the [example](examples/ze_beyond_the_boundary.json), which opts in one Workshop map but does not supply certified coordinates.
4. Load the map. Hot-loading the plugin during live play does not add points until the next map load. Run `sw_spawncapacity_status` from the server console to see usable original points, registered additions and targets.
5. On a test server, compare `bot_add_t` and `bot_add_ct` before and after, play through multiple round restarts and a map reload, and walk through the added spawn area. Check first-person headroom, spawn overlap, route out of the spawn area, and any map-specific infection or teleporter behavior. Verify the actual humans + bots your mode needs before using it in production.

Disable a map by setting `"Enabled": false` and changing maps. To uninstall, unload the plugin and change maps. Unloading does not remove points during a live round. Avoid testing this together with another spawn expansion plugin or an overlapping Stripper patch.

### Configuration

Optional [`defaults.json`](examples/defaults.json) goes next to `SpawnCapacity.dll`. It is read each map load:

- `AutoCreateMapConfig` (default `true`) writes a missing map file once. Set it to `false` to require manually created files.
- `MapDefaults` supplies values for **new files only**. Its `Enabled` defaults to `false`: a generated template does not add spawns until you opt in. If you explicitly set it to `true`, a new map can gain validated spawns on its first load. Do not put map-specific `Points` in `MapDefaults`.
- Existing map files are never overwritten or merged with new defaults, and older files that omit `Enabled` remain active. Invalid JSON or invalid settings are logged and the plugin does not add spawns on that load.

Per-map keys:

| Key | Default | Description |
| --- | --- | --- |
| `Enabled` | true (existing files); false (new templates) | Whether to add spawn points on map load. |
| `TargetT`, `TargetCT` | 32 each | Target per-side counts, 1–64; does not remove extra map spawns. |
| `Radius` | 224 | Maximum XY search distance in game units from each usable original spawn (40–320). |
| `Spacing` | 40 | Horizontal clearance between new points and existing/planned points (40–96). |
| `MaxProbes` | 360 | Upper bound on distinct candidate probes per map (16–800). |
| `AutoGenerate` | true | Search near same-team original points after checking manual candidates. |
| `Points` | [] | Optional explicit points; each uses `Team` (`T`/`CT`), `X`, `Y`, `Z`, `Yaw`. Use feet coordinates. |

For cramped or scripted spawn rooms, start with hand-placed points and `"AutoGenerate": false`. Snapshot geometry checks cannot foresee later moving doors, teleport triggers, crowd movement or scripts. The plugin does not generate NAV meshes, override server max players or guarantee that the engine or another plugin will admit 64 players. If a particular server build computes a fixed team cap before runtime entities are available, use map-load entity edits such as StripperCS2 for that map.

**Validation status:** Compiled against SwiftlyS2 1.5.1; Offline tests cover configuration generation and planner limits, collision decisions, placement and shortfalls. Live CS2 entity registration timing, first-person clearance and bot admission must be verified on a test server.

## Development

```sh
dotnet run --project tests/Tests.csproj -c Release
dotnet build src/SpawnCapacity.csproj -c Release
```

GPL-3.0-or-later. See [LICENSE](LICENSE).
