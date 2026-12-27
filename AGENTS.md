# AI in this repository

AI may write and change anything here: code, tests, build scripts, documentation, commits. The owner
decided so on 2026-12-25.

## Working rules

- This is the only Galaxy Eggbert that is developed (the owner, 2026-12-27). It must not depend on
  `../galaxy-eggbert`, the C++ game it was ported from, nor on CNA: not in the build, the tests, the tools or
  at run time. There is no web and no Android version.
- `../mobile-eggbert` (the 2D original) and `../speedyblupi-data` (its scenes) are read-only sources for some
  asset tools and audits. The game, its build and its tests need neither.
- The game's behaviour is held by references (`docs/development.md`, "References"). A change of it is
  deliberate: update them in the same commit and say why.
- .NET 8, x64. Only XNA 4.0 API towards the framework; FNA extensions (`*EXT`) stay in one place.
- Official FNA only, never the CNA fork of FNA3D: its effect structures differ and `Effect.Apply` fails.
- `../CLAUDE.md` (the build rules) applies: no builds in `/tmp`, shared dependencies in `~/deps`.
- Simulation arithmetic is `float` with `MathF` (bit-equal to glibc's `sinf` and friends), never
  `(float)Math.Sin(x)`. `std::lround` rounds halves away from zero.
- Generated assets are not edited by hand: change the generator (`docs/assets.md`, `docs/worlds.md`).
- Commit messages carry no AI trailer. Push only when the owner asks.
- Never play real sound from a test or a trial run: start the game with `SDL_AUDIODRIVER=dummy` unless the owner
  asks to hear it (the scripts in `tools/` do).
