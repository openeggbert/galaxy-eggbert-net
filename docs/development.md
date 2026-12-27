# Development

## The code

| | |
|---|---|
| `src/GalaxyEggbert.Core/` | the worlds, the rules, the simulation and the network game's messages; no FNA |
| `src/GalaxyEggbert.Game/` | the program: `Host/` (phases, input, tick order, drawing), `Render/`, `Shaders/`, `Engine/`, `Editor/`, `Ui/`, `Text/`, `Net/`, `Demo/`, `Files/`, `Platform/` (what the engines and systems do differently) |
| `src/GalaxyEggbert.{MonoGame,Kni,Android,Web,WebFna}/` | the same sources over another engine or for another system; `Game.props` is what all share |
| `tests/GalaxyEggbert.Tests/` | the unit tests; `tests/reference/` and `tests/golden/` hold what they and the scripts compare with |
| `Content/`, `avatars3d/`, `textures3d/`, `worlds3d/` | the pictures, sounds and music, the models, the worlds ([assets.md](assets.md), [worlds.md](worlds.md)) |
| `tools/` | the checks, the world generators and the makers of the assets |
| `plans/` | the worlds' briefs and the audits; `mobile-eggbert-reference/` describes the 2D original |
| `docs/history/` | the documents of the C++ game this one was ported from; comments in the code that name `plan.md`, `NEXT.md`, `REMAKE-ANALYSIS.md` or `handoff.md` mean these |

## Checks

Each is silent and draws on a display of its own (`xvfb-run`). The scripts start the last Release build:
`tools/dotnet3.sh build src/GalaxyEggbert.Game -c Release`.

| Command | What it shows | Takes about |
|---|---|---|
| `tools/dotnet3.sh test tests/GalaxyEggbert.Tests -c Release` | tables, worlds, terrain meshes, network messages, and a minute of simulation in every world | 1-2 min |
| `tools/verify_golden_trace.sh` | Blupi moves as he always did, tick by tick | 6 s |
| `tools/verify_golden_frames.sh` | the picture at each graphics level | 1 min |
| `tools/verify_demos.sh` | the main menu's demos end as recorded | 40 s |
| `tools/verify_death_sounds.sh` | a death sounds once | 15 s |
| `tools/verify_lava_depth.py` | a ghost Blupi before and behind lava | 15 s |
| `tools/autoplay_all.sh [worldNNN ...]` | every mission can be played to its end by its script | 20 min (`AUTOPLAY_JOBS=N` at once, 3 by default) |
| `tools/net_players.sh all [name ...]` | network games of two to four players | 15 min for all |
| `tools/qa_live.sh <out> <steps>` | screenshots of a scripted visit (`tools/qa_steps/`) | |

`tools/campaigncheck.py`, `levelcheck.py`, `flightcheck.py` and `watercheck.py` check worlds without the game. Many
of `levelcheck.py`'s findings are known: compare them before and after a change.

What to run after a change:

- gameplay: the unit tests, the golden trace, the demos, the affected missions;
- drawing: the unit tests, the golden frames, a look at the affected worlds (998 shows every block and object);
- a world: see [worlds.md](worlds.md);
- the network: `tools/net_players.sh all`.

## The other engines and systems

`GALAXY_ENGINE=MonoGame` or `Kni` runs `tools/run.sh` and the checks over that engine (build its project first). Their golden frames
may differ from FNA's by 0.015 (root mean square), nearly all of it Ultra's film grain.

Each effect is compiled twice (`tools/shaders/build.sh`): `.fxb` for FNA, `.mgfx` for MonoGame and KNI, whose compiler has traps that the
scripts beside it look after:

- it leaves out a register that a shader does not read and then shifts all after it (`check_mgfx.py`; the `#ifdef MGFX` lines);
- it writes 16-bit arithmetic for telephones and an `#extension` that browsers refuse (`fit_mgfx.py`);
- MonoGame gives a texture to a sampler by its place, not by its name (`samplers.py`).

A shader that an engine refuses is left out with a line in the log ("the shader ... failed"): the game goes on without shadows, say.

The web pages are tried with `node tools/try_web.mjs <folder>`; without the graphics card High and Ultra take minutes there, so set
`CHROME_GPU="--use-angle=gl-egl"`. .NET in the browser can be called back by C only through a static method, and FNA's page works only
compiled ahead of time: .NET's interpreter there mixes up SDL's 64-bit flags. How the packages are made is in [releasing.md](releasing.md).

## References

`tests/reference/*.txt` and `tests/golden/golden_trace.txt` were written by the C++ game. They still hold, so the
port plays exactly as it did. The pictures in `tests/golden/` are this game's own (2026-12-27); they differed from the
C++ game's by at most 0.7 % (root mean square).

A deliberate change of the simulation, a table or a world changes them. Look at what failed first, then:

```bash
REFERENCE_UPDATE=1 tools/dotnet3.sh test tests/GalaxyEggbert.Tests -c Release
GOLDEN_UPDATE=1 tools/verify_golden_trace.sh
GOLDEN_UPDATE=1 tools/verify_golden_frames.sh
```

and read the difference in git. A change of the simulation also invalidates the recorded demos: raise
`kDemoSimulationRevision` (`src/GalaxyEggbert.Game/Demo/DemoReplay.cs`) and record them again with
`tools/record_demo.sh` (the commands are in `docs/history/handoff.md`, "Main-menu demos", with a build folder as
the first argument that is no longer given).

## Environment variables for looking at the game

`GALAXY_USER_DIR` (the player's folder), `GALAXY_EFFECTS` (0, low, medium, high, ultra), `GALAXY_TEXTURES`,
`GALAXY_TILT=0,-0.2,0.2` (an accelerometer leaning so, a second each), `GALAXY_PERF=1` (times in the log), `GALAXY_SOUND_LOG=1` (each sound asked for and started), `GALAXY_NET_*`
(`tools/net_players.sh`), `AUTOPLAY_SHOTS=N` (a picture every N ticks of a script), `AUTOPLAY_REALTIME=1`.
