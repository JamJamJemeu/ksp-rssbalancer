# Generator Patches/Tantares_Waterfall.cfg – Waterfall dla wszystkich silników i RCS Tantaresa bez ModuleWaterfallFX.
# Wejście: /tmp/wf/targets2.json (z ModuleManager.ConfigCache, bez starych duplikatów), /tmp/wf/meas2.json (pomiar dysz z .mu).
import json,sys
T=[d for d in json.load(open('/tmp/wf/targets2.json')) if not d['hasWF']]
M=json.load(open('/tmp/wf/meas2.json'))
CORE={'waterfall-hypergolic-UDMH-NTO-upper-1':0.65,'waterfall-kerolox-upper-3':0.30,'waterfall-kerolox-lower-RD170-1':0.25,
      'waterfall-kerolox-vernier-1':0.03,'waterfall-hydrolox-upper-1':0.5,'waterfall-rcs-jet-1':0.05,'waterfall-ion-xenon-1':0.5}
LV={'tantares_lv_engine_rd_0110':'waterfall-kerolox-upper-3','HLV_1_Engine_1':'waterfall-kerolox-lower-RD170-1',
    'HLV_2_Engine_1':'waterfall-kerolox-upper-3','castor_aerospike_engine_s0_1':'waterfall-kerolox-upper-3'}
FALLBACK_E={'alnair_v2_engine_s0p5_1':0.10,'sp_engine_s5_45_s0_1':0.05}
def eng_template(d,e):
    props=set(e['props'])
    if 'SolidFuel' in props: return None
    if 'ElectricCharge' in props: return 'waterfall-ion-xenon-1'
    if any('hyrdrogen' in p or 'Hydrogen' in p for p in props): return 'waterfall-hydrolox-upper-1'
    if d['name']=='HLV_2_Engine_1' and e['tr']=='vernierTransform': return 'waterfall-kerolox-vernier-1'
    return LV.get(d['name'],'waterfall-hypergolic-UDMH-NTO-upper-1')
def meas(d,kind,tr):
    v=M.get(d['name']+'|'+kind+'|'+tr)
    if not v or v[1]=='ERR': return None
    vals=[x for x in v[1] if x]
    if not vals: return None
    z=max(x[0] for x in vals); r=max(x[1] for x in vals)
    return z,r
def f(x): return ('%.3f'%x).rstrip('0').rstrip('.') if abs(x)>=0.0005 else '0'
out=[]; rep=[]
out.append('''// RSSBalancer 1.65 – Waterfall dla WSZYSTKICH silników i RCS Tantaresa (Tantares, TantaresLV, TantaresSP), które go nie miały.
// Zastępuje stare efekty cząsteczkowe Tantaresa (cienkie białe „kreski” modeli Tantares/fx/*_fx i dym stockowy) płomieniami
// Waterfall; dźwięki i iskry przy wygaśnięciu (flameout) zostają. Wygenerowane narzędziem tools/tantares_waterfall_gen.py
// z ModuleManager.ConfigCache (23.12.2026) i pomiaru dysz z modeli .mu – ta sama zasada co Sojuz_Waterfall.cfg / Proton_TKS_Waterfall.cfg:
//   scale = promień wylotu dyszy / promień rdzenia szablonu (pierwszy fx-cylinder szablonu) × skala modelu (wszędzie 1,0),
//   position = odległość wylotu przed transformacją ciągu (w jednostkach modelu).
// Szablony: silniki statków (prawdziwe radzieckie silniki statków to N₂O₄ + UDMH) – waterfall-hypergolic-UDMH-NTO-upper-1;
// RD-0110 / RD-120 / aerospike – kerolox-upper-3; RD-171 (stary Zenit) – kerolox-lower-RD170-1, jego verniery – kerolox-vernier-1;
// stare silniki wodorowe Energii – hydrolox-upper-1; silnik Halla – ion-xenon-1; wszystkie RCS – waterfall-rcs-jet-1.
// RCS: wylot dyszy wzdłuż osi +Y transformacji (useZaxis – wzdłuż +Z), szablon rcs-jet-1 dmucha wzdłuż −Y: obrót 0,0,180
// (jak RCS TKS), dla useZaxis −90,0,0 (jak własne pliki Tantaresa dla RD-858 i MAV). Każdy moduł RCS ma własny kontroler.
// Silniki na paliwo stałe (wieże SAS, silniczki LK) zostają ze swoimi efektami – Waterfall nie ma szablonów paliwa stałego.
// Kolejność: :FINAL, alfabetycznie przed TweakScaleCompanion (on dopisuje skalowanie efektów Waterfall).
''')
for d in T:
    mods=[]; fxs=set()
    for i,e in enumerate(d['eng']):
        t=eng_template(d,e)
        if not t: continue
        m=meas(d,'E',e['tr'])
        z,r=(m if m else (0.0,FALLBACK_E.get(d['name'],0.1)))
        if d['name'] in FALLBACK_E: z,r=0.0,FALLBACK_E[d['name']]
        s=r/CORE[t]
        mods.append(('E',i,e,t,z,s,r)); 
        if e['fx']: fxs.add(e['fx'])
    for i,x in enumerate(d['rcs']):
        m=meas(d,'R',x['tr'])
        z,r=(m if m else (0.0,0.03))
        r=min(r,0.06)
        s=r/CORE['waterfall-rcs-jet-1']
        mods.append(('R',i,x,'waterfall-rcs-jet-1',z,s,r))
        if x['fx']: fxs.add(x['fx'])
    if not mods: rep.append((d['name'],'pominięty (paliwo stałe)')); continue
    # wszystkie grupy z cząsteczkami (running, running_power, running_rcs…) poza iskrami wygaśnięcia / zapłonu
    fxs|={g for g,items in d['effects'] if g not in ('flameout','engage','disengage') and any(i[0] in ('MODEL_MULTI_PARTICLE','PREFAB_PARTICLE') for i in items)}
    L=['','// '+d['title']+'  ('+d['url']+')','@PART['+d['name']+']:NEEDS[Waterfall]:FINAL','{']
    for fx in sorted(fxs):
        L+=['\t@EFFECTS','\t{','\t\t@%s'%fx,'\t\t{','\t\t\t!MODEL_MULTI_PARTICLE,* {}','\t\t\t!PREFAB_PARTICLE,* {}','\t\t}','\t}']
    multiE=sum(1 for m in mods if m[0]=='E')>1
    for kind,i,x,t,z,s,r in mods:
        L+=['\tMODULE','\t{','\t\tname = ModuleWaterfallFX','\t\tmoduleID = rssb%s%d'%(kind,i)]
        if kind=='E' and x['id']: L+=['\t\tengineID = '+x['id']]
        L+=['\t\tCONTROLLER','\t\t{','\t\t\tname = atmosphereDepth','\t\t\tlinkedTo = atmosphere_density','\t\t}']
        if kind=='E':
            L+=['\t\tCONTROLLER','\t\t{','\t\t\tname = throttle','\t\t\tlinkedTo = throttle']
            if x['id']: L+=['\t\t\tengineID = '+x['id']]
            L+=['\t\t\tresponseRateUp = 0.1','\t\t\tresponseRateDown = 0.2','\t\t}']
        else:
            L+=['\t\tCONTROLLER','\t\t{','\t\t\tname = rcs','\t\t\tlinkedTo = rcs','\t\t\tthrusterTransformName = '+x['tr'],'\t\t\tresponseRateUp = 0.7','\t\t\tresponseRateDown = 0.7','\t\t}']
        L+=['\t\tCONTROLLER','\t\t{','\t\t\tname = random','\t\t\tlinkedTo = random','\t\t\tnoiseType = perlin','\t\t\tscale = 1','\t\t\tminimum = 0','\t\t\tspeed = %d'%(5 if kind=='E' else 12),'\t\t\tseed = %d'%(7+i),'\t\t}']
        rot='0,0,0' if kind=='E' else ('-90,0,0' if x.get('z')=='true' else '0,0,180')
        pos='0,0,%s'%f(z) if kind=='E' else '0,0,0'
        L+=['\t\tTEMPLATE','\t\t{','\t\t\ttemplateName = '+t,'\t\t\toverrideParentTransform = '+x['tr'],'\t\t\tposition = '+pos,'\t\t\trotation = '+rot,'\t\t\tscale = %s,%s,%s'%(f(s),f(s),f(s)),'\t\t}','\t}']
        rep.append((d['name'],'%s %s r=%.3f → %s scale %.3f'%(kind,x['tr'],r,t,s)))
    L+=['}']
    out+=L
open(sys.argv[1],'w',encoding='utf-8').write('\n'.join(out)+'\n')
for r in rep: print(r)
