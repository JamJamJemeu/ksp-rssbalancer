# Metody i pola RSSBalancer.dll, do których nic w DLL się nie odwołuje (kandydaci do usunięcia).
# Użycie: python3 unused.py RSSBalancer.dll
# Pomija metody wywoływane przez Unity/KSP po nazwie (Awake, Update, OnGUI…), konstruktory, metody wirtualne/override
# i akcesory właściwości używanych przez refleksję nie da się wykryć – listę trzeba przejrzeć ręcznie.
import sys, collections
sys.path.insert(0, __import__('os').path.dirname(__file__))
from ilcmp import Asm

MAGIC = {'Awake', 'Start', 'Update', 'FixedUpdate', 'LateUpdate', 'OnGUI', 'OnDestroy', 'OnEnable', 'OnDisable',
         'OnStart', 'OnLoad', 'OnSave', 'OnAwake', 'OnUpdate', 'OnFixedUpdate', 'OnInactive', 'OnActive', 'GetInfo',
         'Main', '.ctor', '.cctor', 'ToString', 'Equals', 'GetHashCode', 'Dispose'}

A = Asm(sys.argv[1])
refs = collections.Counter()
frefs = collections.Counter()
for mi in range(1, len(A.meths) + 1):
    for ins in A.body(mi) or []:
        if ' M:' in ins: refs[ins.split(' M:', 1)[1]] += 1
        if ' F:' in ins and not ins.startswith('7D ') and not ins.startswith('80 '):   # stfld/stsfld to nie odczyt
            frefs[ins.split(' F:', 1)[1]] += 1
for mi in range(1, len(A.meths) + 1):
    m = A.meths[mi - 1]; name = str(m.Name)
    if name in MAGIC or '<' in name: continue
    flags = int(m.Flags) if not hasattr(m.Flags, 'mdVirtual') else (0x40 if m.Flags.mdVirtual else 0)
    if flags & 0x40: continue
    k = A.mkey(mi)
    if refs[k] == 0: print('metoda ' + k)
for fi, f in enumerate(A.md.Field.rows, 1):
    k = A.tname.get(A.fowner.get(fi), '?') + '::' + str(f.Name)
    if '<' in k or 'value__' in k or f.Flags.fdLiteral: continue   # const – kompilator wstawia wartość, brak odwołań to norma
    if frefs[k] == 0: print('pole   ' + k + '  (tylko zapis / nieużywane)')
