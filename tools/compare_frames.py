#!/usr/bin/env python3
"""How far apart two pictures of the same size are: the root mean square difference (0-1) and how many
pixels differ by more than 5 % in some channel. With a limit the exit code is 1 when the difference is over it.

    python3 tools/compare_frames.py a.png b.png [limit]
"""
import sys

import numpy as np
from PIL import Image

a, b = (np.asarray(Image.open(p).convert("RGB"), dtype=float) / 255 for p in sys.argv[1:3])
if a.shape != b.shape:
    sys.exit(f"the sizes differ: {a.shape[1]}x{a.shape[0]} and {b.shape[1]}x{b.shape[0]}")
d = np.abs(a - b)
rms = np.sqrt((d ** 2).mean())
print(f"rms {rms:.5f}, {(d.max(axis=2) > 0.05).mean() * 100:.3f} % of the pixels differ by over 5 %")
if len(sys.argv) > 3 and rms > float(sys.argv[3]): sys.exit(1)
