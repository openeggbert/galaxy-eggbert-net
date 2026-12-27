#!/usr/bin/env python3
"""The text of a release: notes.py [folder-with-the-packages]
The version's part of CHANGELOG.md, then the packages that are in the folder and what each is for."""
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
version = (REPO / "VERSION.txt").read_text().strip()
part = re.search(rf"^## \[{re.escape(version)}\][^\n]*\n(.*?)(?=^## \[|\Z)", (REPO / "CHANGELOG.md").read_text(), re.S | re.M)
if not part: sys.exit(f"CHANGELOG.md has no part for {version}")
print(part[1].strip())

FOR = [
    (r"windows-x86_64-setup\.exe", "**Windows** 10 and 11, 64-bit: the installer"),
    (r"windows-x86_64\.zip", "Windows without installing: unpack it and start `GalaxyEggbert.exe`"),
    (r"amd64\.deb", "**Debian, Ubuntu** and the like: `sudo apt install ./<file>`"),
    (r"linux-x86_64\.tar\.gz", "**Linux**, any with glibc 2.35 or newer: unpack it and run `./GalaxyEggbert`"),
    (r"android-arm64\.apk", "**Android** 7 or newer"),
    (r"web\.zip", "A **web** server: unpack it there and open its `index.html`"),
    (r"-(monogame|kni)\.", "The same game over another engine, to compare"),
    (r"SHA256SUMS\.txt", "The packages' checksums"),
]
if len(sys.argv) > 1:
    names = [p.name for p in pathlib.Path(sys.argv[1]).iterdir() if p.is_file()]
    print("\n## Downloads\n\n| File | For |\n|---|---|")
    for pattern, use in FOR:
        for name in sorted(n for n in names if re.search(pattern, n)): print(f"| `{name}` | {use} |")
    unknown = [n for n in names if not any(re.search(pattern, n) for pattern, _ in FOR)]
    if unknown: sys.exit(f"notes.py does not know what these are for: {unknown}")
