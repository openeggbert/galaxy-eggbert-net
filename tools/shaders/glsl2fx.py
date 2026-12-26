#!/usr/bin/env python3
"""The first draft of the .fx files from the GLSL inside the original's C++ sources.

    tools/shaders/glsl2fx.py [names...]     writes src/GalaxyEggbert.Game/Shaders/<name>.fx

A program is a vertex and a fragment source; both become one Direct3D 9 effect (shader model 3) with one technique. Inputs, outputs and
uniforms become globals set and read by two small entry functions, so that the functions between stay as the original has them.
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SOURCE = os.path.join(HERE, '../../../galaxy-eggbert/src/GalaxyEggbert/Game/')
OUT = os.path.join(HERE, '../../src/GalaxyEggbert.Game/Shaders/')

SEMANTICS = {'aPosition': 'POSITION0', 'aNormal': 'NORMAL0', 'aTexCoord': 'TEXCOORD0', 'aColor': 'COLOR0', 'aWeights': 'BLENDWEIGHT0',
             'aIndices': 'BLENDINDICES0', 'aPos': 'POSITION0'}
UNITS = {'uTexture': 0, 'uShadowMap': 1, 'uShadowMapFar': 2, 'uEnv': 3, 'uSurfaceMap': 4, 'uNormalMap': 5, 'uScreenOcclusion': 6,
         'uReliefGi': 7, 'uBloom': 1}
TYPES = {'float': 'float', 'int': 'int', 'vec2': 'float2', 'vec3': 'float3', 'vec4': 'float4', 'mat4': 'float4x4', 'mat3': 'float3x3',
         'ivec2': 'int2', 'ivec3': 'int3', 'bvec3': 'bool3'}
MATRICES = r'(?:Projection|View|World|uLightViewProjFar|uLightViewProj|skin|projection|uInverseViewProjection|uPreviousViewProjection|uInverseView)'


def closing(s, i):
    depth = 0
    for j in range(i, len(s)):
        depth += (s[j] == '(') - (s[j] == ')')
        if depth == 0:
            return j
    raise ValueError(s[i:i + 60])


def arguments(s):
    out, depth, start = [], 0, 0
    for i, c in enumerate(s):
        depth += (c in '([') - (c in ')]')
        if c == ',' and depth == 0:
            out.append(s[start:i])
            start = i + 1
    return out + [s[start:]]


def calls(s, name, change):
    """Rewrites every call of `name`, innermost last."""
    i = 0
    while True:
        m = re.compile(r'(?<![\w.])' + name + r'\s*\(').search(s, i)
        if not m:
            return s
        j = closing(s, m.end() - 1)
        new = change([a.strip() for a in arguments(s[m.end():j])])
        s = s[:m.start()] + new + s[j + 1:]
        i = m.start() + 1


def operand(s, i):
    """The end of the operand at i: a name, a call or a parenthesis, with its swizzle."""
    while s[i] == ' ':
        i += 1
    m = re.compile(r'\w*').match(s, i)
    j = m.end()
    if j < len(s) and s[j] == '(':
        j = closing(s, j) + 1
    m = re.compile(r'\.\w+').match(s, j)
    return m.end() if m else j


def products(s):
    """matrix * vector (column vectors) to mul(vector, matrix) (row vectors), from the right."""
    pattern = re.compile(r'(?<![\w.])(mat3\(' + MATRICES + r'\)|' + MATRICES + r'|Skin\(aIndices, aWeights\))\s*\*\s*')
    while True:
        found = list(pattern.finditer(s))
        if not found:
            return s
        m = found[-1]
        end = operand(s, m.end())
        matrix = m[1]
        if matrix.startswith('mat3('):
            matrix = '(float3x3)' + matrix[5:-1]
        s = s[:m.start()] + f'mul({s[m.end():end].strip()}, {matrix})' + s[end:]


def constructors(s):
    for glsl in ('vec2', 'vec3', 'vec4', 'ivec2', 'ivec3'):
        hlsl = TYPES[glsl]
        s = calls(s, glsl, lambda a: f'(({hlsl})({a[0]}))' if len(a) == 1 else f'{hlsl}({", ".join(a)})')
    return s


def translate(s):
    s = re.sub(r'\bnear\b', 'nearAt', s)
    s = re.sub(r'\bfar\b', 'farAt', s)
    s = products(s)
    s = constructors(s)
    s = calls(s, 'textureLod', lambda a: f'tex2Dlod({a[0]}, float4({a[1]}, 0.0, {a[2]}))')
    s = calls(s, 'texture', lambda a: f'tex2D({a[0]}, {a[1]})')
    s = calls(s, 'atan', lambda a: f'atan2({a[0]}, {a[1]})' if len(a) == 2 else f'atan({a[0]})')
    for a, b in {'mix': 'lerp', 'fract': 'frac', 'dFdx': 'ddx', 'dFdy': 'ddy', 'inversesqrt': 'rsqrt', 'mod': 'fmod'}.items():
        s = re.sub(rf'(?<![\w.]){a}(?=\()', b, s)
    for a, b in TYPES.items():
        s = re.sub(rf'(?<![\w.]){a}(?=[\s)])', b, s)
    s = re.sub(r'(?<![\w.])int\(', '(int)(', s)
    s = re.sub(r'(?<![\w.])float\(', '(float)(', s)
    s = re.sub(r'(?m)^const (?=float|int)', 'static const ', s)
    # Loops over the lights: no way out of a loop in shader model 3 without a gradient's trouble. An absent light has no colour, a light out
    # of reach adds nothing.
    s = re.sub(r'\n *if \(i >= uPointCount\) break;', '', s)
    s = re.sub(r'\n *if \(reach <= 0\.0\) continue;', '', s)
    return s


def raw_strings(path):
    text = open(SOURCE + path).read()
    found = {}
    for m in re.finditer(r'(?:const char\* const|constexpr const char\*) (k\w+) = R"\((.*?)\)"', text, re.S):
        found[m[1]] = m[2]
    return found


GL_DEPTH = 'gl_Position.z = gl_Position.z * 2.0 - gl_Position.w;'


# fxc brings a sine's angle into one turn too roughly for a hash that takes the sine's far digits: the noise was another one
# than the original's. The turn is taken away in three parts here, each product exact, and the sine is its series.
# MojoShader writes constants with nine decimals: none is small enough to lose its digits.
EXACT_SIN = '''
float ExactSin(float x)
{
    float k = floor(x * 0.15915494 + 0.5);
    float small = k * 0.00390625;
    float r = ((x - k * 6.28125) - k * 0.001953125) + small * 0.00456136202;
    r = r > 1.5707963 ? 3.1415927 - r : (r < -1.5707963 ? -3.1415927 - r : r);
    float s = r * r;
    return r * (1.0 - s * 0.16666667 * (1.0 - s * 0.05 * (1.0 - s * 0.023809524 * (1.0 - s * 0.013888889 * (1.0 - s * 0.0090909091)))));
}
'''


def effect(name, title, vertex, fragment, patches=()):
    ins, varyings, uniforms = [], {}, {}

    def declarations(s, stage):
        def layout(m):
            ins.append((m[1], m[2]))
            return ''
        s = re.sub(r'(?m)^layout\(location = \d+\) in (\w+) (\w+);[^\n]*\n', layout, s)

        def varying(m):
            if m[3] != 'FragColor':
                varyings[m[3]] = m[2]
            return ''
        s = re.sub(r'(?m)^(in|out) (\w+) (\w+);[^\n]*\n', varying, s)

        def uniform(m):
            uniforms.setdefault(m[2], (m[1], m[3] or '', m[4].strip()))
            return ''
        return re.sub(r'(?m)^uniform (\w+) (\w+)(\[\d+\])?;([^\n]*)\n', uniform, s)

    vertex, fragment = declarations(vertex, 'v'), declarations(fragment, 'f')
    body = vertex.replace('void main()', 'void VertexMain()') + '@@' + fragment.replace('void main()', 'void PixelMain()')
    body = re.sub(r'\n *' + re.escape(GL_DEPTH), '', body)
    body = translate(body)
    for old, new in patches:
        if old not in body:
            print(f'{name}: patch does not fit: {old[:70]!r}')
        body = body.replace(old, new)
    exact = 'frac(sin(' in body  # the noise's hash
    body = body.replace('frac(sin(', 'frac(ExactSin(')
    vertex, fragment = body.split('@@')

    out = [f'// {title}. From the original\'s GLSL (tools/shaders/glsl2fx.py), kept by hand since.\n']
    for uniform, (kind, array, comment) in uniforms.items():
        comment = ' ' + comment if comment else ''
        if kind == 'sampler2D':
            out.append(f'sampler2D {uniform} : register(s{UNITS[uniform]});{comment}')
        else:
            out.append(f'{TYPES[kind]} {uniform}{array};{comment}')
    out.append('')
    screen = 'gl_FragCoord' in fragment
    for v, kind in varyings.items():
        out.append(f'static {TYPES[kind]} {v};')
    if exact:
        fragment = EXACT_SIN + fragment
    out.append('static float4 gl_Position;\nstatic float4 FragColor;')
    if screen:
        out.append('static float2 gl_FragCoord; // the pixel, whole')
        fragment = fragment.replace('gl_FragCoord.xy', 'gl_FragCoord')
    parameters = ', '.join([f'{TYPES[k]} {n}_ : {SEMANTICS[n]}' for k, n in ins])
    outs = ''.join(f', out {TYPES[k]} {n}_ : TEXCOORD{i}' for i, (n, k) in enumerate(varyings.items()))
    reads = ''.join(f', {TYPES[k]} {n}_ : TEXCOORD{i}' for i, (n, k) in enumerate(varyings.items()))
    for k, n in ins:
        out.append(f'static {TYPES[k]} {n};')
    out.append(vertex.rstrip())
    out.append(fragment.rstrip())
    out.append(f'\nvoid VS({parameters}, out float4 position_ : POSITION0{outs})\n{{')
    out += [f'    {n} = {n}_;' for _, n in ins]
    out.append('    VertexMain();\n    position_ = gl_Position;')
    out += [f'    {n}_ = {n};' for n in varyings]
    head = 'float2 pixel_ : VPOS' if screen else ''
    out.append(f'}}\n\nfloat4 PS({(head + reads) if screen else reads[2:]}) : COLOR0\n{{')
    if screen:
        out.append('    gl_FragCoord = floor(pixel_); // whole in Direct3D, the middle in MojoShader')
    out += [f'    {n} = {n}_;' for n in varyings]
    out.append('    PixelMain();\n    return FragColor;\n}\n')
    out.append('technique Main\n{\n    pass Pass0\n    {\n        VertexShader = compile vs_3_0 VS();\n        PixelShader = compile ps_3_0 PS();\n    }\n}\n')
    os.makedirs(OUT, exist_ok=True)
    text = re.sub(r'\n{3,}', '\n\n', '\n'.join(out))
    open(OUT + name + '.fx', 'w').write(text)


def terrain_vertex(text, occluded, ultra=False):
    body = re.search(r'std::string TerrainVertex.*?source \+= R"\((.*?)\)";', text, re.S)[1]
    source = '\nlayout(location = 0) in vec3 aPosition;\nlayout(location = 1) in vec3 aNormal;\n'
    source += ('layout(location = 2) in vec4 aColor;\nlayout(location = 3) in vec2 aTexCoord;\n' if occluded
               else 'layout(location = 2) in vec2 aTexCoord;\n') + body
    if ultra:
        source = 'out vec4 vGi;\n' + source + ('    vGi = aColor;\n' if occluded else '    vGi = vec4(0.5, 0.5, 0.5, 1.0);\n')
    return source + ('    vOcclusion = aColor.r;\n}\n' if occluded else '    vOcclusion = 1.0;\n}\n')


# Where a picture drawn into has its first row on top (Direct3D), a clip position's y turns.
SHADOW = [
    ('float2 coord = (p.xy * 0.5 + 0.5) / texel - 0.5;', 'float2 at = MapPlace(p);\n    float2 coord = at / texel - 0.5;'),
    ('uv - (p.xy * 0.5 + 0.5)', 'uv - at'),
    ('float2 uv = p.xy * 0.5 + 0.5;', 'float2 uv = MapPlace(p);'),
    ('return 2.0 * float2(', 'return float2(2.0, -2.0) * float2('),
    ('tex2D(map, uv)', 'tex2Dlod(map, float4(uv, 0.0, 0.0))'),
    ('float UnpackDepth(', '// A place on a shadow map: its first row is the top one.\nfloat2 MapPlace(float3 p)\n{\n'
     '    return p.xy * float2(0.5, -0.5) + 0.5;\n}\nfloat UnpackDepth('),
]


# Ultra: the picture lies the other way round, so its derivative downwards is turned; the occlusion is read at the pixel itself; whole
# numbers are floats in shader model 3.
ULTRA = SHADOW + [
    ('float3 dp2 = ddy(vWorld);', 'float3 dp2 = -ddy(vWorld);'),
    ('float2 duv2 = ddy(uv);', 'float2 duv2 = -ddy(uv);'),
    ('texelFetch(uScreenOcclusion, ((int2)(gl_FragCoord.xy)), 0)', 'tex2Dlod(uScreenOcclusion, float4((gl_FragCoord.xy + 0.5) * uScreenTexel, 0.0, 0.0))'),
]
RELIEF = [
    ('float3 ReliefGi(float3 n)', 'float3 ReliefRow(float across, float row)\n{\n    return tex2Dlod(uReliefGi, float4((across + 0.5) / 64.0, (row + 0.5) / 48.0, 0.0, 0.0)).rgb;\n}\nfloat3 ReliefGi(float3 n)'),
    ('int3 c = clamp(((int3)(floor(vWorld - n * 0.3 - uReliefGiBox.xyz))), ((int3)(0)), ((int3)(7)));', 'float3 c = clamp(floor(vWorld - n * 0.3 - uReliefGiBox.xyz), 0.0, 7.0);'),
    ('int across = c.x + 8 * c.z;', 'float across = c.x + 8.0 * c.z;'),
    ('texelFetch(uReliefGi, int2(across, c.y + 8 * (n.x > 0.0 ? 1 : 0)), 0).rgb', 'ReliefRow(across, c.y + 8.0 * (n.x > 0.0 ? 1.0 : 0.0))'),
    ('texelFetch(uReliefGi, int2(across, c.y + 8 * (n.y > 0.0 ? 3 : 2)), 0).rgb', 'ReliefRow(across, c.y + 8.0 * (n.y > 0.0 ? 3.0 : 2.0))'),
    ('texelFetch(uReliefGi, int2(across, c.y + 8 * (n.z > 0.0 ? 5 : 4)), 0).rgb', 'ReliefRow(across, c.y + 8.0 * (n.z > 0.0 ? 5.0 : 4.0))'),
]
GEOMETRY = [('cross(ddx(vView), ddy(vView))', 'cross(ddx(vView), -ddy(vView))')]


def sprite_ultra_vertex(text, colored):
    found = re.search(r'std::string SpriteUltraVertex\(.*?source \+= R"\((.*?)\)";.*?source \+= R"\((.*?)\)";', text, re.S)
    head = ('\nlayout(location = 0) in vec3 aPosition;\nlayout(location = 1) in vec4 aColor;\nlayout(location = 2) in vec2 aTexCoord;\n' if colored
            else '\nlayout(location = 0) in vec3 aPosition;\nlayout(location = 1) in vec2 aTexCoord;\n')
    return head + found[1] + ('    vColor = aColor;\n' if colored else '    vColor = vec4(1.0);\n') + found[2]


def geometry_terrain_vertex(text):
    return ('\nlayout(location = 0) in vec3 aPosition;\nlayout(location = 1) in vec2 aTexCoord;\n' +
            re.search(r'std::string GeometryTerrainVertex.*?R"\((.*?)\)"', text, re.S)[1])


def main():
    scene, surface, post = raw_strings('SceneShaders.cpp'), raw_strings('SurfaceShaders.cpp'), raw_strings('PostProcess.cpp')
    waves = raw_strings('WaterWaves.hpp')['kWaterWavesGlsl']
    text = open(SOURCE + 'SceneShaders.cpp').read()
    light, pack, skin = scene['kLighting'], scene['kPack'], scene['kSkin']
    ultra, geometry = scene['kUltraLighting'], scene['kGeometryCommon']
    common, vertex = surface['kSurfaceCommon'], surface['kSurfaceVertex']
    screen = ('\nlayout(location = 0) in vec3 aPos;\nlayout(location = 1) in vec2 aTexCoord;\nout vec2 TexCoord;\nvoid main()\n{\n'
              '    gl_Position = vec4(aPos, 1.0);\n    TexCoord = aTexCoord;\n}\n')
    programs = {
        'DepthSolid': ('The shadow map: what is solid', scene['kDepthSolidVertex'], pack + scene['kDepthSolidFragment']),
        'DepthCutout': ('The shadow map: the cutouts, whose clear texels throw no shadow', scene['kDepthCutoutVertex'], pack + scene['kDepthCutoutFragment']),
        'DepthSkinned': ('The shadow map: the models', skin + scene['kDepthSkinnedVertex'], pack + scene['kDepthSolidFragment']),
        'TerrainOccluded': ('The terrain with its baked corners', terrain_vertex(text, True), light + scene['kTerrainFragment'], SHADOW),
        'TerrainLit': ('The terrain\'s reliefs, the grass and the cubes', terrain_vertex(text, False), light + scene['kTerrainFragment'], SHADOW),
        'Cutout': ('The terrain\'s cutouts', scene['kCutoutVertex'], light + scene['kCutoutFragment'], SHADOW),
        'Model': ('The models', skin + scene['kModelVertex'], light + scene['kModelFragment'] + scene['kModelMain'], SHADOW),
        'Sprite': ('The billboards', scene['kSpriteVertex'], light + scene['kSpriteFragment'], SHADOW),
        'Water': ('The water', vertex, common + waves + surface['kWaterBody'] + surface['kWaterFragment']),
        'Lava': ('The lava', vertex, common + surface['kLavaFragment']),
        'TerrainUltraOccluded': ('Ultra: the terrain with the light from around it', terrain_vertex(text, True, True), light + ultra + scene['kTerrainUltraFragment'], ULTRA + RELIEF),
        'TerrainUltraLit': ('Ultra: the terrain\'s reliefs, the grass and the cubes', terrain_vertex(text, False, True), light + ultra + scene['kTerrainUltraFragment'], ULTRA + RELIEF),
        'ModelUltra': ('Ultra: the models', skin + scene['kModelVertex'], light + scene['kModelFragment'] + ultra + scene['kModelUltraMain'], ULTRA),
        'SpriteUltra': ('Ultra: the billboards', sprite_ultra_vertex(text, False), light + ultra + scene['kSpriteUltraFragment'], ULTRA),
        'ParticleUltra': ('Ultra: the particles', sprite_ultra_vertex(text, True), light + ultra + scene['kSpriteUltraFragment'], ULTRA),
        'GeometrySolid': ('Ultra: what each pixel shows', scene['kGeometrySolidVertex'], geometry + scene['kGeometrySolidFragment'], GEOMETRY),
        'GeometryCutout': ('Ultra: what each pixel shows, the cutouts', scene['kGeometryCutoutVertex'], geometry + scene['kGeometryCutoutFragment'], GEOMETRY),
        'GeometrySkinned': ('Ultra: what each pixel shows, the models', skin + scene['kGeometrySkinnedVertex'], geometry + scene['kGeometrySolidFragment'], GEOMETRY),
        'GeometryTerrain': ('Ultra: what each pixel shows, the terrain', geometry_terrain_vertex(text), geometry + scene['kGeometryTerrainFragment'], GEOMETRY),
        'GeometryWater': ('Ultra: what each pixel shows, the water', scene['kGeometryWaterVertex'], geometry + waves + scene['kGeometryWaterFragment'], GEOMETRY),
        'WaterUltra': ('Ultra: the water', vertex, common + surface['kSurfaceUltra'] + waves + surface['kWaterBody'] + surface['kWaterUltraFragment']),
        'LavaUltra': ('Ultra: the lava', vertex, common + surface['kSurfaceUltra'] + surface['kLavaUltraFragment']),
        'Bright': ('The glow: what shines', screen, post['kBrightFragment']),
        'Blur': ('The glow: blurred one way', screen, post['kBlurFragment']),
        'Composite': ('The glow laid over the picture', screen, post['kCompositeFragment']),
        'Fxaa': ('The edges smoothed (FXAA)', screen, post['kFxaaFragmentSource']),
    }
    for name in sys.argv[1:] or programs:
        effect(name, *programs[name])


main()
