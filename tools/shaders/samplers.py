#!/usr/bin/env python3
"""Writes src/GalaxyEggbert.Game/Shaders/samplers.txt, the units of the effects' samplers ("Water 0=uTexture 1=uShadowMap ..."):
MonoGame and KNI bind a texture through its sampler's parameter, whose unit they do not tell. tools/shaders/build.sh runs it."""
import pathlib
import re

SHADERS = pathlib.Path(__file__).resolve().parents[2] / "src/GalaxyEggbert.Game/Shaders"


def source(path):
    return re.sub(r'^#include "(.+)"', lambda m: source(SHADERS / m[1]), path.read_text(), flags=re.M)


lines = []
for effect in sorted(SHADERS.glob("*.fx")):
    samplers = re.findall(r"^sampler2D (\w+) : register\(s(\d)\)", source(effect), re.M)
    lines.append(" ".join([effect.stem, *(f"{unit}={name}" for name, unit in sorted(samplers, key=lambda s: s[1]))]))
(SHADERS / "samplers.txt").write_text("\n".join(lines) + "\n")
