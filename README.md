# Galaxy Eggbert .NET

A port of [Galaxy Eggbert](https://github.com/openeggbert/galaxy-eggbert) from C++/CNA to C# on
.NET 8 (x64) and [FNA](https://github.com/FNA-XNA/FNA). It keeps the original's behaviour, numbers
and pictures: the missions, demos, menus, world editor, the graphics levels Off, High and Ultra,
and the network game.

## Build and run (Linux x64)

Needed:

- the .NET 8 SDK,
- the original's repository beside this one (`../galaxy-eggbert`, or `GALAXY_ASSETS` for `tools/run.sh`):
  its worlds, models, pictures and sounds are read from there,
- FNA 26.08 in `~/deps/FNA` (with its submodules) and its native libraries in
  `~/deps/fna-native-26.08/linux-x64` (`-p:FnaHome=`, `-p:FnaNativeHome=` for other places).

```bash
tools/run.sh                  # builds and starts the game
NOBUILD=1 tools/run.sh        # starts the last build
tools/run.sh --mission 11     # the original's options work here too
tools/dotnet3.sh test tests/GalaxyEggbert.Tests -c Release
```

`tools/dotnet3.sh` is `dotnet` kept to three processor cores.

FNA draws with Vulkan by default; `FNA3D_FORCE_DRIVER=OpenGL` chooses OpenGL. The player's files are
in the user's data folder under `Galaxy Eggbert .NET`, apart from the C++ game's (`--user <folder>`
or `GALAXY_USER_DIR` for another place). The compiled shaders are part of the repository;
`tools/shaders/build.sh` makes them again.

## The network game

Up to four players on a local network, or at a host address given in the Multiplayer screen. The
transport is the port's own, over UDP: port 61192 for the search for games, 61193 for the game.

- It does not meet the C++ game: the two neither see nor join each other's games.
- The original's gamer services server (accounts, games over the internet) is not supported.

`tools/net_players.sh all` plays the original's network scenarios, each player in an instance of
its own on a private display, without sound.

## License

GPL version 3 (`LICENSE`) with an additional permission to combine it with FNA
(`LICENSE-EXCEPTION.md`).
