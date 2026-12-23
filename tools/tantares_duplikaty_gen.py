# Generator Patches/Tantares_Duplikaty.cfg – usuwa stare kopie części Tantaresa (foldery WIELKIMI LITERAMI po starej wersji moda),
# które definiują te same nazwy co nowe foldery. KSP bierze pierwszą kopię = starą (np. RCS Sojuza na MonoPropellant).
# Usuwane tylko kopie, których węzły (node_*) są identyczne z nową – zapisane statki nie przesuwają się.
import pickle,json,collections,sys
parts,tan=pickle.load(open('/tmp/tan/parts2.pkl','rb'))
old=set(json.load(open('/tmp/wf/old_dups.json')))
by=collections.defaultdict(list)
for u,n in parts: by[dict(n['values'])['name']].append((u,n))
def nodes(n): return sorted((k,tuple(round(float(x),3) for x in v.split(',')[:6])) for k,v in n['values'] if k.startswith('node_'))
out=['''// RSSBalancer 1.65 – stare duplikaty części Tantaresa.
// W GameData/Tantares zostały foldery ze starej wersji moda (WIELKIE LITERY, np. parts/ANY/SOYUZ_RCS), które definiują te same
// części co nowe foldery (np. parts/any_rcs/soyuz). KSP ładuje obie kopie i używa pierwszej, czyli STAREJ – stąd m.in. RCS Sojuza
// (silniczki MOE/DPO) na MonoPropellant, które na statku z paliwem LF/Ox w ogóle nie działają, i stare efekty/modele.
// Patch usuwa stare kopie rozpoznane po ścieżce modelu w starym folderze; pliki moda zostają nietknięte (wystarczy usunąć ten plik,
// żeby wrócić). Zostawione są 4 części, których stara wersja ma inne węzły od nowej (porty SSVP 0,625 m, zbiorniki Rotanev) –
// podmiana przesunęłaby je na zapisanych statkach. Wygenerowane: tools/tantares_duplikaty_gen.py.
''']
kept=[];n_del=0
for u,n in parts:
    if u not in old: continue
    d=dict(n['values']); nm=d['name']
    new=[n2 for u2,n2 in by[nm] if u2 not in old]
    assert len(new)==1
    if nodes(n)!=nodes(new[0]): kept.append(nm); continue
    ms=[v for m in n['nodes'] if m['name']=='MODEL' for k,v in m['values'] if k=='model']
    p=ms[0].split('/'); i=max(j for j,s in enumerate(p[:-1]) if s.isupper() and any(c.isalpha() for c in s))
    pref='/'.join(p[:i+1])+'/*'
    # nowa kopia nie może pasować do wzorca
    nm2=[v for m in new[0]['nodes'] if m['name']=='MODEL' for k,v in m['values'] if k=='model']
    assert not any(x.startswith(pref[:-1]) for x in nm2), nm
    out.append('!PART[%s]:HAS[@MODEL:HAS[#model[%s]]]:FINAL {}   // %s'%(nm,pref,u)); n_del+=1
open(sys.argv[1],'w',encoding='utf-8').write('\n'.join(out)+'\n')
print('usuwane',n_del,'zostawione',kept)
