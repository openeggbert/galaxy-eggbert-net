#!/usr/bin/env python3
"""packaging/icon.png and icon.ico (the Windows program, its installer, the Linux menus), from Android's launcher picture."""
import pathlib
from PIL import Image

REPO = pathlib.Path(__file__).resolve().parents[2]
picture = Image.open(REPO / "src/GalaxyEggbert.Android/Resources/mipmap-xxxhdpi/ic_launcher_round.png").convert("RGBA")
picture.save(REPO / "packaging/icon.png", optimize=True)
picture.save(REPO / "packaging/icon.ico", sizes=[(n, n) for n in (16, 24, 32, 48, 64, 128, 192)])
