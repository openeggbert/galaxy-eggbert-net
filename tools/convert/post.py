#!/usr/bin/env python3
"""The second pass over a draft of cpp2cs.py: what the user interface and the host repeat.

    post.py draft.cs [out.cs]
"""
import re
import sys

s = open(sys.argv[1]).read()
kept = []


def keep(m):
    kept.append(m.group(0))
    return f'\x01{len(kept) - 1}\x02' if m.group(0)[0] == '/' else f'\x03{len(kept) - 1}\x04'


# Comments and texts out of the way.
s = re.sub(r'//[^\n]*|"(?:\\.|[^"\\\n])*"|\'(?:\\.|[^\'\\\n])\'', keep, s)


def matching(s, i, o='{', c='}'):
    d = 0
    while True:
        d += (s[i] == o) - (s[i] == c)
        i += 1
        if d == 0:
            return i


# T x[N] = {...} is T[] x = [...]
def arrays(s):
    out, i = '', 0
    pat = re.compile(r'(?m)(?P<pre>^[ \t]*(?:(?:private|public|static|readonly|const) )*)(?P<t>[\w.<>]+\??) (?P<n>\w+)\[[^\]=;]*\](?:\[\])? ?(?:= ?)?\{')
    while True:
        m = pat.search(s, i)
        if not m:
            return out + s[i:]
        e = matching(s, m.end() - 1)
        pre = m.group('pre').replace('const ', 'static readonly ' if 'private' in m.group('pre') else '').replace('static readonly static readonly', 'static readonly')
        if 'private' not in pre and 'public' not in pre:
            pre = pre.replace('static ', '').replace('readonly ', '')
        out += s[i:m.start()] + f"{pre}{m.group('t')}[] {m.group('n')} = [" + s[m.end():e - 1] + ']'
        i = e


s = arrays(s)
s = re.sub(r'(?m)^(\s*(?:private |public )?(?:Vector[234]|Color|[\w.]*TileAtlas) \w+_?)\{([^{};]*)\};', r'\1 = new(\2);', s)
s = re.sub(r'(?m)^(\s*(?:private |public )?)([\w.]+) (\w+)\[([\w ]+)\];', r'\1\2[] \3 = new \2[\4];', s)
s = re.sub(r'(?m)^\s*(?:private |static |readonly |public )*using \w+ = \w+;\n', '', s)


# if (T x = ...; condition): the declaration goes before
s = re.sub(r'(?m)^([ \t]*)if \(((?:const )?(?:[\w.<>\[\]?]+) \w+ ?= [^;\n]*); ?', r'\1\2;\n\1if (', s)
s = re.sub(r'(?m)^([ \t]*)if \(([^;\n]*?); ([^;\n]*?) is \{ \} (\w+)\)', lambda m: f'{m.group(1)}var {m.group(4)} = {m.group(2)};\n{m.group(1)}if ({m.group(3)})', s)
s = re.sub(r'\bfor \((?:const )?auto ?&?&? ?\[([^\]]+)\]\s*:\s*', r'foreach (var (\1) in ', s)
T = r'(?:List<[^;=(){}]+>|Dictionary<[^;=(){}]+>|HashSet<[^;=(){}]+>|[A-Z]\w*(?:\.[A-Z]\w*)*)'
s = s.replace('QuadBatch::', '').replace('QuadBatch.', '')
s = re.sub(r'(?<=\w)::(?=\w)', '.', s)


def lists(m):
    names = [n.strip() for n in m.group(3).split(',')]
    return f'{m.group(1)}{m.group(2)} ' + ', '.join(f'{n} = []' for n in names) + ';'


s = re.sub(r'(?m)^(\s*)(List<[^;=(){}]+>) (\w+(?:, ?\w+)+);', lists, s)
s = re.sub(r'(?m)^(\s*)(?:static )?(List<[^;=(){}]+>) (\w+) = new\(\);', r'\1\2 \3 = [];', s)
# a declared value with braces: a list is [...], anything else new(...)


def braced(s):
    out, i = '', 0
    pat = re.compile(r'(?<![\w.])(?:const )?(' + T + r') (\w+) ?(?:= ?)?\{')
    while True:
        m = pat.search(s, i)
        if not m:
            return out + s[i:]
        line = s[s.rfind('\n', 0, m.start()) + 1:m.start()]
        if m.group(1) in ('Struct', 'Class') or re.search(r'\b(struct|class|enum|namespace|new)\b', line + m.group(1)):
            out += s[i:m.end()]
            i = m.end()
            continue
        d, j = 0, m.end() - 1
        while True:
            d += {'{': 1, '}': -1}.get(s[j], 0)
            j += 1
            if d == 0:
                break
        inner = s[m.end():j - 1]
        a, b = ('[', ']') if m.group(1).startswith('List<') else ('new(', ')')
        out += s[i:m.start()] + f'{m.group(1)} {m.group(2)} = {a}{inner}{b}'
        i = j


s = braced(s)
s = re.sub(r'(?<![\w.])Game\.(?=[A-Z])', '', s)
s = re.sub(r'=> \. [\w.<>]+\*?\s*(?=\{)', '=> ', s)
s = re.sub(r'(?<![\w.])string ?(?:\{\}|\(\))', '\x05', s)
s = re.sub(r'catch \(\.\.\.\)', 'catch', s)

# using X = Y; inside a method belongs to the file
inner_usings = sorted(set(re.findall(r'(?m)^\s+using (\w+) = ([\w.]+);', s)))
s = re.sub(r'(?m)^\s+using \w+ = [\w.]+;\n', '', s)
for n, t in inner_usings:
    if n != t.split('.')[-1] or '.' in t:
        s = f'using {n} = GalaxyEggbert.Game.{t};\n' + s


# if (T* x = expression) is if (expression is { } x)
def conditions(s):
    i = 0
    pat = re.compile(r'\bif \((?:const )?(?:var|[A-Z][\w.<>]*\??|string) (\w+)\s*=(?!=)\s*')
    while True:
        m = pat.search(s, i)
        if not m:
            return s
        e = matching(s, s.index('(', m.start()), '(', ')')
        inner = re.sub(r'\s*\n\s*', ' ', s[m.end():e - 1])
        i = m.end()
        if ';' in inner:
            continue
        s = s[:m.start()] + f'if ({inner} is {{ }} {m.group(1)})' + s[e:]


s = conditions(s)


# T{...} where a value stands is new T(...)
def typed(s):
    i = 0
    pat = re.compile(r'(?<=[?:=(,]) ?\s*([A-Z][\w.]*(?:<[\w.<>, ]+>)?) ?\{')
    while True:
        m = pat.search(s, i)
        if not m:
            return s
        at = s.index('{', m.start())
        e = matching(s, at)
        i = m.end()
        if ';' in s[at:e]:
            continue
        s = s[:m.start(1)] + f'new {m.group(1)}(' + s[at + 1:e - 1] + ')' + s[e:]


s = typed(s)


# Any other brace where a value stands is new(...); one of lists is [...].
def values(s):
    i = 0
    while True:
        m = re.compile(r'(?:[(,=?:\[]|\breturn|\bnew\()\s*(?=\{)').search(s, i)
        if not m:
            return s
        at = m.end()
        before = s[:m.start() + 1].rstrip()
        line = s[s.rfind('\n', 0, m.start()) + 1:m.start() + 1]
        if (m.group(0)[0] == '=' and s[m.start() + 1:m.start() + 2] == '>') or re.search(r'\b(case|default)\b[^?]*:$', line) or \
                re.search(r'\b(struct|class|enum)\b', line) or m.group(0)[0] == ':' and '?' not in line:
            i = m.end()
            continue
        e = matching(s, at)
        inner = s[at + 1:e - 1]
        if ';' in inner:
            i = m.end() + 1
            continue
        s = s[:at] + 'new(' + inner + ')' + s[e:]
        i = m.end()


s = values(s)
s = re.sub(r'(?<=[(, ])&(?=\w+_\b)', '', s)
s = re.sub(r'(?<=[(, :?])\*(?=\w+_\b)', '', s)
s = re.sub(r'(?<=[(, =])&(?=[a-z]\w*[,);])', '', s)
s = s.replace('TextureScaleOf(', 'TextureScale.Of(').replace('ScaledContentPath(', 'TextureScale.ScaledContentPath(')
s = re.sub(r'(?<!\.)\b(Logical(?:Width|Height))\(', r'TextureScale.\1(', s)
s = re.sub(r'FlushQuads\((\w+), ?(\w+), ?(\w+_?), ?(?=\S)', lambda m: m.group(0) if m.group(1) == 'GraphicsDevice' or 'ref' in m.group(0)
           else f'FlushQuads({m.group(1)}, {m.group(2)}, ref {m.group(3)}, ', s)
s = re.sub(r'(\w+Renderer_) = (Upload\w+\(.*?\));', r'GpuMesh.Replace(ref \1, \2);', s)
s = re.sub(r'\((float|int|byte|uint|long|ulong|char|ushort)\)\(([\w.]+)\)', r'(\1)\2', s)
s = re.sub(r'\bstring\((Tr\w*\([^()]*(?:\([^()]*\))?[^()]*\))\)', r'\1', s)
s = re.sub(r'\bstring\((\x03\d+\x04)\)', r'\1', s)
s = re.sub(r'\bstring\(1, ?', 'Std.Repeat(1, ', s)
s = re.sub(r'\(TrFormat|TrFormat\(([^{};]*?), \{([^{}]*)\}\)', lambda m: m.group(0) if m.group(1) is None else f'TrFormat({m.group(1)}, {m.group(2)})', s)
s = re.sub(r'\b(\w+)\.Contains\((\w+)\) \? ', r'\1.Contains(\2) ? ', s)
s = re.sub(r'\bstd\.(\w+)::', r'\1.', s)
s = re.sub(r'(?m)^(\s*)if \((\w+)\) return;\s*$', r'\1if (\2) return;', s)
s = re.sub(r'\bstring (\w+) = new\(\);', 'string \\1 = \x05;', s)
s = re.sub(r'(?m)^(\s*(?:public |private )?)string (\w+(?:, \w+)*);', lambda m: m.group(1) + 'string ' + ', '.join(n.strip() + ' = \x05' for n in m.group(2).split(',')) + ';', s)
s = re.sub(r'(?m)^(\s*)(int|float|bool|byte|uint|ulong) (\w+(?:, ?\w+)+);', lambda m: f'{m.group(1)}{m.group(2)} ' + ', '.join(n.strip() + ' = default' for n in m.group(3).split(',')) + ';', s)
s = re.sub(r'(\w+Effect_)\.Value', r'\1', s)
s = s.replace(' noexcept', '')
s = re.sub(r'\bstd\.cout\b|std::cout', 'Console.Out', s)
s = re.sub(r'std::printf\(|std\.printf\(', 'Printf(', s)
s = re.sub(r'!\((\S+)\.Count != 0\)', r'\1.Count == 0', s)
s = s.replace('.Starts_with(', '.StartsWith(').replace('.Ends_with(', '.EndsWith(').replace('.Substr(', '.Substring(').replace('.Find(', '.IndexOf(')
s = re.sub(r'(?<![\w.])string\((\w[\w.\[\]]*)\)', r'\1', s)
s = re.sub(r'\.Pop_back\(\)', '.RemoveLast()', s)
s = re.sub(r'\.Begin\(\), \w+[\w.]*\.End\(\)', '', s)
s = s.replace('\x05', '""')
s = re.sub(r'[\x01\x03](\d+)[\x02\x04]', lambda m: kept[int(m.group(1))], s)
open(sys.argv[2] if len(sys.argv) > 2 else sys.argv[1], 'w').write(s)
