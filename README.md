# Galaxy Eggbert .NET

A 3D remake of Speedy Blupi (Speedy Eggbert) in C# on .NET 8 (x64) and
[FNA](https://github.com/FNA-XNA/FNA): 78 missions in twelve worlds, demos, a world editor, network games
of up to four players, 20 languages, graphics from the classic look to Ultra.

It began as a C++ game ([galaxy-eggbert](https://github.com/openeggbert/galaxy-eggbert), up to version 0.5.0) and
was ported to C# in December 2026. Development continues here only, and this repository needs nothing of the C++
one: it holds the worlds, models, pictures and sounds, and the tools that make them.

## Build and run (Linux x64)

Needed:

- the .NET 8 SDK,
- FNA 26.08 in `~/deps/FNA` (with its submodules) and its native libraries in
  `~/deps/fna-native-26.08/linux-x64` (`-p:FnaHome=`, `-p:FnaNativeHome=` for other places).

```bash
tools/run.sh                  # builds and starts the game
NOBUILD=1 tools/run.sh        # starts the last build
tools/run.sh --mission 11     # starts mission 11 at once
tools/dotnet3.sh test tests/GalaxyEggbert.Tests -c Release
```

`tools/dotnet3.sh` is `dotnet` kept to three processor cores.

FNA draws with Vulkan by default; `FNA3D_FORCE_DRIVER=OpenGL` chooses OpenGL. The player's files are
in the user's data folder under `Galaxy Eggbert .NET`, apart from the C++ game's (`--user <folder>`
or `GALAXY_USER_DIR` for another place). The compiled shaders are part of the repository;
`tools/shaders/build.sh` makes them again.

Windows is not built or tried yet. There is no web and no Android version.

## The network game

Up to four players on a local network, or at a host address given in the Multiplayer screen. The
transport is the game's own, over UDP: port 61192 for the search for games, 61193 for the game. It does not
meet the C++ game: the two neither see nor join each other's games.

## Documents

- [docs/development.md](docs/development.md): the code, the checks, the references they compare with
- [docs/worlds.md](docs/worlds.md): the worlds, their format and generators, the editor
- [docs/assets.md](docs/assets.md): the pictures, sounds and models, and the tools that make them
- [docs/provenance/](docs/provenance/README.md): where everything comes from, and under which licence
- [docs/history/](docs/history/README.md): the C++ game's documents

## License

GPL version 3 (`LICENSE`) with an additional permission to combine it with FNA
(`LICENSE-EXCEPTION.md`). `LICENSES/` holds the licences of the parts taken from elsewhere.
