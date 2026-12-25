#!/usr/bin/env python3
"""The first draft of a C# file from one of the original's C++ files.

    cpp2cs.py --class BlupiController --out X.cs header.hpp source.cpp

It rewrites what is mechanical (types, casts, std:: functions, members, access, default arguments,
lambdas, loops) and keeps every number, expression and comment. What it cannot do does not compile,
and is finished by hand; the output is a draft, never regenerated over finished work.

Names: members after '.' and fields of structs get a capital first letter; m_ and k names stay.
"""
import argparse
import re
import sys

TYPES = [
    (r'(?:GalaxyEggbert::)?Def::', ''), (r'(?:GalaxyEggbert::)?Worlds::(?=[A-Z])', ''),
    (r'(?:Cna::|CnaEngine::(?:Graphics::)?)', ''), (r'Microsoft::Xna::Framework::(?:(?:Graphics|Input|Audio|Media|Content|PackedVector|Touch|GamerServices)::)*', ''),
    (r'(?<![\w:])GalaxyEggbert::(?=[A-Z])', ''),
    (r'(?<![\w:.])Graphics::(?=[A-Z])', ''),
    (r'std::string_view::npos|std::string::npos', '-1'), (r'std::string_view', 'string'), (r'const char ?\* ?const\b', 'string'), (r'std::string\b', 'string'), (r'const char ?\*', 'string'),
    (r'std::filesystem::path', 'string'),
    (r'std::u?int_fast\d+_t', 'uint'),
    (r'(?:std::)?uint8_t', 'byte'), (r'(?:std::)?int8_t', 'sbyte'), (r'(?:std::)?uint16_t', 'ushort'),
    (r'(?:std::)?int16_t', 'short'), (r'(?:std::)?uint32_t', 'uint'), (r'(?:std::)?int32_t', 'int'),
    (r'(?:std::)?uint64_t', 'ulong'), (r'(?:std::)?int64_t', 'long'), (r'std::size_t', 'int'),
    (r'std::ptrdiff_t', 'int'), (r'\bunsigned char\b', 'byte'), (r'\bunsigned int\b', 'uint'), (r'\bunsigned\b', 'uint'),
    (r'std::array<float, ?2>', 'Float2'), (r'std::array<float, ?3>', 'Float3'), (r'std::array<float, ?4>', 'Float4'),
    (r'\blong long\b', 'long'), (r'std::unique_ptr<([^<>]+)>', r'\1'), (r'std::shared_ptr<([^<>]+)>', r'\1'),
    (r'std::numbers::pi_v<float>', 'MathF.PI'),
    (r'std::numeric_limits<float>::infinity\(\)', 'float.PositiveInfinity'),
    (r'std::numeric_limits<float>::max\(\)', 'float.MaxValue'),
    (r'std::numeric_limits<int>::max\(\)', 'int.MaxValue'), (r'std::numeric_limits<int>::min\(\)', 'int.MinValue'),
]
MATHF = {'sin': 'Sin', 'cos': 'Cos', 'tan': 'Tan', 'asin': 'Asin', 'acos': 'Acos', 'atan': 'Atan', 'atan2': 'Atan2', 'sqrt': 'Sqrt',
         'fabs': 'Abs', 'floor': 'Floor', 'ceil': 'Ceiling', 'pow': 'Pow', 'exp': 'Exp', 'log': 'Log', 'trunc': 'Truncate',
         'remainder': 'IEEERemainder', 'log2': 'Log2'}
STD = {'min': 'Min', 'max': 'Max', 'clamp': 'Clamp', 'lround': 'Lround', 'round': 'Round', 'hypot': 'Hypot', 'fmod': 'Fmod',
       'abs': 'Abs', 'lerp': 'Lerp', 'swap': 'Swap', 'exchange': 'Exchange', 'copysign': 'CopySign'}
MEMBERS = {'size': 'Count', 'blocksPerAxis': 'BlocksPerAxis', 'type': 'Type', 'isAir': 'IsAir', 'metadata': 'Metadata',
           'rawValue': 'RawValue', 'skyRegion': 'SkyRegion', 'musicTrack': 'MusicTrack', 'missionNumber': 'MissionNumber',
           'blockRevision': 'BlockRevision', 'hasSpawnPoint': 'HasSpawnPoint', 'spawnX': 'SpawnX', 'spawnY': 'SpawnY',
           'spawnZ': 'SpawnZ', 'hasLegacySawFloors': 'HasLegacySawFloors', 'has_value': 'HasValue', 'value': 'Value',
           'length': 'Length'}


def capital(name):
    return name[0].upper() + name[1:]


def close(s, i, o='(', c=')'):
    """The index after the bracket matching s[i]."""
    depth = 0
    while i < len(s):
        if s[i] == o:
            depth += 1
        elif s[i] == c:
            depth -= 1
            if depth == 0:
                return i + 1
        i += 1
    raise ValueError('unbalanced ' + o)


def split_args(s):
    out, depth, cur = [], 0, ''
    for ch in s:
        if ch in '(<[{':
            depth += 1
        elif ch in ')>]}':
            depth -= 1
        if ch == ',' and depth == 0:
            out.append(cur)
            cur = ''
        else:
            cur += ch
    if cur.strip():
        out.append(cur)
    return out


class Converter:
    def __init__(self):
        self.kept = []
        self.signatures = {}
        self.classes = set()

    def hide(self, s):
        def keep(m):
            self.kept.append(m.group(0))
            n = len(self.kept) - 1
            return f'\x01{n}\x02' if m.group(0)[0] == '/' else f'\x03{n}\x04'
        s = re.sub(r'//[^\n]*|/\*.*?\*/|R"(\w*)\(.*?\)\1"|"(?:\\.|[^"\\\n])*"|(?<![0-9a-fA-F])\'(?:\\.|[^\'\\\n])\'', keep, s, flags=re.S)
        s = re.sub(r'(?<![:\w.>])(in|out)\b(?!::)', lambda m: {'in': 'input', 'out': 'output'}[m.group(1)], s)
        return re.sub(r'(?<![:\w.>])(base|object|event|lock|params|ref|checked|fixed|is|as|internal|decimal)\b(?!::)', r'@\1', s)

    def show(self, s):
        def back(m):
            t = self.kept[int(m.group(1))]
            if t.startswith('R"'):
                body = re.match(r'R"(\w*)\((.*)\)\1"', t, re.S).group(2)
                return '"""\n' + body + '\n"""'
            return t
        return re.sub(r'[\x01\x03](\d+)[\x02\x04]', back, s)

    def types(self, s):
        for a, b in TYPES:
            s = re.sub(a, b, s)
        for _ in range(3):
            s = re.sub(r'std::vector<([^<>]*(?:<[^<>]*>)?[^<>]*)>', r'List<\1>', s)
            s = re.sub(r'std::optional<([^<>]*(?:<[^<>]*>)?[^<>]*)>', r'\1?', s)
            s = re.sub(r'std::(?:unordered_)?map<([^<>]*(?:<[^<>]*>)?[^<>]*)>', r'Dictionary<\1>', s)
            s = re.sub(r'std::(?:unordered_)?set<([^<>]*(?:<[^<>]*>)?[^<>]*)>', r'HashSet<\1>', s)
            s = re.sub(r'std::pair<([^<>]+)>', r'(\1)', s)
            s = re.sub(r'std::(?:array|span)<(?:const )?([^<>,]+(?:<[^<>]*>)?)(?:, ?[^<>]+)?>', r'\1[]', s)
        return s

    def param(self, p):
        p = p.strip()
        default = ''
        m = re.match(r'(.*?)\s*=\s*(.*)$', p, re.S)
        if m:
            p, default = m.group(1), ' = ' + m.group(2)
            default = default.replace('nullptr', 'null').replace('std::nullopt', 'null')
        const = re.search(r'\bconst\b', p) is not None
        p = re.sub(r'\bconst\s+', '', p)
        m = re.match(r'(.*?)\s*([&*]+)\s*(\w*)$', p, re.S)
        if m:
            t, mark, name = m.groups()
            byref = '&' in mark and not const and re.match(r'(float|int|bool|byte|ushort|uint|string|Float\d|\w+\?)$', t.strip())
            p = ('ref ' if byref else '') + t.strip() + ('?' if mark == '*' and default else '') + ' ' + name
        return p + default

    def params(self, s):
        return ', '.join(self.param(p) for p in split_args(re.sub(r'\s+', ' ', s)))

    def code(self, s):
        """Statements and expressions."""
        s = re.sub(r'\[\[\w+(?:\([^\]]*\))?\]\]\s*', '', s)
        for m in re.finditer(r'(?m)^.*?(?<!const )\b(?!const\b|return\b)(?:auto|[A-Z][\w:]*|float|int|bool|std::[\w:<>, ]+) ?& ?(\w+) ?(?:=|:) .*$', s):
            if not re.search(r'const (auto|[\w:<>, ]+) ?& ?' + m.group(1) + r' ?[=:]', m.group(0)):
                print('reference:', m.group(0).strip()[:150], file=sys.stderr)
        # tables inside functions
        s = re.sub(r'\b(?:static )?(?:constexpr|const|static constexpr) (?:std::)?(int|float|uint16_t|uint8_t|bool) (\w+)\[\w*\]\s*=\s*\{([^{}]*)\}',
                   lambda m: f'ReadOnlySpan<{self.types(m.group(1))}> {m.group(2)} = [{m.group(3)}]', s)
        s = self.types(s)
        s = re.sub(r'static_cast<([^<>]+(?:<[^<>]*>)?)>\(', r'(\1)(', s)
        s = re.sub(r'\bnullptr\b', 'null', s)
        s = re.sub(r'std::nullopt', 'null', s)
        s = re.sub(r'std::move\((\w[\w.\->]*)\)', r'\1', s)
        s = re.sub(r'std::make_(?:unique|shared)<([^<>]+)>\(', r'new \1(', s)
        s = re.sub(r'std::(\w+)\(', lambda m: 'MathF.' + MATHF[m.group(1)] + '(' if m.group(1) in MATHF else
                   ('Std.' + STD[m.group(1)] + '(' if m.group(1) in STD else m.group(0)), s)
        s = s.replace('std::isfinite(', 'float.IsFinite(').replace('std::isnan(', 'float.IsNaN(').replace('std::to_string(', 'Std.ToString(')
        s = re.sub(r'(?<![\w.])(float|int|char|uint|double|long|ulong)\((?=\S)', r'(\1)(', s)
        s = re.sub(r'(?<![\w.])(\d+)\.f\b', r'\1.0f', s)
        s = re.sub(r'(?<![\w.])(\d+)ull\b', r'\1ul', s)
        # XNA's properties as CNA has them, constructed locals, cna-engine's getters
        s = s.replace('->', '.')
        s = self.setters(s)
        s = re.sub(r'\bget(\w+?)Property\(\)', r'\1', s)
        s = re.sub(r'\.(Mesh|Empty|VertexCount|TriangleCount|PrimitiveCount|Statistics|View|Projection|ViewProjection|Position|Forward|Right|Up|FieldOfView|AspectRatio)\(\)', r'.\1', s)
        s = re.sub(r'(?<![\w.])(?:const )?(Vector[234]|Color|Matrix|Quaternion|Rectangle|UvRect|BoundingSphere|BoundingBox|BoundingFrustum) (\w+)\((?!\))', r'\1 \2 = new(', s)
        s = re.sub(r'(?<![\w.>])(?<!new )(Vector[234]|Color|Quaternion|Rectangle|BoundingSphere|BoundingBox|BoundingFrustum|VertexPositionColor)\(', r'new \1(', s)
        # members
        s = re.sub(r'\.push_back\(', '.Add(', s)
        while '.emplace_back(' in s:
            i = s.index('.emplace_back(')
            j = i + len('.emplace_back(')
            e = close(s, j - 1)
            inner = s[j:e - 1]
            s = s[:i] + '.Add(' + (inner if len(split_args(inner)) == 1 else f'new({inner})') + ')' + s[e:]
        s = re.sub(r'\(void\)\s*(?=\w)', '_ = ', s)
        s = re.sub(r'(?m)^(\s*)_ = \w+;$', r'\1', s)
        s = re.sub(r'\bstd::chrono::steady_clock::now\(\)', 'Clock.Now', s)
        s = re.sub(r'\bstd::chrono::steady_clock::time_point(?: ?\{\})', '0.0', s)
        s = re.sub(r'\bstd::chrono::steady_clock::time_point', 'double', s)
        s = re.sub(r'catch \(const std::exception& (\w+)\)', r'catch (Exception \1)', s)
        s = re.sub(r'(?m)^(\s*)Texture2D (\w+)\(', r'\1Texture2D \2 = new(', s)
        s = re.sub(r'(?m)^(\s*)(List<[^;=()]+>) (\w+)\((?!\))([^;]*)\);', r'\1\2 \3 = Std.Filled(\4);', s)
        s = re.sub(r'\bstd::istringstream (\w+)\(([^;]*)\);', r'var \1 = new TextScanner(\2);', s).replace(', std::ios::in | std::ios::binary);', ');')
        s = re.sub(r'\b(?:const )?string (\w+)\((?!\))([^;]*)\);', r'string \1 = \2;', s)
        for m in reversed(list(re.finditer(r'(?<![\w.])string\(', s))):  # std::string(a ? "b" : "c")
            if '?' in s[m.end():close(s, m.end() - 1)]:
                s = s[:m.start()] + s[m.end() - 1:]
        s = re.sub(r'!([\w.\[\]]+)\.empty\(\)', r'(\1.Count != 0)', s)
        s = re.sub(r'\.empty\(\)', '.Count == 0', s)
        s = re.sub(r'\.back\(\)', '[^1]', s)
        s = re.sub(r'\.front\(\)', '[0]', s)
        s = re.sub(r'\.(\w+)\(\)', lambda m: '.' + MEMBERS[m.group(1)] if m.group(1) in MEMBERS else m.group(0), s)
        s = re.sub(r'(?<=[A-Za-z_\])?@])\.([a-z]\w*)|(?<=[A-Za-z_]\d)\.([a-z]\w*)', lambda m: '.' + (lambda n: n if n.startswith('m_') else capital(n))(m.group(1) or m.group(2)), s)
        s = re.sub(r'\b(BlockTypes)::([a-z]\w*)', lambda m: 'BlockTypes.' + capital(m.group(2)), s)
        s = re.sub(r'\bGetBlockDefinition\(', 'BlockDefinitionRegistry.Instance.Get(', s)
        s = re.sub(r'\bResolveBlockAnimationIcon(At)?\(', r'BlockDefinitionRegistry.Instance.ResolveAnimationIcon\1(', s)
        s = re.sub(r'(?<=\w)::(?=\w)', '.', s)
        # lambdas
        out, i = '', 0
        for m in iter(lambda: re.compile(r'\[[&=]?(?:[&\w]+(?:, ?[&\w]+)*)?\]\s*(?=\()').search(s, i), None):
            start = m.end()
            if s[m.start() - 1] in '\w])' or (m.start() and (s[m.start() - 1].isalnum() or s[m.start() - 1] in ')]_')):
                out += s[i:m.end()]
                i = m.end()
                continue
            end = close(s, start)
            tail = re.compile(r'\s*(?:mutable\s*)?(?:noexcept\s*)?(?:->\s*[\w.<>\[\]?]+\s*|\.\s*[\w<>\[\]?]+\s*(?=\{|\n))?').match(s, end)
            out += s[i:m.start()] + '(' + self.params(s[start + 1:end - 1]) + ') =>' + (' ' if tail.group(0) == '' else re.sub(r'[.>-]+\s*[\w.<>\[\]?]+', '', tail.group(0)))
            i = tail.end()
        s = out + s[i:]
        # declarations
        s = re.sub(r'\b(?:static )?constexpr (int|float|ushort|byte|uint|double|bool|short|ulong) (\w+)\[\](\[\d+\])? = \{', r'\1[] \2 = {', s)
        s = re.sub(r'\b(?:static )?constexpr (\w+) (\w+)\[\d*\] = \{', r'\1[] \2 = {', s)
        s = re.sub(r'\b(?:inline |static )*constexpr (?=(?:int|float|ushort|byte|uint|double|bool|short|ulong|string) )', 'const ', s)
        s = re.sub(r'\b(?:inline |static )*constexpr ', '', s)
        s = re.sub(r'\bfor \((?:const )?auto ?&?&? ?\[([^\]]+)\] : ', r'foreach (var (\1) in ', s)
        s = re.sub(r'\bfor \((?:const )?auto ?[&*]* ?(@?\w+) ?: ?', r'foreach (var \1 in ', s)
        s = re.sub(r'\bfor \((?:const )?([\w.<>\[\]?]+) ?[&*]* ?(\w+) ?: ?', r'foreach (\1 \2 in ', s)
        s = re.sub(r'(foreach \(\w+ \w+ in )\{([^{}]*)\}\)', r'\1(@[])[\2])', s)
        s = re.sub(r'foreach \((\w+) (\w+) in \(@', r'foreach (\1 \2 in (\1', s)
        s = re.sub(r'\b(?:static )?(?:const )?auto ?[&*]? ?\[([^\]]+)\] = ', r'var (\1) = ', s)
        s = re.sub(r'\b(?:static )?(?:const )?auto(?:(?= )|(?=[&*])) ?[&*]? ?(@?\w+)(?= ?=)', r'var \1', s)
        # const locals (not C# constants: their values are computed)
        s = re.sub(r'(?<![\w.])const (?=(?:\w+|\w+<[^<>;]+>|\w+\[\])\?? ?[&*]? ?@?\w+ ?= ?)(?!(?:int|float|ushort|byte|uint|double|bool|short|ulong|string) k[A-Z])', '', s)
        s = re.sub(r'(?<![\w.])(const )?([A-Z]\w*) ?[&*] ?(\w+ ?= ?)', r'\2 \3', s)
        s = re.sub(r'\bconst ((?:Float\d|List<|[A-Z]))', r'\1', s)
        s = re.sub(r'\bif \((?:const )?var (\w+) ?= ?(.*?)\)(?=\n|\s*\{| return| continue| \w+[ (.])', r'if (\2 is { } \1)', s)
        s = re.sub(r'(?m)^(\s*)(?:static )?((?:List|Dictionary|HashSet)<[^;=()]+>|[A-Z]\w*) (\w+);', r'\1\2 \3 = new();', s)
        s = re.sub(r'(?m)^(\s*)([\w.<>]+\?) (\w+);', r'\1\2 \3 = null;', s)
        s = re.sub(r'(?m)^(\s*)(int|float|bool|byte|ushort|uint) (\w+);', r'\1\2 \3 = default;', s)
        s = re.sub(r'(?<=[(,=&|<>!+\-/] )\*(\w+)\b|(?<=[(!])\*(\w+)\b|(?<=return )\*(\w+)\b', lambda m: next(g for g in m.groups() if g) + '.Value', s)
        s = re.sub(r'\breturn \{([^{};]*)\};', r'return new(\1);', s)
        s = re.sub(r'\.Add\(\{([^{};]*)\}\)', r'.Add(new(\1))', s)
        s = re.sub(r'(?<![\w.])([A-Z]\w*)\{([^{};=]*)\}', r'new \1(\2)', s)
        s = re.sub(r'std::any_of\(([\w.]+)\.begin\(\), \1\.end\(\),\s*', r'\1.Exists(', s)
        s = re.sub(r'std::none_of\(([\w.]+)\.begin\(\), \1\.end\(\),\s*', r'!\1.Exists(', s)
        s = re.sub(r'std::erase_if\(([\w.]+),\s*', r'\1.RemoveAll(', s)
        s = self.arrays(s)
        s = re.sub(r'\bconst (\w+Scope) (\w+)\(', r'using var \2 = new \1(', s)
        s = re.sub(r'(?<![\w.])(\w+Scope) (\w+)\(', r'using var \2 = new \1(', s)
        return s

    def setters(self, s):
        """x.setNameProperty(value) is x.Name = value."""
        out, i = '', 0
        for m in iter(lambda: re.compile(r'\bset(\w+?)Property\(').search(s, i), None):
            end = close(s, m.end() - 1)
            out += s[i:m.start()] + m.group(1) + ' = '
            s = s[:m.end()] + s[m.end():end - 1] + '\x05' + s[end:]
            i = m.end()
        return (out + s[i:]).replace('\x05', '')

    def arrays(self, s):
        """T[] x{...} and T[] x = {...}: C# array initialisers; braces inside become new(...)."""
        out, i = '', 0
        for m in iter(lambda: re.compile(r'\b([\w.]+)\[\] (\w+)\s*(?:= ?)?\{').search(s, i), None):
            end = close(s, m.end() - 1, '{', '}')
            inner = s[m.end():end - 1]
            if m.group(0).endswith('{') and re.match(r'\s*\{.*\}\s*$', inner, re.S) and re.match(r'\s*\{\s*\{', inner):
                inner = re.sub(r'^\s*\{(.*)\}\s*$', r'\1', inner, flags=re.S)
            if m.group(1) not in ('int', 'float', 'ushort', 'byte', 'short', 'uint', 'bool', 'string'):
                inner = re.sub(r'\{([^{}]*)\}', r'new(\1)', inner)
            out += s[i:m.start()] + f'{m.group(1)}[] {m.group(2)} = [' + inner + ']'
            i = end
        return out + s[i:]

    def body(self, s):
        return self.code(s)

    def header(self, text, cls):
        """Members of a class: declarations with their access; signatures kept for the source file."""
        s = self.hide(text)
        m = re.search(r'\bclass ' + cls + r'\b[^;{]*\{', s)
        if not m:
            return ''
        end = close(s, m.end() - 1, '{', '}')
        inner = s[m.end():end - 1]
        return self.members(inner, 'private')

    def members(self, inner, access, fields_capital=False):
        out, i = '', 0
        pending = ''
        while i < len(inner):
            m = re.compile(r'\s+|\x01\d+\x02|(public|private|protected):').match(inner, i)
            if m:
                if m.group(1):
                    access = m.group(1)
                else:
                    pending += m.group(0)
                i = m.end()
                continue
            # one member: to ';' or to the end of a braced body
            j, depth = i, 0
            brace = False
            while True:
                ch = inner[j]
                if ch in '([':
                    depth += 1
                elif ch in ')]':
                    depth -= 1
                elif ch == '{' and depth == 0:
                    before = inner[i:j].rstrip()
                    j = close(inner, j, '{', '}')
                    if re.search(r'(\)|const|noexcept|override)$', before) and not re.search(r'=\s*[^()]*$', before):
                        brace = True
                        break
                    continue
                elif ch == ';' and depth == 0:
                    j += 1
                    break
                j += 1
            text = inner[i:j]
            i = j
            if brace:
                m = re.compile(r'\s*;').match(inner, i)
                if m:
                    i = m.end()
            converted = self.member(text, access, brace, fields_capital, pending)
            if converted:
                out += pending + converted
                pending = ''
            else:
                pending = '\n\n'
        return out + pending

    def member(self, text, access, brace, fields_capital, pending=''):
        t = re.sub(r'\[\[\w+(?:\([^\]]*\))?\]\]\s*', '', text)
        m = re.match(r'(enum) class (\w+)(?:\s*:\s*([\w:]+))?\s*(\{.*\});', t, re.S)
        if m:
            base = self.types(m.group(3) or 'int')
            return f'{access} enum {m.group(2)} : {base}{" " if chr(10) not in m.group(4) else chr(10)}{m.group(4)}'
        m = re.match(r'(struct|class) (\w+)(?: final)?\s*\{(.*)\};', t, re.S)
        if m:
            kind = 'sealed class' if m.group(2) in self.classes else 'struct'
            inner = self.members(m.group(3), "public", True)
            for f in set(re.findall(r'(?m)^\s*(?:const )?[\w:<>,&*? ]+? (\w+)(?: = [^;()]*| ?\{[^;()]*\})?;', m.group(3))):
                if not f.startswith('k'):
                    inner = re.sub(r'(?<=\{)((?:[^{}]|\{[^{}]*\})*)(?=\})', lambda q: re.sub(r'(?<![\w.])' + f + r'\b(?!\()', capital(f), q.group(1)), inner)
            fields = []
            for f in re.finditer(r'(?m)^\s*public (?!const|static)([\w.<>\[\]?, ]+?) (\w+(?: = [^;]*)?(?:, \w+(?: = [^;,]*)?)*);', inner):
                for one in split_args(f.group(2)):
                    n, _, v = one.strip().partition(' = ')
                    fields.append((f.group(1), n, v))
            ctor = ''
            if any(v for _, _, v in fields) or kind != 'struct':
                ctor += f'\n\npublic {m.group(2)}() {{ }}'
            if fields and len(fields) <= 14:
                def arg(t, n, v):
                    simple = v if re.match(r'^[\w.\-]+$', v) and not v.startswith('new') else 'default'
                    low = n[0].lower() + n[1:]
                    return f'{t} @{low} = {simple}' if low in ('in', 'out', 'base', 'object', 'event') else f'{t} {low} = {simple}'
                def low(n):
                    l = n[0].lower() + n[1:]
                    return '@' + l if l in ('in', 'out', 'base', 'object', 'event') else l
                ctor += f'\n\npublic {m.group(2)}(' + ', '.join(arg(*f) for f in fields) + ')\n{\n' + \
                        ''.join(f'{n} = {low(n)};\n' for _, n, _ in fields) + '}\n'
            return f'{access} {kind} {m.group(2)}\n{{{inner}{ctor}}}'
        if re.match(r'enum class \w+\s*(:[^;{]*)?;', t):
            return ''
        m = re.match(r'using (\w+)\s*=', t)
        if m or t.startswith('friend') or t.startswith('using '):
            return '// ' + re.sub(r'\s+', ' ', t)
        m = re.match(r'(?P<pre>(?:static |explicit |virtual |inline |constexpr )*)(?P<ret>[\w:<>,\s&*?]*?[\w>&*])\s*(?P<name>~?\w+)\s*\(', t, re.S)
        if m and '=' not in t[:m.end()]:
            e = close(t, m.end() - 1)
            args = t[m.end():e - 1]
            static = 'static' in m.group('pre')
            sig = self.types(self.params(self.types(args)))
            if not brace:
                self.signatures[(m.group('name'), len(split_args(args)))] = (access, static, sig, pending.strip())
                return ''
            ret = self.ret(m.group('ret'))
            tail = t[t.index('{', e):]
            return f'{access} {"static " if static else ""}{ret} {m.group("name")}({sig})' + \
                   (' ' if '\n' not in t[e:t.index('{', e)] and '\n' not in tail else '\n') + self.body(tail)
        # a field
        scalar = re.match(r'(?:inline |static )*constexpr ', t) is not None
        t = self.code(t)
        if scalar and not t.startswith('const') and re.match(r'(int|float|ushort|byte|uint|double|bool|short|ulong|string) \w+\s*=', t):
            t = 'const ' + t
        t = t.replace(' = default;', ';')
        static = re.match(r'static ', t)
        t = re.sub(r'^static ', '', t)
        t = re.sub(r'(?<=\w)\{\};', ' = new();', t)
        t = re.sub(r'^((?:List|Dictionary|HashSet)<[^;=()]+>) (\w+);', r'\1 \2 = new();', t)
        if fields_capital:
            t = re.sub(r'(?<=[ ])(?<!= )([a-z]\w*)(?=(?: = [^;,]+)?[,;])', lambda q: capital(q.group(1)), t) if not re.search(r'\bk[A-Z]', t) else t
        return f'{access} {"static readonly " if static and not t.startswith("const") else ""}{t}'

    def ret(self, r):
        r = self.types(r.strip())
        r = re.sub(r'\bconst\s+', '', r)
        pointer = r.rstrip().endswith('*')
        return re.sub(r'\s*[&*]+$', '', r).strip() + ('?' if pointer else '')

    def source(self, text, cls):
        s = self.hide(text)
        s = re.sub(r'^[ \t]*#[^\n]*\n', '', s, flags=re.M)
        s = re.sub(r'\[\[\w+(?:\([^\]]*\))?\]\]\s*', '', s)
        s = re.sub(r'\busing namespace [^;]+;|\busing [\w:]+;', '', s)
        s = self.unwrap(s, r'namespace (?:GalaxyEggbert::)?[\w:]+\s*\{')
        s = self.unwrap(s, r'namespace\s*\{')
        # file-local declarations become private statics
        out, i = '', 0
        pat = re.compile(r'(?m)^[ \t]*(?:template<[^\n]*\n[ \t]*)?(?P<ret>(?:(?:inline|static|constexpr|const|thread_local) )*[\w:<>,&*? ]*?[\w>&*?])?\s*\b(?P<cls>\w+::)?(?P<name>~?\w+)\s*\(')
        while i < len(s):
            m = re.compile(r'\s+|\x01\d+\x02').match(s, i)
            if m:
                out += m.group(0)
                i = m.end()
                continue
            line = s.rfind('\n', 0, i) + 1
            m = re.compile(r'(?P<ret>(?:[\w:<>,&*?\[\] \n]*?[\w>&*?\]])\s+)?[&*]?(?P<cls>(?:\w+::)*)(?P<name>~?\w+)\s*\(').match(s, i)
            semi = s.find(';', i)
            eq = s.find('=', i)
            br = s.find('{', i)
            if m and (eq < 0 or m.end() < eq) and not re.match(r'(struct|enum|class|using)\b', s[i:]):
                e = close(s, m.end() - 1)
                rest = re.compile(r'\s*(?:const)?\s*(?:noexcept)?\s*(?:->\s*[\w:<>]+)?\s*(?::(?P<init>[^;{]*(?:\{[^{}]*\}[^;{]*)*?))?\s*(?=[{;])').match(s, e)
                if rest and s[rest.end()] == '{':
                    end = close(s, rest.end(), '{', '}')
                    args = s[m.end():e - 1]
                    name = m.group('name')
                    own = m.group('cls') != ''
                    access, static, sig, doc = self.signatures.get((name, len(split_args(args))), ('private', False, None, '')) if own else ('private', True, None, '')
                    if sig is None:
                        sig = self.types(self.params(self.types(args)))
                    else:
                        # the names of the definition, which its body uses, with the declaration's defaults
                        ours = split_args(self.types(self.params(self.types(args))))
                        theirs = split_args(sig)
                        if len(ours) == len(theirs):
                            merged = []
                            for a, b in zip(ours, theirs):
                                a, b = a.split(' = ')[0], b.partition(' = ')
                                merged.append(re.sub(r'@?\w+$', lambda _: re.search(r'@?\w+$', a).group(0), b[0]) + b[1] + b[2])
                            sig = ', '.join(merged)
                    ret = self.ret(re.sub(r'\b(?:inline|static|constexpr)\s+', '', m.group('ret') or ''))
                    ret = ret.replace(cls + '::', '').replace('::', '.')
                    indent = s[line:i]
                    out += doc + ('\n' if doc else '')
                    out += f'{access} {"static " if static else ""}{ret} {name}({sig})'.replace('  ', ' ')
                    if rest.group('init'):
                        out += ' // init: ' + re.sub(r'\s+', ' ', rest.group('init'))
                    out += '\n' + indent + self.body(s[rest.end():end])
                    i = end
                    continue
            # a declaration
            if semi < 0:
                print('left over:', s[i:i + 300], file=sys.stderr)
                break
            if br >= 0 and (semi < 0 or br < semi):
                end = close(s, br, '{', '}')
                end = s.index(';', end) + 1
            else:
                end = semi + 1
            decl = s[i:end]
            if re.match(r'(struct|enum|class)\b', decl):
                out += self.member(decl, 'private', False, False)
            elif re.match(r'(?:\[\[nodiscard\]\]\s*)?[\w:<>& ]+\([^=]*\)[^=]*;$', decl, re.S):
                pass  # a forward declaration
            else:
                decl = re.sub(r'^thread_local (?:const )?', '[System.ThreadStatic] ', decl)
                c = self.code(decl).replace('ReadOnlySpan<int> ', 'int[] ').replace('ReadOnlySpan<float> ', 'float[] ').replace('ReadOnlySpan<ushort> ', 'ushort[] ')
                c = re.sub(r'^inline ', '', c)
                if not c.strip():
                    i = end
                    continue
                kind = 'private ' if re.match(r'const |\[', c) else 'private static readonly '
                out += re.sub(r'^\[System.ThreadStatic\] ', '[System.ThreadStatic] private static ', c) if c[0] == '[' else kind + c
            i = end
        return out

    def unwrap(self, s, pattern):
        while True:
            m = re.search(pattern, s)
            if not m:
                return s
            end = close(s, m.end() - 1, '{', '}')
            inner = s[m.end():end - 1]
            s = s[:m.start()] + inner + s[end:]


def reindent(s, base=1):
    """Indents by braces; a line that continues a statement keeps its extra spaces."""
    out, depth, parens = [], base, 0
    prev = None
    for line in s.split('\n'):
        t = line.strip()
        if not t:
            if out and out[-1] != '':
                out.append('')
            continue
        code = re.sub(r'//.*|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])\'', '', t)
        lead = len(re.match(r'[}\])]*', code).group(0)) if code[:1] == '}' else 0
        closes = 1 if code.startswith('}') else 0
        own = len(line) - len(line.lstrip())
        cont = prev is not None and not (prev.endswith(',') and parens <= 0) and not re.search(r'[;{}:]\s*$|^\s*$', prev) and not code.startswith('{') and prev != ''
        out.append('    ' * max(0, depth - closes) + ('    ' if cont and not re.search(r'^(case|default)\b', code) and code else '') + t)
        depth += code.count('{') - code.count('}')
        parens = max(0, parens + code.count('(') - code.count(')')) if not re.search(r'[;{}]$', code) else 0
        if code:
            prev = code
    return '\n'.join(out)


def preprocess(text):
    """Keeps the desktop's branches of #if ... #else ... #endif (Linux; the port asks the system at run time)."""
    out, stack = [], []
    for line in text.split('\n'):
        m = re.match(r'\s*#\s*(if|ifdef|ifndef|elif|else|endif)\b(.*)', line)
        if not m:
            if all(kept for kept, _ in stack) and not re.match(r'\s*#\s*(define|undef|pragma|error)\b', line):
                out.append(line)
            continue
        word, rest = m.group(1), re.sub(r'//.*', '', m.group(2)).strip()
        if word in ('ifdef', 'ifndef'):
            rest = ('!' if word == 'ifndef' else '') + f'defined({rest})'
            word = 'if'
        if word in ('if', 'elif'):
            e = re.sub(r'defined\s*\(?\s*(\w+)\s*\)?', lambda q: str(q.group(1) in ('__linux__', '__unix__')), rest)
            e = re.sub(r'!(?!=)', ' not ', e.replace('&&', ' and ').replace('||', ' or '))
            value = bool(eval(re.sub(r'\b(?!True\b|False\b|and\b|or\b|not\b)[A-Za-z_]\w*', '0', e)))
        if word == 'if':
            stack.append((value, value))
        elif word == 'elif':
            _, taken = stack.pop()
            stack.append((value and not taken, value or taken))
        elif word == 'else':
            _, taken = stack.pop()
            stack.append((not taken, True))
        else:
            stack.pop()
    return '\n'.join(out)


def main():
    a = argparse.ArgumentParser()
    a.add_argument('--class', dest='cls', required=True)
    a.add_argument('--namespace', default='GalaxyEggbert.Game')
    a.add_argument('--static', action='store_true', help='free functions: a static class')
    a.add_argument('--xna', action='store_true', help='with the framework and the engine layer')
    a.add_argument('--classes', default='', help='structs that become classes, comma separated')
    a.add_argument('--declared', default='', help='a header read for its signatures only: the output is a partial class')
    a.add_argument('--out', required=True)
    a.add_argument('files', nargs='+')
    o = a.parse_args()
    c = Converter()
    c.classes = set(o.classes.split(','))
    body = ''
    if o.declared:
        c.header(preprocess(open(o.declared).read()), o.cls)
    for f in o.files:
        text = preprocess(open(f).read())
        if f.endswith('.hpp') and not o.static:
            body += c.header(text, o.cls)
        else:
            body += c.source(text, o.cls)
    if o.static:
        body = re.sub(r'(?m)^(\s*)private ', r'\1public ', body)
    body = c.show(body)
    if o.declared:
        body = re.sub(r'\b' + o.cls + r'::', '', body)
    head = f'namespace {o.namespace};\n\npublic {"static" if o.static else "sealed"}{" partial" if o.declared else ""} class {o.cls}\n{{\n'
    usings = 'using System;\nusing System.Collections.Generic;\nusing GalaxyEggbert.Def;\nusing GalaxyEggbert.Worlds;\n'
    if o.xna:
        usings += 'using GalaxyEggbert.Engine;\nusing Microsoft.Xna.Framework;\nusing Microsoft.Xna.Framework.Graphics;\n'
    usings += '\n'
    open(o.out, 'w').write(usings + head + reindent(body.strip('\n')) + '\n}\n')


if __name__ == '__main__':
    main()
