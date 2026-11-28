import re, random, sys
V="/mnt/user-data/uploads/Kerbal Space Program/saves/Baikonur/Ships/VAB/"
tks=open(V+"TKS.craft",encoding='utf-8').read()
soy=open(V+"SOJUZ 7K-T-OK RSS BURAN DOCK.craft",encoding='utf-8').read()
random.seed(1987)

def split(s):
    i=s.index('\nPART\n{')
    head=s[:i+1]; body=s[i+1:]
    blocks=re.split(r'\n(?=PART\n\{)',body)
    return head,blocks
def pid(b): return re.search(r'\n\tpart = (\S+)',b).group(1)
def getpos(b): return [float(x) for x in re.search(r'\n\tpos = (.*)',b).group(1).split(',')]
def setfield(b,k,v):
    b2,n=re.subn(r'(\n\t'+k+r' = ).*', lambda m: m.group(1)+v, b, count=1); assert n==1,k; return b2
def fmt(v): return ','.join(repr(round(x,7)) for x in v)

head,blocks=split(tks)
byid={pid(b):b for b in blocks}
order=[pid(b) for b in blocks]
root=order[0]; assert root.startswith('rn.tks_'),root
children={k:re.findall(r'\n\tlink = (\S+)',b) for k,b in byid.items()}
TDP='t.dp_4293943912'; DEC='rn.protonk.stg3.decoupler.tks_4293943504'
assert DEC in children[TDP]
def sub(n):
    out=[n]
    for c in children[n]: out+=sub(c)
    return out
lower=set(sub(DEC))                    # Proton + fairings + clamps: stay
upper=[p for p in order if p not in lower]   # TKS incl. its t.dp: shift up
assert TDP in upper and root in upper

cx,_,cz=getpos(byid[TDP])
y_tdp_old=getpos(byid[TDP])[1]
S=0.8                                   # t_dp: scale 0.8 * rescale 1
TDP_TOP=0.11403*S; TDP_BOT=0.18931*S    # 0.0912, 0.1514
F=0.1*0.6                               # mirdockingmodule1: scale 0.1 * rescaleFactor 0.6
DC_BOT=(1.5*F,-11*F,-0.4*F); DC_TOP=(1.5*F,29*F,-0.4*F)
PANEL_DROP=1.32064                      # jak w SOJUZ 7K-T-OK RSS BURAN DOCK: panel 1,32 m pod węzłem, port licem równo z węzłem
PORT_DZ=-0.0345643                      # przesunięcie portu względem panelu (z craftu użytkownika)
PORT_FACE=1.312                         # dockingNode portu Burana: 1,312 m od początku części (mu ×0.64)

# adapter (od dołu): t.dp adaptera (odwrócony, lico w dół na dekoupler Protona) -> Mir DC -> panel+port Burana (lico w górę)
y_atdp=y_tdp_old                        # dokładnie tam, gdzie był t.dp TKS – ten sam węzeł dekouplera
y_dcbot=y_atdp+TDP_BOT
dc_pos=(cx-DC_BOT[0], y_dcbot-DC_BOT[1], cz-DC_BOT[2])
y_dctop=dc_pos[1]+DC_TOP[1]
panel_pos=(cx, y_dctop-PANEL_DROP, cz)
port_pos=(cx, panel_pos[1], cz+PORT_DZ)
y_face=port_pos[1]+PORT_FACE
y_tdp_new=y_face+TDP_TOP                # t.dp TKS licem na licu portu Burana
DY=y_tdp_new-y_tdp_old
print('adapter: t.dp %.3f  DC bottom %.3f top %.3f  port face %.3f  -> TKS przesunięty o %.3f m'%(y_atdp,y_dcbot,y_dctop,y_face,DY))

def shift(b,dy):
    p=getpos(b); p[1]+=dy; return setfield(b,'pos',fmt(p))
FAIR=[k for k in order if k.startswith('rn.tks.fairing_')]
for k in upper+FAIR: byid[k]=shift(byid[k],DY)     # osłony TKS jadą razem z TKS (wygląd jak w sprawdzonym TKS.craft)

def newid(base): return '%s_%d'%(base,random.randint(4100000000,4290000000))
A_TDP=newid('t.dp'); A_DC=newid('mirdockingmodule1'); A_PAN=newid('Panel1p5'); A_PORT=newid('Buran.DOCKING.PORT')
def pers(b): return setfield(b,'persistentId',str(random.randint(100000000,4000000000)))

# --- t.dp TKS: teraz trzyma się panelu adaptera (Decouple Node w locie), nie dekouplera
b=byid[TDP]
b=b.replace('\n\tlink = '+DEC,'\n\tlink = '+A_PAN)
b=b.replace('attN = top,'+DEC+'_','attN = top,'+A_PAN+'_')
byid[TDP]=b

# --- t.dp adaptera: kopia t.dp TKS na starym miejscu, dziecko Mir DC, rodzic dekouplera
orig=[x for x in split(tks)[1] if pid(x)==TDP][0]
b=orig.replace('part = '+TDP,'part = '+A_TDP)
b=b.replace('attN = bottom,rn.tks_4293945334_','attN = bottom,'+A_DC+'_')
b=pers(b)
byid[A_TDP]=b

# --- Mir DC (mirdockingmodule1): minimalny blok, moduły KSP doda domyślne
def nodestr(p,d,nm,other): return '%s,%s_%s|%s|%s_%s|%s|%s_%s|%s|%s_%s|%s|%s'%(nm,other,*[repr(round(x,7)) for x in p],*d,*[repr(round(x,7)) for x in p],*d)
dc=f"""PART
{{
	part = {A_DC}
	partName = Part
	persistentId = {random.randint(100000000,4000000000)}
	pos = {fmt(dc_pos)}
	attPos = 0,0,0
	attPos0 = 0,0,0
	rot = 0,0,0,1
	attRot = 0,0,0,1
	attRot0 = 0,0,0,1
	mir = 1,1,1
	symMethod = Radial
	autostrutMode = Root
	rigidAttachment = False
	istg = 4
	resPri = 0
	dstg = 1
	sidx = -1
	sqor = -1
	sepI = 0
	attm = 0
	sameVesselCollision = False
	modCost = 0
	modMass = 0
	modSize = 0,0,0
	link = {A_TDP}
	attN = {nodestr(DC_TOP,(0,F,0),'top',A_PAN)}
	attN = {nodestr(DC_BOT,(0,-F,0),'bottom',A_TDP)}
	EVENTS
	{{
	}}
	ACTIONS
	{{
	}}
	PARTDATA
	{{
	}}
}}"""
byid[A_DC]=dc

# --- panel i port Burana: kopie z craftu użytkownika (sprawdzony układ), nowe pozycje i powiązania
_,sblocks=split(soy)
pan=[x for x in sblocks if pid(x).startswith('Panel1p5')][0]; P0=pid(pan)
prt=[x for x in sblocks if pid(x).startswith('Buran.DOCKING.PORT')][0]; Q0=pid(prt)
b=pan.replace('part = '+P0,'part = '+A_PAN).replace(Q0,A_PORT)
b=re.sub(r'\n\tlink = rn\.r7\.les\.okt\S*','\n\tlink = '+A_DC,b)
b=re.sub(r'attN = back,rn\.r7\.les\.okt\S+','attN = back,'+TDP+'_0|0.0222333334|0_0|1|0_0|0.0222333334|0_0|1|0',b)
b=re.sub(r'attN = front,restock-drone-core\S+','attN = front,'+A_DC+'_0|-0.0222333334|0_0|-1|0_0|-0.0222333334|0_0|-1|0',b)
b=setfield(b,'pos',fmt(panel_pos)); b=setfield(b,'istg','4'); b=setfield(b,'attPos','0,0,0'); b=setfield(b,'attPos0','0,0,0')
b=pers(b); byid[A_PAN]=b
b=prt.replace('part = '+Q0,'part = '+A_PORT).replace(P0,A_PAN)
b=setfield(b,'pos',fmt(port_pos)); b=setfield(b,'istg','4')
b=pers(b); byid[A_PORT]=b

# --- dekoupler Protona: górny węzeł teraz na t.dp adaptera
b=byid[DEC].replace('attN = top,'+TDP+'_','attN = top,'+A_TDP+'_'); assert b!=byid[DEC]; byid[DEC]=b

# kolejność: korzeń, ..., t.dp TKS, panel, port, DC, t.dp adaptera, dekoupler, ...
new=[]
for k in order:
    new.append(k)
    if k==TDP: new+= [A_PAN,A_PORT,A_DC,A_TDP]
name="TKS + ADAPTER BURAN-SALUT"
h=re.sub(r'^ship = .*','ship = '+name,head,count=1)
h=re.sub(r'\ndescription = .*',lambda m:'\ndescription = Proton-K + TKS jako holownik (jak FSM z Kwantem-1). Adapter: t.dp (męski, do Saluta) – moduł dokujący Mir SO – port APAS-89 Burana. Po zadokowaniu: t.dp TKS → Decouple Node.',h,count=1)
h=re.sub(r'\nsize = (\S+),(\S+),(\S+)',lambda m:'\nsize = %s,%s,%s'%(m.group(1),repr(round(float(m.group(2))+DY,4)),m.group(3)),h,count=1)
h=re.sub(r'\npersistentId = \d+','\npersistentId = %d'%random.randint(100000000,4000000000),h,count=1)
out=h+'\n'.join(byid[k] for k in new)
if not out.endswith('\n'): out+='\n'
open('/tmp/adapter/TKS + ADAPTER BURAN-SALUT.craft','w',encoding='utf-8').write(out)
print('parts',len(new),'ids',A_TDP,A_DC,A_PAN,A_PORT)
