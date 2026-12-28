# N1-L3 z blokami A/B/V Tantaresa (Libra) i resztą z RN (kratownice, osłony, SAS, G/D, LK, LOK, platforma, wieża).
# Wejście: craft „N1-L3 RSS.craft”. Wyjście: „N1-L3 Tantares.craft”. Geometria zmierzona z .mu (tools/craft/n1_tantares.md w commicie).
import re, sys, random
SRC, DST, RAMA_CFG = sys.argv[1], sys.argv[2], sys.argv[3]
K = 1.58                       # skala TweakScale bloków Tantaresa (szczyt Bloku V ≈ dół osłony L3 RN, dół Bloku A ≈ platforma N1)
X0, Z0 = 0.486122429, 1.80197287
s = open(SRC, encoding='utf-8-sig').read()
head, *blocks = re.split(r'\nPART\n\{', s)
P = {}
order = []
for b in blocks:
    n = re.search(r'\n\tpart = (\S+)', b).group(1); P[n] = b; order.append(n)
def find(pfx): return [n for n in order if n.startswith(pfx + '_')]
gint = find('rn.n1.blockg.int')[0]; bint = find('rn.n1.blockb.int')[0]; aint = find('rn.n1.blocka.int')[0]
plat = find('N1platforma')[0]
removed = find('rn.n1.blocka') + find('rn.n1.blockb') + find('rn.n1.blockv') + find('rn.NK-15') + find('rn.NK-15V') + find('rn.NK-21')
oldV, oldB, oldA = find('rn.n1.blockv')[0], find('rn.n1.blockb')[0], find('rn.n1.blocka')[0]
def pos(n): return [float(x) for x in re.search(r'\n\tpos = (\S+)', P[n]).group(1).split(',')]
y_gint = pos(gint)[1]
# --- wysokości (y świata; osie części pionowe)
S_AI = 5.925 / (4.4525 * 0.9988)      # kratownica A–B: średnia promieni (góra 4.207, dół 4.698) = r 3.75·K
S_BI = 3.95 / (3.2495 * 0.9988)       # kratownica B–V: (3.125, 3.374) = r 2.5·K
yV = y_gint - 3.875 * K
yBI = (yV - 3.875 * K) - 1.82475 * 0.9988 * S_BI
yB = (yBI - 1.96992 * 0.9988 * S_BI) - 6.875 * K
yAI = (yB - 6.875 * K) - 2.57742 * 0.9988 * S_AI
yA = (yAI - 2.5007 * 0.9988 * S_AI) - 8.5 * K
yC = yA - 8.5 * K - 1.75 * K
y_exit_new = yC - 1.5 * K
# platforma: wylot dysz 1.355 m nad początkiem platformy, jak NK-15 w N1-L3 RSS
y_exit_old = pos(find('rn.NK-15')[0])[1] - 2.966 * 0.56072 * 1.1
dy_plat = (y_exit_new - 1.355) - pos(plat)[1]
print('yV %.3f yBI %.3f yB %.3f yAI %.3f yA %.3f yC %.3f wylot %.3f (stary %.3f) platforma %+.3f' % (yV, yBI, yB, yAI, yA, yC, y_exit_new, y_exit_old, dy_plat))
ids = set(int(n.rsplit('_', 1)[1]) for n in order)
def nid():
    while True:
        i = random.randint(4100000000, 4199999999)
        if i not in ids: ids.add(i); return i
random.seed(1958)
def setf(b, k, v): return re.sub(r'(\n\t' + k + r' = )[^\n]*', lambda m: m.group(1) + v, b, count=1)
def f3(v): return ','.join('%.7g' % x for x in v)
def ts_module(default, cur, typ='stack'):
    return ('\tMODULE\n\t{\n\t\tname = TweakScale\n\t\tisEnabled = True\n\t\tcurrentScaleFactor = %.8g\n\t\tdefaultTransformScale = (1, 1, 1)\n'
            '\t\textraCost = 0\n\t\textraMass = 0\n\t\tstagingEnabled = True\n\t\ttype = %s\n\t\tdefaultScale = %g\n\t\tcurrentScale = %.8g\n'
            '\t\tEVENTS\n\t\t{\n\t\t}\n\t\tACTIONS\n\t\t{\n\t\t}\n\t\tUPGRADESAPPLIED\n\t\t{\n\t\t}\n\t}\n') % (cur / default, typ, default, cur)
def node(name, ref, p, d):   # attN: pozycja węzła w układzie części (z TweakScale), kierunek
    q = '%s|%s|%s' % tuple('%.7g' % x for x in p); dd = '%s|%s|%s' % tuple('%.7g' % x for x in d)
    return '\tattN = %s,%s_%s_%s_%s_%s\n' % (name, ref, q, dd, q, dd)
def part(name, p, parent, links, attns, istg, dstg, sidx, sepI, mods, autostrut='Grandparent'):
    pid = random.randint(100000000, 4000000000)
    pp = pos(parent) if parent in P else NEW[parent]['pos']
    b = ('\n\tpart = %s\n\tpartName = Part\n\tpersistentId = %d\n\tpos = %s\n\tattPos = 0,0,0\n\tattPos0 = %s\n\trot = 0,0,0,1\n\tattRot = 0,0,0,1\n'
         '\tattRot0 = 0,0,0,1\n\tmir = 1,1,1\n\tsymMethod = Radial\n\tautostrutMode = %s\n\trigidAttachment = False\n\tistg = %d\n\tresPri = 0\n'
         '\tdstg = %d\n\tsidx = %d\n\tsqor = %d\n\tsepI = %d\n\tattm = 0\n\tsameVesselCollision = False\n\tmodCost = 0\n\tmodMass = 0\n\tmodSize = 0,0,0\n') % (
        name, pid, f3(p), f3([p[i] - pp[i] for i in range(3)]), autostrut, istg, dstg, sidx, istg if sidx >= 0 else -1, sepI)
    b += ''.join('\tlink = %s\n' % l for l in links) + ''.join(attns)
    b += '\tEVENTS\n\t{\n\t}\n\tACTIONS\n\t{\n\t}\n\tPARTDATA\n\t{\n\t}\n' + mods + '}'
    NEW[name] = {'pos': p, 'text': b}
    return b
NEW = {}
nV = 'libra.lv.fuel.tank.s4.s3.1_%d' % nid(); nB = 'libra.lv.fuel.tank.s6.s4.1_%d' % nid()
nA = 'libra.lv.fuel.tank.s7p5.s6.1_%d' % nid(); nC = 'rssb.n1.tantares.rama_%d' % nid()
e39 = ['libra.lv.engine.s0.3_%d' % nid() for _ in range(4)]; e43 = ['libra.lv.engine.s0.2_%d' % nid() for _ in range(8)]
ringV = [(0, 1.75), (0, -1.75), (1.75, 0), (-1.75, 0)]
ringB = [(0, 2.375), (0, -2.375), (2.375, 0), (-2.375, 0), (1.679379, 1.679379), (1.679379, -1.679379), (-1.679379, 1.679379), (-1.679379, -1.679379)]
ringBn = 'abcdefgh'
shrouds = [n for n in order if n.startswith('rn.n1.shroud.bot_')]
# węzły f1/f2 Bloku V (łatka N1_Tantares_wezly.cfg): x = ±1.954, y = 2.633 (jednostki części, bez TweakScale)
F_X, F_Y = 3.0882 / K, 3.875 - (y_gint - pos(shrouds[0])[1]) / K
print('węzły osłony na Bloku V: x ±%.4f, y %.4f' % (F_X, F_Y))
# Blok V
att = [node('top', gint, (0, 3.875 * K, 0), (0, K, 0)), node('bottom', bint, (0, -3.875 * K, 0), (0, -K, 0))]
for i, (x, z) in enumerate(ringV): att.append(node('ring_' + 'abcd'[i], e39[i], (x * K, -2 * K, z * K), (0, -K, 0)))
for sh in shrouds:
    sx = pos(sh)[0] - X0
    att.append(node('f1' if sx > 0 else 'f2', sh, (F_X * K if sx > 0 else -F_X * K, F_Y * K, 0), (0, K, 0)))
part(nV, [X0, yV, Z0], gint, e39 + [bint] + shrouds, att, 11, 16, -1, 11, ts_module(5, 5 * K))
for i, (x, z) in enumerate(ringV):
    part(e39[i], [X0 + x * K, yV - 2 * K - 1.0 * K, Z0 + z * K], nV, [], [node('top', nV, (0, 1.0 * K, 0), (0, K, 0))], 12, 17, i // 2, 11, ts_module(0.625, 0.625 * K))
# Blok B
att = [node('top', bint, (0, 6.875 * K, 0), (0, K, 0)), node('bottom', aint, (0, -6.875 * K, 0), (0, -K, 0))]
for i, (x, z) in enumerate(ringB): att.append(node('ring_' + ringBn[i], e43[i], (x * K, -4.325 * K, z * K), (0, -K, 0)))
part(nB, [X0, yB, Z0], bint, e43 + [aint], att, 12, 18, -1, 12, ts_module(5, 5 * K))
for i, (x, z) in enumerate(ringB):
    part(e43[i], [X0 + x * K, yB - 4.325 * K - 1.4 * K, Z0 + z * K], nB, [], [node('top', nB, (0, 1.4 * K, 0), (0, K, 0))], 14, 19, i // 2, 12, ts_module(0.625, 0.625 * K))
# Blok A + gromada silników
part(nA, [X0, yA, Z0], aint, [nC], [node('top', aint, (0, 8.5 * K, 0), (0, K, 0)), node('bottom', nC, (0, -8.5 * K, 0), (0, -K, 0))], 14, 20, -1, 14, ts_module(7.5, 7.5 * K))
# rama Tantaresa bez dysz (rssb_n1_tantares_rama, tools/craft/n1_tantares_rama.py) + 30 × NK-15 z RN na jej węzłach e1..e30
F15 = 1.38                       # TweakScale NK-15 (3.75 → 5.175): wylot śr. 1.6 m (prawdziwy 1.49), 24 silniki co 1.93 m po obwodzie
ENG = [l.split('=')[1].split(',') for l in open(RAMA_CFG, encoding='utf-8').read().splitlines() if l.strip().startswith('node_stack_e')]
ENG = [(float(x), float(y), float(z)) for x, y, z, *_ in ENG]
nk_tpl = P[find('rn.NK-15')[0]]
nk = ['rn.NK-15_%d' % nid() for _ in ENG]
att = [node('top', aint if False else nA, (0, 1.75 * K, 0), (0, K, 0))]
for i, (ex, ey, ez) in enumerate(ENG): att.append(node('e%d' % (i + 1), nk[i], (ex * K, ey * K, ez * K), (0, -K, 0)))
part(nC, [X0, yC, Z0], nA, nk + [plat], att, 14, 20, -1, 14, ts_module(5, 5 * K))
import math
y_exit_new = None
for i, (ex, ey, ez) in enumerate(ENG):
    top = 1.1 * 0.56072 * F15
    p = [X0 + ex * K, yC + ey * K - top, Z0 + ez * K]
    phi = math.atan2(ex, ez)              # lokalne +Z silnika na zewnątrz (wystające -Z do środka)
    q = '0,%.7g,0,%.7g' % (math.sin(phi / 2), math.cos(phi / 2))
    b = nk_tpl
    b = re.sub(r'\n\tpart = \S+', '\n\tpart = ' + nk[i], b, count=1)
    b = setf(b, 'persistentId', str(random.randint(100000000, 4000000000)))
    b = setf(b, 'pos', f3(p)); b = setf(b, 'rot', q); b = setf(b, 'attRot', q); b = setf(b, 'attRot0', q)
    b = setf(b, 'attPos', '0,0,0'); b = setf(b, 'attPos0', f3([p[0] - X0, p[1] - yC, p[2] - Z0]))
    b = re.sub(r'\n\tsym = [^\n]*', '', b); b = re.sub(r'\n\tlink = [^\n]*', '', b)
    b = setf(b, 'sidx', str(i // 2)); b = setf(b, 'istg', '16'); b = setf(b, 'sqor', '16')
    b = re.sub(r'attN = top,[^\n]*', 'attN = top,%s_0|%.7g|0_0|%.7g|0_0|%.7g|0_0|%.7g|0' % (nC, top, 0.56072 * F15, top, 0.56072 * F15), b)
    b = re.sub(r'attN = bottom,[^\n]*', 'attN = bottom,Null_0_0|%.7g|0_0|%.7g|0_0|%.7g|0_0|%.7g|0' % (-1.75 * 0.56072 * F15, -0.56072 * F15, -1.75 * 0.56072 * F15, -0.56072 * F15), b)
    b = re.sub(r'(name = TweakScale\n(?:.*\n)*?\t\tcurrentScaleFactor = )\S+', lambda m: m.group(1) + '%.8g' % F15, b, count=1)
    b = re.sub(r'(name = TweakScale\n(?:.*\n)*?\t\tcurrentScale = )\S+', lambda m: m.group(1) + '%.8g' % (3.75 * F15), b, count=1)
    NEW[nk[i]] = {'pos': p, 'text': b}
    ye = p[1] - 2.966 * 0.56072 * F15
    y_exit_new = ye if y_exit_new is None else min(y_exit_new, ye)
dy_plat = (y_exit_new - 1.355) - pos(plat)[1]
print('wylot NK-15 %.3f, platforma %+.3f, silników %d' % (y_exit_new, dy_plat, len(nk)))
# --- poprawki istniejących części
def ren(t, a, b): return t.replace(a + '_', b + '_') if a != b else t
def retarget(t, old, new): return t.replace(old, new)
for n in (gint,):
    P[n] = retarget(P[n], oldV, nV)
for sh in shrouds: P[sh] = retarget(P[sh], oldV, nV)
# kratownica B–V
b = P[bint]; b = retarget(retarget(b, oldV, nV), oldB, nB)
b = setf(b, 'pos', f3([X0, yBI, Z0]))
b = re.sub(r'(name = TweakScale\n(?:.*\n)*?\t\tcurrentScaleFactor = )\S+', lambda m: m.group(1) + '%.8g' % S_BI, b, count=1)
b = re.sub(r'(name = TweakScale\n(?:.*\n)*?\t\tcurrentScale = )\S+', lambda m: m.group(1) + '%.8g' % (5 * S_BI), b, count=1)
b = re.sub(r'attN = top,([^_]+_\d+)_[^\n]*', lambda m: 'attN = top,%s_0|%.7g|0_0|%.7g|0_0|%.7g|0_0|%.7g|0' % (nV, 1.82475 * 0.9988 * S_BI, 0.9988 * S_BI, 1.82475 * 0.9988 * S_BI, 0.9988 * S_BI), b)
b = re.sub(r'attN = bottom,([^_]+_\d+)_[^\n]*', lambda m: 'attN = bottom,%s_0|%.7g|0_0|%.7g|0_0|%.7g|0_0|%.7g|0' % (nB, -1.96992 * 0.9988 * S_BI, -0.9988 * S_BI, -1.96992 * 0.9988 * S_BI, -0.9988 * S_BI), b)
b = setf(b, 'attPos0', f3([0, yBI - yV, 0])); P[bint] = b
# kratownica A–B
b = P[aint]; b = retarget(retarget(b, oldB, nB), oldA, nA)
b = setf(b, 'pos', f3([X0, yAI, Z0]))
b = re.sub(r'(name = TweakScale\n(?:.*\n)*?\t\tcurrentScaleFactor = )\S+', lambda m: m.group(1) + '%.8g' % S_AI, b, count=1)
b = re.sub(r'(name = TweakScale\n(?:.*\n)*?\t\tcurrentScale = )\S+', lambda m: m.group(1) + '%.8g' % (6.25 * S_AI), b, count=1)
b = re.sub(r'attN = top,([^_]+_\d+)_[^\n]*', lambda m: 'attN = top,%s_0|%.7g|0_0|%.7g|0_0|%.7g|0_0|%.7g|0' % (nB, 2.57742 * 0.9988 * S_AI, 0.9988 * S_AI, 2.57742 * 0.9988 * S_AI, 0.9988 * S_AI), b)
b = re.sub(r'attN = bottom,([^_]+_\d+)_[^\n]*', lambda m: 'attN = bottom,%s_0|%.7g|0_0|%.7g|0_0|%.7g|0_0|%.7g|0' % (nA, -2.5007 * 0.9988 * S_AI, -0.9988 * S_AI, -2.5007 * 0.9988 * S_AI, -0.9988 * S_AI), b)
b = setf(b, 'attPos0', f3([0, yAI - yB, 0])); P[aint] = b
# platforma i wieża: przesunięcie w pionie, rodzic = gromada silników
for n in (plat, find('N1wieza')[0]):
    b = P[n]; p = pos(n); p[1] += dy_plat; b = setf(b, 'pos', f3(p)); P[n] = b
b = P[plat]; b = retarget(b, oldA, nC); b = setf(b, 'attPos0', f3([0, pos(plat)[1] - yC, 0])); P[plat] = b
# --- złożenie
out = re.sub(r'\nship = [^\n]*', '\nship = N1-L3 Tantares', '\n' + head, count=1)[1:]
out = re.sub(r'\ndescription = [^\n]*', '\ndescription = N1-L3: bloki A, B, V z Tantaresa (Libra – NK-33/NK-43/NK-39) w skali TweakScale %.2f, Blok A: rama Tantaresa + 30 × NK-15 z RN; kratownice, osłona L3 z wieżą SAS, Bloki G i D, LK, LOK, platforma i wieża z N1-L3 RSS (RN, N1_Bajkonur). RSSBalancer: wzorzec N1 (N1-L3), programy N1-L3 etap 1–4.' % K, out, count=1)
for n in order:
    if n in removed:
        if n == oldV: out += '\nPART\n{' + NEW[nV]['text'] + ''.join('\nPART\n{' + NEW[e]['text'] for e in e39)
        elif n == oldB: out += '\nPART\n{' + NEW[nB]['text'] + ''.join('\nPART\n{' + NEW[e]['text'] for e in e43)
        elif n == oldA: out += '\nPART\n{' + NEW[nA]['text'] + '\nPART\n{' + NEW[nC]['text'] + ''.join('\nPART\n{' + NEW[e]['text'] for e in nk)
        continue
    out += '\nPART\n{' + P[n]
open(DST, 'w', encoding='utf-8').write(out)
# --- kontrola: każda referencja do części istnieje
names = set(re.findall(r'\n\tpart = (\S+)', out))
refs = set(re.findall(r'\n\tlink = (\S+)', out)) | set(x for x in re.findall(r'\n\tattN = \w+,(\S+?)_[-\d.]+\|', out) if x != 'Null')
miss = [r for r in refs if r not in names]
print('części:', len(names), 'brakujące referencje:', miss, 'usunięte:', len(removed), 'nowe:', len(NEW))
