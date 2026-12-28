# Rama silników Bloku A N1 z modelu Tantaresa (libra_lv_engine_s7p5_1.mu) BEZ 30 dysz – pod 30 × NK-15 z RN.
# Model Tantaresa NIE trafia do repo: narzędzie robi kopię z instalacji użytkownika (trójkąty dysz zdegenerowane,
# te same bajty) i część GameData/RSSBalancer/Modele/n1_tantares_rama.cfg z węzłami e1..e30 w osiach dawnych dysz.
import sys, struct, numpy as np
sys.path.insert(0, sys.path[0] + '/..'); import mu_drzewo as mut
SRC, DSTMU, DSTCFG = sys.argv[1], sys.argv[2], sys.argv[3]
data = bytearray(open(SRC, 'rb').read())
tri_recs = []; texnames = []
orig_mesh = mut.mesh
def mesh_rec(r):
    t = r.i(); assert t == 13
    nv = r.i(); sub = r.i(); V = None; T = []
    while True:
        t = r.i()
        if t == 22: break
        if t == 14: V = np.array(r.f(3 * nv)).reshape(-1, 3)
        elif t in (15, 16): r.o += 8 * nv
        elif t == 17: r.o += 12 * nv
        elif t == 18: r.o += 16 * nv
        elif t == 19:
            n = r.i(); tri_recs.append((r.o, n)); T.append(np.array(struct.unpack_from('<%di' % n, r.d, r.o)).reshape(-1, 3)); r.o += 4 * n
        elif t == 20: r.o += nv * 32
        elif t == 21: r.o += nv * 16
        else: raise Exception('mesh %d' % t)
    return V, (np.vstack(T) if T else None)
mut.mesh = mesh_rec
r = mut.R(bytes(data)); r.i(); ver = r.i(); r.s(); root = mut.obj(r, None, ver)
root.pos = np.zeros(3); root.rot = np.array([0, 0, 0, 1.]); root.scl = np.ones(3)
m2 = [n for n in mut.walk(root) if n.meshes and n.name == 'mesh2'][0]
V, T = m2.meshes[0]; W = np.array([mut.world(m2, v) for v in V])
tts = [n for n in mut.walk(root) if n.name == 'thrustTransform']
TP = np.array([mut.world(n, np.zeros(3)) for n in tts])
d = np.min(np.hypot(W[:, 0][:, None] - TP[:, 0][None, :], W[:, 2][:, None] - TP[:, 2][None, :]), axis=1)
noz = (W[:, 1] < -0.6) & (d < 1.25)
kill = noz[T].all(1)
assert len(tri_recs) >= 1
off, n = tri_recs[0]; assert n == T.size, (n, T.size)    # jedna lista trójkątów mesh2
for i in np.nonzero(kill)[0]:
    a = int(T[i, 0]); struct.pack_into('<3i', data, off + 12 * i, a, a, a)
open(DSTMU, 'wb').write(bytes(data))
print('usunięto trójkątów dysz:', int(kill.sum()), 'z', len(T))
# węzły: osie dawnych dysz, y = 0.6: góra NK-15 (TweakScale 1.38) przy płycie ramy, wylot ~1 m pod dolnym pierścieniem (y -0.8), jak dysze prawdziwego Bloku A
ang = np.degrees(np.arctan2(TP[:, 0], TP[:, 2]))
order = np.lexsort((ang, np.hypot(TP[:, 0], TP[:, 2]).round(2)))
nodes = ['\tnode_stack_top = 0.0, 1.75, 0.0, 0.0, 1.0, 0.0, 4']
for k, i in enumerate(order):
    nodes.append('\tnode_stack_e%d = %.5f, 0.6, %.5f, 0.0, -1.0, 0.0, 2' % (k + 1, TP[i, 0], TP[i, 2]))
cfg = '''// RSSBalancer 1.76 – rama silników Bloku A N1 (model Tantaresa „Libra Size 7.5 Rocket Engine Cluster” bez dysz) pod 30 × NK-15 z RN.
// Wygenerowane: tools/craft/n1_tantares_rama.py z modelu z instalacji TantaresLV (model nie jest w repo RSSBalancera).
PART:NEEDS[TantaresLV]
{
	name = rssb_n1_tantares_rama
	module = Part
	author = JamJamJemeu (model: Tantares, Beale)
	MODEL
	{
		model = RSSBalancer/Modele/n1_tantares_rama
%s
	}
	rescaleFactor = 1
%s
	TechRequired = heavyRocketry
	entryCost = 0
	cost = 2000
	category = Structural
	subcategory = 0
	title = N1 – rama silników Bloku A (Tantares + 30 × NK-15)
	manufacturer = RSSBalancer
	description = Dół Bloku A z modelu Tantaresa bez jego 30 dysz. Na węzłach e1–e30 (6 środkowych, 24 po obwodzie) stawiaj silniki NK-15 z RN (TweakScale 5.175, jak w craftcie N1-L3 Tantares).
	attachRules = 1,0,1,1,0
	mass = 4
	dragModelType = default
	maximum_drag = 0.2
	minimum_drag = 0.2
	angularDrag = 2
	crashTolerance = 12
	breakingForce = 2000
	breakingTorque = 2000
	maxTemp = 3500
	bulkheadProfiles = size5
	tags = n1 blok a nk-15 tantares libra rama
	MODULE
	{
		name = TweakScale
		type = stack
		defaultScale = 5
	}
}
''' % ('\n'.join('\t\ttexture = %s, TantaresLV/parts/ANY_FUEL_TANK/N1/%s' % (t, t) for t in ['texture_libra_lv_general_2', 'texture_libra_lv_general_2_NRM']), '\n'.join(nodes))
open(DSTCFG, 'w', encoding='utf-8').write(cfg)
for k, i in enumerate(order): print('e%d' % (k + 1), TP[i, [0, 2]].round(3), 'r %.2f kąt %.0f' % (np.hypot(TP[i, 0], TP[i, 2]), ang[i]))
