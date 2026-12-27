# AI in this repository

AI may write and change anything here: code, tests, build scripts, documentation, commits. The owner
decided so on 2026-12-25.

## Working rules

- This is the only Galaxy Eggbert that is developed (the owner, 2026-12-27). It must not depend on
  `../galaxy-eggbert`, the C++ game it was ported from, nor on CNA: not in the build, the tests, the tools or
  at run time.
- `../mobile-eggbert` (the 2D original) and `../speedyblupi-data` (its scenes) are read-only sources for some
  asset tools and audits. The game, its build and its tests need neither.
- The game's behaviour is held by references (`docs/development.md`, "References"). A change of it is
  deliberate: update them in the same commit and say why.
- FNA is the main engine, for Windows, Linux and the web; the same sources also run over MonoGame (Android too) and KNI
  (`README.md`, "Other systems and engines"). Only XNA 4.0 API in the game's code: what an engine or a system does its own way is in
  `src/GalaxyEggbert.Game/Platform/`. A change there or in the drawing is to be looked at over the other engines too.
- .NET 8 on computers, .NET 10 for Android and the web (`~/deps/dotnet10`).
- Official FNA only, never the CNA fork of FNA3D: its effect structures differ and `Effect.Apply` fails.
- `../CLAUDE.md` (the build rules) applies: no builds in `/tmp`, shared dependencies in `~/deps`.
- Simulation arithmetic is `float` with `MathF` (bit-equal to glibc's `sinf` and friends), never
  `(float)Math.Sin(x)`. `std::lround` rounds halves away from zero.
- Generated assets are not edited by hand: change the generator (`docs/assets.md`, `docs/worlds.md`).
- Commit messages carry no AI trailer. Push only when the owner asks.
- Never play real sound from a test or a trial run unless the owner asks to hear it, and leave no game running. Start it with `play` or
  `play_hidden` of `tools/game.sh`, which see to both. By hand: `SDL_AUDIODRIVER=dummy` silences FNA only; MonoGame and KNI need
  `ALSOFT_DRIVERS=null,pulse`. `timeout` ends the wrapper (`xvfb-run`), not always the game under it: `setpriv --pdeathsig KILL dotnet ...`
  does, and `pgrep -af GalaxyEggbert.dll` shows what is left.
