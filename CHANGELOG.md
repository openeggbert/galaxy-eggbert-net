# Changelog

What changes for the players of Galaxy Eggbert. The newest version is first; its part of this file is the text of its release
(`tools/release/notes.py`). The versions up to 0.5.0 were the C++ game, <https://github.com/openeggbert/galaxy-eggbert>.

## [0.6.0] — unreleased

The game is written anew in C#, on [FNA](https://fna-xna.github.io). It plays, looks and sounds as 0.5.0 did.

### Added

- **Windows:** an installer beside the zip. It needs no administrator's rights and has an uninstaller; the saved games stay.
- **Linux:** a `.deb` package beside the archive. Neither needs .NET, FFmpeg or other packages; glibc 2.35 is enough (Ubuntu 22.04,
  Debian 12).
- **The web page** again, for a browser with WebGL 2. It has its sound and music, and the saved games stay in the browser.
- **Android** again, now for Android 7 and newer.
- **Tilting** also works with a gamepad that has a motion sensor, and in the web page on a telephone (Setup, *Accelerometer*).
- **The game on MonoGame and on KNI** too, for Windows and Linux, and on KNI for the web: the packages with the engine's name. They play
  the same; they are there to compare the engines and for computers where FNA does not start.

### Changed

- The saved games are in a folder of their own, `Galaxy Eggbert .NET`, so that this version and 0.5.0 can be used side by side. The
  progress made in 0.5.0 is not taken over.
- On Android this is another application than 0.5.0's; both can be installed.
- The network game is played on a local network, or a virtual one such as ZeroTier.
