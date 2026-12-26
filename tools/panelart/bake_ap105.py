# Wypiekanie grafiki okna АП-105 (autopilot MiG-105) – turkusowy pulpit jak w kabinie MiG-105.11, elementy sterowania
# i liczniki z panelu AP-28 (skórka An-28). Te same pomocnicze funkcje co bake.py (CSS, litery, panele, lampki).
# Wyjście: out/bg_ap105.png, out/ap105_*.png (tarcze przyrządów, ramka АГД, róża ПНП) – skala 2x.
# Współrzędne muszą się zgadzać z Windows/Ap105Panel.cs (stałe na górze klasy).
import math, os, sys, asyncio
HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'bake.py'), encoding='utf-8').read()
exec(src[:src.index('async def main')])          # T, panel, frame, hsep, vsep, knob_marks, lv_labels, page, ru, SPR…
from playwright.async_api import async_playwright

W, H = 760, 802
FONT = "font-family:'DejaVu Sans Condensed','DejaVu Sans';font-weight:bold"
WHITE = '#f2efe6'

# przyrządy: nazwa, środek, promień tarczy (1x) – jak w Ap105Panel.cs
DIALS = [('us', 85, 112, 66), ('ag', 240, 112, 70), ('vd', 395, 112, 66),
         ('var', 85, 300, 60), ('pnp', 240, 300, 70), ('ob', 395, 300, 60)]
PLATES = {'us': 'УС · КМ/Ч', 'ag': 'АГД', 'vd': 'ВД-10 · М', 'var': 'ВАР · М/С', 'pnp': 'ПНП · КУРС', 'ob': 'ОБОРОТЫ · %'}

def mig_body():
    # turkus kabiny MiG-105 (jaśniejszy i bardziej zielony niż An-28), te same tekstury zużycia i farby co AP-28
    return ('<div class="sv-body" style="position:absolute;left:0;top:0;width:%dpx;height:%dpx;padding:0;border-radius:6px;'
            'background:url(file:///tmp/aptex/AP_TEX_wearBody.png) 0 0/100%% 100%% no-repeat,url(file:///tmp/aptex/AP_TEX_paint.png) 0 0/256px 256px repeat,'
            'radial-gradient(ellipse at 50%% 45%%,rgba(0,0,0,0) 55%%,rgba(0,0,0,.26) 100%%),linear-gradient(155deg,#56cdbd 0%%,#43b9aa 48%%,#329f92 100%%)"></div>' % (W, H))

def screw(x, y):
    return '<div class="sv-screw" style="left:%dpx;top:%dpx"></div>' % (x, y)

def plate(cx, cy, text, size=9):
    # czarna tabliczka z białym napisem (jak opisy przyrządów w kabinie MiG)
    w = int(len(text) * size * 0.62 + 18)
    s = ('<div style="position:absolute;left:%dpx;top:%dpx;width:%dpx;height:%dpx;background:#111;border-radius:2px;'
         'box-shadow:0 1px 1px rgba(0,0,0,.6),inset 0 1px 0 rgba(255,255,255,.12)"></div>' % (cx - w // 2, cy - 7, w, 14))
    return s + T(cx - w // 2, cy, w, text, size, gap=1.3)

def case(cx, cy, r):
    # czarna obudowa przyrządu z czterema wkrętami mocującymi (kwadratowa płyta z okrągłym wziernikiem)
    R = r + 5
    s = ('<div style="position:absolute;left:%dpx;top:%dpx;width:%dpx;height:%dpx;border-radius:14px;'
         'background:radial-gradient(circle at 35%% 30%%,#2b2d2f 0%%,#151617 60%%,#0b0c0c 100%%);'
         'box-shadow:0 3px 7px rgba(0,0,0,.6),inset 0 1px 0 rgba(255,255,255,.12)"></div>' % (cx - R - 3, cy - R - 3, 2 * R + 6, 2 * R + 6))
    s += ('<div style="position:absolute;left:%dpx;top:%dpx;width:%dpx;height:%dpx;border-radius:50%%;'
          'background:radial-gradient(circle at 40%% 35%%,#1d1f20 0%%,#070808 100%%);box-shadow:inset 0 2px 5px #000,0 0 0 2px #2c2e30"></div>'
          % (cx - r - 3, cy - r - 3, 2 * r + 6, 2 * r + 6))
    for dx, dy in ((-1, -1), (1, -1), (-1, 1), (1, 1)):
        s += screw(int(cx + dx * (R - 4) - 6), int(cy + dy * (R - 4) - 6))
    return s

def blk(x, y, w, h, title=None, wear='side', top_only=False):
    s = '<div class="an-blk an-sidepl wear-%s" style="position:absolute;left:%dpx;top:%dpx;width:%dpx;height:%dpx;padding:0;flex:none"></div>' % (wear, x, y, w, h)
    pts = [(x + 5, y + h // 2 - 6), (x + w - 18, y + h // 2 - 6)] if h < 100 else [(x + 5, y + 5), (x + w - 18, y + 5)] + ([] if top_only else [(x + 5, y + h - 18), (x + w - 18, y + h - 18)])
    for sx, sy in pts:
        s += screw(sx, sy)
    if title: s += T(x, y + 17, w, title, 12, gap=2.2)
    return s

# ------------------------------------------------------------------ współrzędne sterowania (jak w Ap105Panel.cs)
MODES = ['СТАБ', 'КУРС', 'ВЫС', 'СКОР', 'ВЕРТ']
MODE_X = [510, 560, 610, 660, 710]; MODE_Y = 150
PROGS = ['ВЗЛЁТ', 'КРУГ', 'ЗАХОД', 'ДОМОЙ']; PROG_X = [512, 560, 608, 656]; PROG_Y = 270
BANK_X = [628, 672, 716]
SET_X = [30, 200, 370, 520]; SET_Y = 444
SETS = ['КУРС, °', 'ВЫСОТА, М', 'СКОРОСТЬ, КМ/Ч', 'ВЕРТ., М/С']
LIM_X = [406, 450, 494]; LIM_LAMP = 548; BYP_X = 630; LIM_Y = 706

def ap105():
    b = mig_body()
    for sx, sy in [(6, 6), (W - 19, 6), (6, H - 19), (W - 19, H - 19)]:
        b += screw(sx, sy)
    # pole przyrządów (turkus, jak tablica MiG-105)
    for n, cx, cy, r in DIALS:
        b += case(cx, cy, r)
        b += plate(cx, cy + r + 20, PLATES[n])
    # blok АВТОПИЛОТ
    b += blk(480, 10, 270, 190, 'АВТОПИЛОТ  АП-105', top_only=True)
    b += T(520, 113, 80, 'ВКЛ АП', 9, gap=1.4)
    b += T(610, 96, 80, 'ВКЛЮЧЕН', 9, gap=1.4)
    b += T(670, 96, 80, 'ГОТОВ', 9, gap=1.4)
    b += hsep(494, 736, 124)
    for x, m in zip(MODE_X, MODES):
        b += T(x - 30, MODE_Y + 36, 60, m, 9, gap=1.2)
    # blok ПРОГРАММА
    b += blk(480, 210, 270, 120, 'ПРОГРАММА')
    for x, m in zip(PROG_X, PROGS):
        b += T(x - 24, PROG_Y + 28, 48, m, 8, gap=0.8)
    b += vsep(681, 236, 316)
    b += T(685, PROG_Y + 28, 60, 'ОТКЛ', 9, gap=1.2)
    # blok ОГРАНИЧЕНИЕ КРЕНА
    b += blk(480, 340, 270, 50, None, wear='low')
    b += T(500, 365, 130, 'ОГРАН. КРЕНА', 10, 'left', gap=1.6)
    for x, t in zip(BANK_X, ['10°', '20°', '30°']):
        b += T(x - 20, 376, 40, t, 10)
    # blok ЗАДАТЧИКИ
    b += blk(10, 400, 740, 120, 'ЗАДАТЧИКИ')
    for x, t in zip(SET_X, SETS):
        b += T(x, 432, 140, t, 9, 'left', gap=1.3)
    b += vsep(670, 424, 508)
    b += T(676, 499, 70, 'СИНХР.', 9, gap=1.3)
    # wybór samolotu i lotniska (1.67)
    b += blk(10, 528, 740, 62, None, wear='low')
    b += T(30, 543, 120, 'САМОЛЁТ', 10, 'left', gap=1.8)
    b += '<div class="sv-status" style="position:absolute;margin:0;left:30px;top:552px;width:222px;height:28px;min-height:0;padding:0"></div>'
    b += T(305, 541, 40, 'АВТО', 9, gap=1.2) + T(346, 541, 44, 'ПРОФ.', 9, gap=1.2)
    b += vsep(393, 536, 584)
    b += T(405, 543, 120, 'АЭРОДРОМ', 10, 'left', gap=1.8)
    b += '<div class="sv-status" style="position:absolute;margin:0;left:405px;top:552px;width:252px;height:28px;min-height:0;padding:0"></div>'
    b += T(706, 541, 44, 'БЛИЖ.', 9, gap=1.2)
    # 1.68: ЗАКРЫЛКИ (klapy) i РЕВЕРС (hamowanie śmigłami) – liczby pozycji rysuje okno (z profilu samolotu)
    b += blk(10, 596, 740, 62, None, wear='low')
    b += T(30, 611, 120, 'ЗАКРЫЛКИ', 10, 'left', gap=1.8)
    b += '<div class="sv-status" style="position:absolute;margin:0;left:30px;top:620px;width:150px;height:28px;min-height:0;padding:0"></div>'
    b += T(186, 611, 44, 'УГОЛ', 9, gap=1.2)          # ▼▲ dowolny kąt (1.68.2)
    b += T(232, 611, 40, 'ДВИЖ.', 9, gap=1.2)
    b += T(385, 611, 50, 'АВТО', 9, gap=1.2)
    b += T(438, 611, 56, 'НАСТР.', 9, gap=1.2)
    b += vsep(490, 604, 652)
    b += T(505, 611, 120, 'РЕВЕРС', 10, 'left', gap=1.8)
    b += '<div class="sv-status" style="position:absolute;margin:0;left:505px;top:620px;width:140px;height:28px;min-height:0;padding:0"></div>'
    b += T(652, 611, 56, 'ВКЛ', 9, gap=1.2)
    # 1.70: ОГРАНИЧЕНИЕ СКОРОСТИ – wskaźnik q/V, tryby ВЫКЛ/ИНД/АВТО, lampka przekroczenia, obejście
    b += blk(10, 666, 740, 62, None, wear='low')
    b += T(30, 681, 200, 'ОГРАН. СКОРОСТИ', 10, 'left', gap=1.8)
    b += '<div class="sv-status" style="position:absolute;margin:0;left:30px;top:690px;width:340px;height:28px;min-height:0;padding:0"></div>'
    for x, t in zip(LIM_X, ['ВЫКЛ', 'ИНД.', 'АВТО']):
        b += T(x - 24, 681, 48, t, 9, gap=1.2)
    b += T(LIM_LAMP - 28, 681, 56, 'ПРЕВЫШ.', 9, gap=1.2)
    b += vsep(584, 674, 722)
    b += T(BYP_X - 30, 681, 60, 'ОБХОД', 9, gap=1.2)
    # wyświetlacz
    b += blk(10, 736, 740, 62, None, wear='low')
    b += '<div class="sv-status" style="position:absolute;margin:0;left:30px;top:745px;width:700px;height:44px;min-height:0;padding:0"></div>'
    return b

# ------------------------------------------------------------------ tarcze (SVG)
def tick(cx, cy, r1, r2, a, w, col=WHITE):
    s, c = math.sin(math.radians(a)), -math.cos(math.radians(a))
    return '<line x1="%.2f" y1="%.2f" x2="%.2f" y2="%.2f" stroke="%s" stroke-width="%.2f" stroke-linecap="butt"/>' % (cx + s * r1, cy + c * r1, cx + s * r2, cy + c * r2, col, w)

def num(cx, cy, r, a, t, size, col=WHITE):
    s, c = math.sin(math.radians(a)), -math.cos(math.radians(a))
    return '<text x="%.2f" y="%.2f" font-size="%.1f" fill="%s" text-anchor="middle" dominant-baseline="central" style="%s">%s</text>' % (cx + s * r, cy + c * r, size, col, FONT, t)

def svg(r, inner):
    d = 2 * r
    return (d, d, '<svg width="%d" height="%d" viewBox="0 0 %d %d" style="position:absolute;left:0;top:0">'
                  '<defs><radialGradient id="g" cx="45%%" cy="40%%" r="65%%"><stop offset="0" stop-color="#1e2022"/><stop offset="1" stop-color="#0c0d0e"/></radialGradient></defs>'
                  '<circle cx="%d" cy="%d" r="%d" fill="url(#g)"/>%s</svg>' % (d, d, d, d, r, r, r, inner))

def label(cx, cy, t, size=6.5, col='#cfcbbd'):
    return '<text x="%.1f" y="%.1f" font-size="%.1f" fill="%s" text-anchor="middle" dominant-baseline="central" style="%s">%s</text>' % (cx, cy, size, col, FONT, t)

def face_us(r=66):
    c = r; s = ''
    for v in range(0, 801, 20):
        a = -150 + v / 800 * 300
        major = v % 100 == 0
        s += tick(c, c, r - (9 if major else 5), r - 1.5, a, 1.6 if major else 0.9)
        if major and v > 0: s += num(c, c, r - 18, a, str(v // 100), 11)
    s += label(c, c + 20, 'КМ/Ч ×100') + label(c, c - 22, 'УС-800', 6)
    return svg(r, s)

def face_vd(r=66):
    c = r; s = ''
    for i in range(50):
        a = i * 7.2; major = i % 5 == 0
        s += tick(c, c, r - (9 if major else 5), r - 1.5, a, 1.6 if major else 0.9)
        if major: s += num(c, c, r - 18, a, str(i // 5), 12)
    s += label(c, c - 22, 'ВД-10', 6) + label(c, c + 22, '×100 М')
    return svg(r, s)

def face_var(r=60):
    # 0 na lewo (9 h), wznoszenie w górę – jak radziecki ВАР; skala nieliniowa 0–10 gęsto, 10–30 rzadziej
    c = r; s = ''
    def ang(v):
        k = abs(v); g = (k / 10 * 90) if k <= 10 else 90 + (k - 10) / 20 * 70
        return -90 + (g if v >= 0 else -g)
    for v in [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 15, 20, 25, 30]:
        for sg in (1, -1):
            if v == 0 and sg < 0: continue
            a = ang(sg * v); major = v in (0, 5, 10, 20, 30)
            s += tick(c, c, r - (9 if major else 5), r - 1.5, a, 1.6 if major else 0.9)
            if major: s += num(c, c, r - 18, a, str(v), 10)
    s += label(c + 14, c - 18, 'ВВЕРХ', 6) + label(c + 14, c + 18, 'ВНИЗ', 6) + label(c + 16, c, 'М/С')
    return svg(r, s)

def face_ob(r=60):
    c = r; s = ''
    for v in range(0, 111, 5):
        a = -135 + v / 110 * 270; major = v % 10 == 0
        col = '#e04a2a' if v > 100 else WHITE
        s += tick(c, c, r - (9 if major else 5), r - 1.5, a, 1.6 if major else 0.9, col)
        if major and v % 20 == 0: s += num(c, c, r - 18, a, str(v), 9.5)
    s += label(c, c + 20, '% ТЯГИ') + label(c, c - 20, 'РД-36-35К', 5.5)
    return svg(r, s)

def ag_bezel(r=70):
    # ramka АГД: czarny pierścień z podziałką przechylenia, w środku przezroczyste okno r-12 (horyzont rysuje kod)
    d = 2 * r; c = r; ri = r - 12
    s = ('<svg width="%d" height="%d" viewBox="0 0 %d %d" style="position:absolute;left:0;top:0">'
         '<defs><mask id="m"><rect width="%d" height="%d" fill="#fff"/><circle cx="%d" cy="%d" r="%d" fill="#000"/></mask>'
         '<radialGradient id="g" cx="45%%" cy="40%%" r="65%%"><stop offset="0" stop-color="#25272a"/><stop offset="1" stop-color="#0c0d0e"/></radialGradient></defs>'
         '<circle cx="%d" cy="%d" r="%d" fill="url(#g)" mask="url(#m)"/>' % (d, d, d, d, d, d, c, c, ri, c, c, r))
    for a in [-60, -30, -20, -10, 0, 10, 20, 30, 60]:
        major = a in (-60, -30, 0, 30, 60)
        s += tick(c, c, ri + 1, ri + (9 if major else 6), a, 2 if major else 1.2)
    s += '<polygon points="%.1f,%.1f %.1f,%.1f %.1f,%.1f" fill="%s"/>' % (c, c - ri + 1, c - 4, c - ri - 7, c + 4, c - ri - 7, '#f0a020')
    s += '<circle cx="%d" cy="%d" r="%d" fill="none" stroke="#000" stroke-width="3"/>' % (c, c, ri)
    s += '<path d="M %.1f %.1f A %d %d 0 0 1 %.1f %.1f" fill="none" stroke="rgba(255,255,255,.18)" stroke-width="2"/>' % (c - ri * .7, c - ri * .7, ri, ri, c + ri * .7, c - ri * .7)
    s += '</svg>'
    return (d, d, s)

def pnp_card(r=58):
    d = 2 * r; c = r; s = ('<svg width="%d" height="%d" viewBox="0 0 %d %d" style="position:absolute;left:0;top:0">' % (d, d, d, d))
    s += '<circle cx="%d" cy="%d" r="%d" fill="#141516"/>' % (c, c, r)
    for a in range(0, 360, 5):
        major = a % 30 == 0
        s += tick(c, c, r - (9 if major else (6 if a % 10 == 0 else 4)), r - 1, a, 1.5 if major else 0.8)
        if major:
            t = {0: 'С', 90: 'В', 180: 'Ю', 270: 'З'}.get(a, str(a // 10))
            s += num(c, c, r - 17, a, t, 10 if a % 90 == 0 else 9, '#f0a020' if a % 90 == 0 else WHITE)
    return (d, d, s + '</svg>')

def pnp_over(r=70):
    # stała szyba ПНП: czarny pierścień, kreska kursu u góry, sylwetka samolotu (MiG-105 z góry) w środku
    d = 2 * r; c = r; ri = 59
    s = ('<svg width="%d" height="%d" viewBox="0 0 %d %d" style="position:absolute;left:0;top:0">'
         '<defs><mask id="m"><rect width="%d" height="%d" fill="#fff"/><circle cx="%d" cy="%d" r="%d" fill="#000"/></mask></defs>'
         '<circle cx="%d" cy="%d" r="%d" fill="#0d0e0f" mask="url(#m)"/>' % (d, d, d, d, d, d, c, c, ri, c, c, r))
    for a in range(0, 360, 45):
        s += '<polygon points="%.1f,%.1f %.1f,%.1f %.1f,%.1f" fill="%s"/>' % (
            c + math.sin(math.radians(a)) * (ri - 1), c - math.cos(math.radians(a)) * (ri - 1),
            c + math.sin(math.radians(a - 3)) * (ri + 7), c - math.cos(math.radians(a - 3)) * (ri + 7),
            c + math.sin(math.radians(a + 3)) * (ri + 7), c - math.cos(math.radians(a + 3)) * (ri + 7), '#f0a020' if a == 0 else WHITE)
    # „lapot” z góry: szeroki nos, skrzydła w tyle, statecznik
    s += ('<path d="M %d %d c 5 0 9 6 9 14 l 0 10 l 13 6 l 0 5 l -13 -2 l -2 9 l 5 3 l 0 3 l -12 0 l 0 -3 l 5 -3 l -2 -9 l -13 2 l 0 -5 l 13 -6 l 0 -10 c 0 -8 4 -14 9 -14 z" '
          'fill="none" stroke="#f0a020" stroke-width="1.6" transform="translate(-9,-24)"/>' % (c + 9 - 9, c))
    s += '</svg>'
    return (d, d, s)

SP = {'ap105_us': face_us(), 'ap105_vd': face_vd(), 'ap105_var': face_var(), 'ap105_ob': face_ob(),
      'ap105_agbez': ag_bezel(), 'ap105_card': pnp_card(), 'ap105_pnp': pnp_over()}

async def main():
    async with async_playwright() as p:
        br = await p.chromium.launch(executable_path='/usr/bin/google-chrome', args=['--allow-file-access-from-files'])
        pg = await br.new_page(device_scale_factor=2)
        async def shot(name, w, h, body, transparent=True):
            await pg.set_viewport_size({'width': w, 'height': h})
            path = os.path.join(HERE, 'tmp.html'); open(path, 'w', encoding='utf-8').write(page(w, h, body, transparent))
            await pg.goto('file://' + path); await pg.wait_for_timeout(150)
            await pg.locator('#win').screenshot(path=os.path.join(OUT, name + '.png'), omit_background=transparent)
        await shot('bg_ap105', W, H, ap105())
        for n, (w, h, body) in SP.items():
            await shot(n, w, h, body)
        await br.close()
    print('ok ap105')

asyncio.run(main())
