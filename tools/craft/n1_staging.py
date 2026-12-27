# 27.12: poprawa stagingu N1-L3 (LOK-2+LK-2) – nowy craft obok starego. Zmienia tylko istg/sqor części
# i stagingEnabled modułu ModuleEngines nóg LK (silniczki lądowania na paliwo stałe nie odpalają przy odrzucie nóg).
import sys, re
src, dst, newname = sys.argv[1], sys.argv[2], sys.argv[3]
plan = [  # (regex nazwy części, nowy stage) – 1.71.3: osobno odrzut i zapłon (V/G, G/D), LOK: silnik po oddzieleniu
    (r'^rn\.NK-15$', 17), (r'^AM\.MLP\.', 16), (r'^rn\.NK-15V$', 15), (r'^rn\.n1\.blocka\.int$', 15),
    (r'^rn\.n1\.les$', 14), (r'^rn\.n1\.shroud\.(bot|top)$', 14),
    (r'^rn\.NK-21$', 13), (r'^rn\.n1\.blockb\.int$', 13),
    (r'^rn\.n1\.blockg\.int$', 12),                                   # orbita: odrzut Bloku V (program, po wejściu na orbitę)
    (r'^rn\.NK-19$', 11),                                              # zapłon Bloku G – odlot do Księżyca
    (r'^rn\.n1\.blockd\.int\.(top|bot)$', 10), (r'^rn\.n1\.lk\.fairing$', 10),   # odrzut Bloku G (osłony LK z nim)
    (r'^rn\.proton\.blockd(\.v)?$', 9),                               # zapłon Bloku D – korekty, hamowanie na orbitę Księżyca
    (r'^Separator\.1p5$', 8),                                          # LOK ↔ LK+D (aktywny zostaje LOK – korzeń statku)
    (r'^rn\.n1\.lk\.dec$', 7), (r'^rn\.lk\.rd85[89]$', 7), (r'^rn\.lk\.rd858\.vernier$', 7),   # LK: odrzut D, zapłon RD-858
    (r'^rn\.lk\.lander\.legs$', 6),                                   # LK: start z Księżyca (nogi zostają)
    (r'^rn\.lok\.tdu$', 5),                                            # LOK: zapłon silnika (spotkanie, powrót)
    (r'^rn\.lok\.dec$', 4), (r'^rn\.lok\.para$', 3), (r'^ok\.hs$', 2),
]
lines = open(src, encoding='utf-8', newline='').read().split('\n')
out = []; depth = 0; cur = None; curStage = None; inMod = None; modDepth = 0; changed = {}; legsEng = 0
for ln in lines:
    t = ln.strip()
    if depth == 0 and t.startswith('ship ='):
        ln = re.sub(r'ship = [^\r]*', 'ship = ' + newname, ln)
    if depth == 1 and t.startswith('part ='):
        cur = t.split('=', 1)[1].strip().rsplit('_', 1)[0].replace('_', '.')
        curStage = next((s for rx, s in plan if re.match(rx, cur)), None)
    if depth == 1 and curStage is not None and (t.startswith('istg =') or t.startswith('sqor =')):
        k = t.split('=')[0].strip()
        ln = re.sub(r'(\s*' + k + r' = )-?\d+', r'\g<1>' + str(curStage), ln)
        changed[cur] = curStage
    if depth == 2 and t.startswith('name =') and cur == 'rn.lk.lander.legs':
        inMod = t.split('=', 1)[1].strip()
    if depth == 2 and inMod == 'ModuleEngines' and cur == 'rn.lk.lander.legs' and t.startswith('stagingEnabled ='):
        ln = ln.replace('True', 'False'); legsEng += 1
    if t == '{': depth += 1
    if t == '}':
        depth -= 1
        if depth == 1: inMod = None
        if depth == 0: cur = None; curStage = None
    out.append(ln)
open(dst, 'w', encoding='utf-8', newline='').write('\n'.join(out))
print('zmienione części:', len(changed), '| nogi LK: ModuleEngines stagingEnabled=False:', legsEng)
for k, v in sorted(changed.items(), key=lambda x: -x[1]): print('  %2d  %s' % (v, k))
