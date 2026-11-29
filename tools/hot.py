import sys,re,collections
sys.path.insert(0,'.')
from ilcmp import Asm
a=Asm(sys.argv[1]); d=a.all()
calls=collections.defaultdict(set); ext=collections.defaultdict(list)
for k,body in d.items():
    if not body: continue
    for ins in body:
        if ' M:' in ins: calls[k].add(ins.split(' M:',1)[1])
        elif ' MR:' in ins or ' MS:' in ins: ext[k].append(ins.split(' ',1)[1])
        if ins.startswith('73 ') : ext[k].append('new '+ins.split(' ',1)[1])
roots=[k for k in d if re.search(r'::(Update|FixedUpdate|LateUpdate|OnGUI)\(\)$',k)]
EXP=re.compile(r'FindModulesImplementing|GetComponent|new MR:GUIStyle|Regex|ConfigNode.Load|File\.|Directory\.|allCameras|RaycastAll|GetConfigNodes|Linq|Enumerable|GetModules|FindModelTransform|Texture2D\.\.ctor|new MR:Texture2D|ToList|ToArray|Concat/|Format/')
for r in sorted(roots):
    seen=set(); stack=[(r,0)]; hits=collections.Counter()
    while stack:
        m,dep=stack.pop()
        if m in seen or dep>6: continue
        seen.add(m)
        for e in ext.get(m,[]):
            if EXP.search(e): hits[(m.split('::')[1].split('(')[0], re.sub(r'/\d+$','',e))]+=1
        for c in calls.get(m,()): stack.append((c,dep+1))
    print('##',r,len(seen),'metod')
    for (mm,e),n in sorted(hits.items()):
        print('   %-28s %s x%d'%(mm,e,n))
