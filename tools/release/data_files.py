#!/usr/bin/env python3
"""The files the game reads (pictures, sounds, music, models, worlds), for the packages:
    data_files.py copy <folder>                copies them there
    data_files.py zip <file.zip>               packs them, for the telephone
    data_files.py tar <file.tar.gz>            packs them without the music, which the web page takes piece by piece
Only what git has is taken, so that nothing from a trial run gets into a package. A zip gets data-version.txt, which changes
with the files: the telephone unpacks a new one only."""
import argparse
import gzip
import hashlib
import io
import pathlib
import shutil
import subprocess
import tarfile
import zipfile

REPO = pathlib.Path(__file__).resolve().parents[2]
FOLDERS = ["Content", "avatars3d", "textures3d", "worlds3d"]
NOT_NEEDED = {".md", ".mgcb", ".gitkeep"}
STORED = {".png", ".ogg", ".gtr"}  # compressed already


def files(music=True):
    listed = subprocess.run(["git", "ls-files", "-z", *FOLDERS], cwd=REPO, check=True, capture_output=True).stdout.decode()
    for name in sorted(filter(None, listed.split("\0"))):
        path = pathlib.PurePosixPath(name)
        if path.suffix in NOT_NEEDED or path.name in NOT_NEEDED: continue
        if not music and name.startswith("Content/music/"): continue
        yield name


def copy(folder):
    for name in files():
        target = folder / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(REPO / name, target)


def pack(target):
    target.parent.mkdir(parents=True, exist_ok=True)
    digest = hashlib.sha256()
    part = target.with_suffix(".part")
    with zipfile.ZipFile(part, "w") as out:
        def add(name, data):
            info = zipfile.ZipInfo(name, (2000, 1, 1, 0, 0, 0))  # the same files give the same zip
            stored = pathlib.PurePosixPath(name).suffix in STORED
            out.writestr(info, data, zipfile.ZIP_STORED if stored else zipfile.ZIP_DEFLATED, 9)
        for name in files():
            data = (REPO / name).read_bytes()
            digest.update(f"{name} {len(data)}\n".encode() + data)
            add(name, data)
        add("data-version.txt", digest.hexdigest()[:16].encode())
    if target.exists() and target.read_bytes() == part.read_bytes(): part.unlink()
    else: part.replace(target)
    print(f"{target}: {target.stat().st_size / 1048576:.1f} MB, version {digest.hexdigest()[:16]}")


def tar(target):
    """The files in the order of their names, with no times: the same files give the same archive."""
    target.parent.mkdir(parents=True, exist_ok=True)
    with open(target, "wb") as raw, gzip.GzipFile("", "wb", 6, raw, 0) as packed, tarfile.open(None, "w", packed, format=tarfile.USTAR_FORMAT) as out:
        for name in files(music=False):
            data = (REPO / name).read_bytes()
            info = tarfile.TarInfo(name)
            info.size = len(data)
            out.addfile(info, io.BytesIO(data))
    print(f"{target}: {target.stat().st_size / 1048576:.1f} MB")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("action", choices=["copy", "zip", "tar"])
    parser.add_argument("target", type=pathlib.Path)
    given = parser.parse_args()
    {"copy": copy, "zip": pack, "tar": tar}[given.action](given.target)
