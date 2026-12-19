# Vintage Surfers

An endless runner for Vintage Story 1.23 — a Subway Surfers parody built on the new Collision API.

The world generates as usual, but an ancient three-lane road runs east from the spawn: straight for long stretches,
now and then turning 5–10° onto a diagonal. It cuts through hills behind retaining walls, crosses valleys and the sea on
viaducts and is paved with the local stone. Your Seraph — bald, naked and without any character creation — sprints down
it while a shiver chases them. Dodge ruins, collect rusty gears, and spend them on hair, beards, clothes and upgrades.

## Features

- **Its own world type.** Pick the *Vintage Surfers* playstyle when creating a world. No hunger, cold, storms,
  monsters or block breaking; the clock stands still at mid-morning.
- **Obstacles on the Collision API.** Barricades and fallen logs to jump, broken arches to slide under, ruined walls to
  dodge and stone caravans with plank ramps to run along. They are entities whose colliders are registered in
  `world.CollisionScene`, turned with the track heading, so they line up on the diagonals too and you can run on the roofs.
- **A new layout every run.** Obstacles, gears and boosters are dealt from hand-made patterns by a seeded generator shared
  by client and server. A validator checks thousands of runs: there is always a way through.
- **Boosters.** Glider (flight, with a vanilla glider unfolding on your back), gear magnet, jumping boots, score ×2 and
  crates. Temporal gears are rare: they buy a revive (1, 2, 4… per run).
- **The shiver.** Right behind you at the start, back again after a stumble — stumble twice and it catches you.
- **The shop.** Every Seraph skin part (hair, hair colour, beards and moustaches, eyes, skin, underwear, expression,
  voice), all vanilla clothes, longer boosters and a permanent score multiplier, paid in rusty gears.
- **Chunk loading for a fast runner.** The server only generates and sends chunks inside the chase camera's view along
  the track (a wedge ahead plus a small radius) and pre-generates the corridor ahead.

## Controls

| Input | Action |
|---|---|
| `A` / `D`, `←` / `→` | Change lanes |
| `Space`, `W`, `↑` | Jump (in the lobby: start a run) |
| `Shift`, `S`, `↓` | Slide (in the air: drop) |
| `B` | Shop (in the lobby) |

The movement keys follow your bindings in the controls settings.

## Admin commands

| Command | Effect |
|---|---|
| `/vsurf track info [upTo]` | Origin, deck height, spawn and the heading schedule |
| `/vsurf track stats [from] [to]` | Checks the generated road (paved, clear, dry) in the server log |
| `/vsurf pregen [upTo]` | Generates the corridor ahead of time |
| `/vsurf debug obstacles\|colliders\|clear [seed] [from] [to]` | Lays out a run's obstacles and checks their colliders |
| `/vsurf gears <rusty> [temporal]` | Adds gears to your bank |
| `/vsurf resetprofile` | Forgets your bank, record and purchases |

## Building and testing

Set `VINTAGE_STORY` to the game folder, then:

- `./build.sh` (or `build.ps1`) builds and packages the mod into `Releases/`.
- `dotnet run --project VintageSurfers.Tests -c Release` runs the unit tests: track geometry, layout fairness over
  2000 seeds × 6 km, colliders, prices, packets.
- `python3 Tests/run-server-smoke.py` creates a Vintage Surfers world on a disposable dedicated server and checks the
  generated road and the obstacle colliders (also on a diagonal) in real chunks.
- `python3 tools/obstacle_shapes.py` regenerates the obstacle models and their colliders from one description.

Singleplayer only. If you use Dynamic Camera, turn it off in this world: it tilts the camera on every lane change.

---

Пародия на Subway Surfers для Vintage Story 1.23 на новом Collision API: трасса через обычный мир, шивер позади,
ржавые шестерёнки и магазин для голого лысого Сирафа.
