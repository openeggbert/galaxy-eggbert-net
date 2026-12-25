#!/usr/bin/env python3
"""Writes the C# files that are only tables of the original: the translations, the glue's strands, the glyphs.

    tables.py <galaxy-eggbert> <galaxy-eggbert-net>
"""
import re
import sys
from pathlib import Path

source = Path(sys.argv[1]) / 'src/GalaxyEggbert/Game'
target = Path(sys.argv[2]) / 'src/GalaxyEggbert.Game'
LANGUAGES = {'Cs': 'Czech', 'Da': 'Danish', 'De': 'German', 'El': 'Greek', 'Es': 'Spanish', 'Fi': 'Finnish', 'Fr': 'French',
             'Hu': 'Hungarian', 'It': 'Italian', 'Nb': 'Norwegian', 'Nl': 'Dutch', 'Pl': 'Polish', 'Pt': 'Portuguese',
             'Ro': 'Romanian', 'Ru': 'Russian', 'Sk': 'Slovak', 'Sv': 'Swedish', 'Tr': 'Turkish', 'Uk': 'Ukrainian'}


def body(text, name):
    """What is between the braces of a table."""
    at = text.index('{', re.search(r'\b' + name + r'\b[^;{]*\{', text).start())
    depth, i, quoted = 0, at, False
    while True:
        c = text[i]
        if quoted:
            i += c == '\\'
            quoted = c != '"'
        elif c == '"':
            quoted = True
        elif text.startswith('//', i):
            i = text.index('\n', i)
        elif c == '{':
            depth += 1
        elif c == '}':
            depth -= 1
            if depth == 0:
                return text[at + 1:i]
        i += 1


for code, language in LANGUAGES.items():
    text = (source / f'Translations{code}.cpp').read_text(encoding='utf-8')
    table = body(text, f'k{language}Translations')
    # Two literals side by side are one in C++.
    table = re.sub(r'"\s*\n\s*"', '', table)
    literal = r'"(?:[^"\\\n]|\\.)*"'
    table = re.sub(r'\{\s*(' + literal + r')\s*,\s*(' + literal + r')\s*\},?', r'(\1, \2),', table)
    left = [line for line in table.splitlines() if line.strip() and not re.match(r'\s*(//|\(")', line)]
    if left:
        sys.exit(f'{code}: not understood: {left[:3]}')
    (target / f'Text/Translations{code}.cs').write_text(
        'namespace GalaxyEggbert.Game;\n\npublic static partial class Localization\n{\n'
        f'    private static readonly (string English, string Text)[] k{language}Translations =\n    [\n'
        + '\n'.join(line for line in table.strip('\n').splitlines()).rstrip() + '\n    ];\n}\n', encoding='utf-8')


def rows(numbers, count):
    return '\n'.join('        ' + ' '.join(n + ',' for n in numbers[i:i + count]) for i in range(0, len(numbers), count))


glue = (source / 'GlueStrands.hpp').read_text(encoding='utf-8')
points = re.findall(r'\{(-?[\d.]+f), (-?[\d.]+f), (-?[\d.]+f)\}', body(glue, 'kGluePoints'))
lines = re.findall(r'\{(\d+), (\d+)\}', body(glue, 'kGluePolylines'))
frames = re.findall(r'\{(\d+), (\d+)\}', body(glue, 'kGlueFrames'))
texels = re.findall(r'\{([\d.]+f), ([\d.]+f)\}', body(glue, 'kGlueTexel'))
assert (len(points), len(lines), len(frames), len(texels)) == (196, 97, 4, 4)
new = lambda items: ['new(' + ', '.join(item) + ')' for item in items]
(target / 'Render/GlueStrands.cs').write_text(f'''using static GalaxyEggbert.Game.BoltPaths;

namespace GalaxyEggbert.Game;

/// <summary>The strands of glue on a Blupi that is stuck: lines traced from the four pictures of the original.</summary>
public static class GlueStrands
{{
    public static readonly BoltPoint[] kGluePoints =
    [
{rows(new(points), 4)}
    ];

    public static readonly BoltPolyline[] kGluePolylines =
    [
{rows(new(lines), 10)}
    ];

    /// <summary>The polylines of each picture.</summary>
    public static readonly BoltPolyline[] kGlueFrames = [{', '.join(new(frames))}];

    public static readonly float[][] kGlueTexel = [{', '.join('[' + ', '.join(t) + ']' for t in texels)}];
}}
''')

shake = re.findall(r'-?\d+', body((source / 'CameraShake.cpp').read_text(), 'kTableDecorAction'))
assert len(shake) == 519
metrics = (source / 'TextMetrics.hpp').read_text(encoding='utf-8')
widths = re.findall(r'\d+', re.sub(r'//.*', '', body(metrics, 'kWidth')))
print(len(widths), 'glyph widths')
accented = re.findall(r"U'(.)'", body(metrics, 'kAccented'))
extra = re.findall(r"U'(.)'", body(metrics, 'kExtraGlyphs'))
print(len(accented), 'accented,', len(extra), 'extra glyphs')
runs = [''.join(extra[i:i + 60]) for i in range(0, len(extra), 60)]
extra_rows = '" +\n        "'.join(runs)
(target / 'Text/GlyphTables.cs').write_text(f'''namespace GalaxyEggbert.Game;

public static partial class TextMetrics
{{
    /// <summary>The width of each picture of the font in pixels.</summary>
    public static readonly byte[] kWidth =
    [
{rows(widths, 20)}
    ];

    private const string kAccented = "{''.join(accented)}";

    private const string kExtraGlyphs =
        "{extra_rows}";
}}
''', encoding='utf-8')
(target / 'Play/CameraShakeTable.cs').write_text(f'''namespace GalaxyEggbert.Game;

public sealed partial class CameraShake
{{
    /// <summary>mobile-eggbert's table_decor_action: for each action its number, how many frames, and their offsets.</summary>
    private static readonly short[] kTableDecorAction =
    [
{rows(shake, 20)}
    ];
}}
''')

# The training worlds' hints: the same text twice (the keys, the tilted phone) in every language. Characters below a space are
# the pictures of the buttons.
hints = (source / 'TrainingHints.cpp').read_text(encoding='utf-8')
lines = []
for mission in range(1, 5):
    table = body(hints, f'kTraining{mission}')
    table = re.sub(r'//[^\n]*', '', re.sub(r'"\s*\n\s*"', '', table))
    literal = r'"((?:[^"\\\n]|\\.)*)"(?:sv)?'
    records = re.findall(r'\{\s*(-?\w+)\s*,\s*(-?\w+)\s*,\s*(-?\w+)\s*,\s*(-?\w+)\s*,\s*(-?\w+)\s*,\s*\{([^{}]*)\}\s*,\s*\{([^{}]*)\}\s*\}', table)
    if len(records) != table.count('{') // 3:
        sys.exit(f'hints {mission}: {len(records)} of {table.count("{") // 3}')
    lines.append(f'    private static readonly Record[] kTraining{mission} =\n    [')
    for *numbers, text, tilted in records:
        def texts(t):
            found = [re.sub(r'\\(\d{1,3})', lambda m: '\\u%04x' % int(m.group(1), 8), x) for x in re.findall(literal, t)]
            if len(found) != 20:
                sys.exit(f'hints {mission}: {len(found)} languages')
            return ', '.join('"' + x + '"' for x in found)
        lines.append(f'        new({", ".join(numbers)},\n            [{texts(text)}],\n            [{texts(tilted)}]),')
    lines.append('    ];')
(target / 'Text/TrainingHintTable.cs').write_text(
    'namespace GalaxyEggbert.Game;\n\npublic static partial class TrainingHints\n{\n' + '\n'.join(lines) + '\n}\n', encoding='utf-8')
