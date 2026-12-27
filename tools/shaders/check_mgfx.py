#!/usr/bin/env python3
"""Finds the .mgfx effects whose values would land in wrong places: check_mgfx.py [files...]
MonoGame's compiler leaves a register out that the shader does not read (a matrix's row, say) and then every value after it is off by
one. Such a shader must read the whole of its matrices (#ifdef MGFX in Shaders/). tools/shaders/build.sh runs this."""
import pathlib
import re
import sys

SHADERS = pathlib.Path(__file__).resolve().parents[2] / "src/GalaxyEggbert.Game/Shaders"
bad = 0
for path in [pathlib.Path(p) for p in sys.argv[1:]] or sorted(SHADERS.glob("*.mgfx")):
    code = path.read_bytes().decode("latin-1")
    holes = [f"{kind}_c{register} is number {place}"
             for kind, register, place in re.findall(r"#define (vs|ps)_c(\d+) \w+_uniforms_vec4\[(\d+)\]", code) if register != place]
    if holes:
        bad += 1
        print(f"{path.name}: {holes[0]} (and {len(holes) - 1} more)")
sys.exit(1 if bad else 0)
