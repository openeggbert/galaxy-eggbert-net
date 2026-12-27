# Galaxy Eggbert .NET

A 3D remake of Speedy Blupi (Speedy Eggbert) in C# on .NET and [FNA](https://github.com/FNA-XNA/FNA), for Windows,
Linux, Android and the web: 78 missions in twelve worlds, demos, a world editor, network games
of up to four players, 20 languages, graphics from the classic look to Ultra.

It began as a C++ game ([galaxy-eggbert](https://github.com/openeggbert/galaxy-eggbert), up to version 0.5.0) and
was ported to C# in December 2026. Development continues here only, and this repository needs nothing of the C++
one: it holds the worlds, models, pictures and sounds, and the tools that make them.

## Build and run (Linux x64)

Needed:

- the .NET 8 SDK,
- FNA 26.08 in `~/deps/FNA` (with its submodules) and its native libraries, which `tools/native/build.sh linux-x64` builds
  into `~/deps/fna-native` (`-p:FnaHome=`, `-p:FnaNativeHome=` for other places).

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

## Other systems and engines

One source, `src/GalaxyEggbert.Game`, and a small project for each way to run it:

| Project | Engine | For |
|---|---|---|
| `GalaxyEggbert.Game` | FNA | Windows and Linux: the main one |
| `GalaxyEggbert.MonoGame` | MonoGame | Windows and Linux |
| `GalaxyEggbert.Kni` | KNI | Windows and Linux |
| `GalaxyEggbert.Android` | MonoGame | Android 7 and newer |
| `GalaxyEggbert.WebFna` | FNA | the web page (WebGL 2) |
| `GalaxyEggbert.Web` | KNI | the web page |

`GALAXY_ENGINE=MonoGame tools/run.sh` starts another engine's build. The network game is not in the web pages: a browser has no UDP.
[docs/releasing.md](docs/releasing.md) tells how the packages are made and released.

## The network game

Up to four players on a local network, or at a host address given in the Multiplayer screen. The
transport is the game's own, over UDP: port 61192 for the search for games, 61193 for the game. It does not
meet the C++ game: the two neither see nor join each other's games.

## Documents

- [docs/development.md](docs/development.md): the code, the checks, the references they compare with
- [docs/releasing.md](docs/releasing.md): the packages for each system, the release
- [docs/worlds.md](docs/worlds.md): the worlds, their format and generators, the editor
- [docs/assets.md](docs/assets.md): the pictures, sounds and models, and the tools that make them
- [docs/provenance/](docs/provenance/README.md): where everything comes from, and under which licence
- [docs/history/](docs/history/README.md): the C++ game's documents

## License

GPL version 3 (`LICENSE`) with an additional permission to combine it with FNA, MonoGame or KNI
(`LICENSE-EXCEPTION.md`). `LICENSES/` holds the licences of the parts taken from elsewhere.
