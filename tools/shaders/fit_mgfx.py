#!/usr/bin/env python3
"""Makes MonoGame's compiled effects fit telephones and browsers: fit_mgfx.py [files...]
Its compiler begins every pixel shader with `precision mediump float`, 16 bits on a telephone: too few for places in the world and for the
shadows' depth. And it asks for the derivatives by an #extension, which GLSL ES 3 has built in and refuses after KNI's own first lines (the
shader is then left out). The text keeps its length, so nothing else in the file changes. A second run finds nothing to do.
tools/shaders/build.sh runs this."""
import pathlib
import sys

SHADERS = pathlib.Path(__file__).resolve().parents[2] / "src/GalaxyEggbert.Game/Shaders"
PRECISION = b"#ifdef GL_ES\r\nprecision mediump float;\r\nprecision mediump int;\r\n#endif\r\n"
EXTENSION = b"#extension GL_OES_standard_derivatives : enable\r\n"
HIGH = b"#ifdef GL_ES\nprecision highp float;\n#endif\n"
OLD_ONLY = b"#if __VERSION__<300\n#extension GL_OES_standard_derivatives:enable\n#endif\n"


def put(code, old, new):
    return code.replace(old, new + b"\n" * (len(old) - len(new)))


for path in [pathlib.Path(p) for p in sys.argv[1:]] or sorted(SHADERS.glob("*.mgfx")):
    before = path.read_bytes()
    code = put(put(before, EXTENSION + PRECISION, OLD_ONLY + HIGH), PRECISION, HIGH)
    if b"precision mediump float" in code or code.count(b"#extension") != code.count(OLD_ONLY) or len(code) != len(before):
        sys.exit(f"{path.name}: MonoGame's compiler writes something else than this expects")
    if code != before: path.write_bytes(code)
