# AI in this repository

AI may write and change anything here: code, tests, build scripts, documentation, commits. The owner
decided so on 2026-12-25. The AI Contribution Policy of `../galaxy-eggbert` does not apply to this
repository, and this file does not change it there.

## Working rules

- `../galaxy-eggbert` (the C++ original) is the source of truth and is **read-only** from here, as
  are the other sibling repositories. A defect found there is reported, not fixed.
- The port keeps the original's behaviour, numbers and names; nothing is redesigned on the way.
- Assets are read from `../galaxy-eggbert`, not copied into git.
- .NET 8, x64. Only XNA 4.0 API towards the framework; FNA extensions (`*EXT`) stay in one place.
- Official FNA only, never the CNA fork of FNA3D: its effect structures differ and `Effect.Apply` fails.
- `../CLAUDE.md` (the build rules) applies: no builds in `/tmp`, shared dependencies in `~/deps`.
- Simulation arithmetic is `float` with `MathF` (bit-equal to glibc's `sinf` and friends), never
  `(float)Math.Sin(x)`. `std::lround` rounds halves away from zero.
- Commit messages carry no AI trailer. Push only when the owner asks.
- Never play real sound from a test or a trial run: start the game with `SDL_AUDIODRIVER=dummy` unless the owner
  asks to hear it.
