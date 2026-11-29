# Wypiekanie grafiki pulpitów КУРС i ПУМ z CSS i tekstur panelu AP-28 (skórka An-28) w Chrome.
# Wyjście: out/*.png (tła okien, sprite'y, atlas liter) + out/glyphs.cfg (metryki liter).
import json, os, sys, asyncio
from playwright.async_api import async_playwright

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'out')
os.makedirs(OUT, exist_ok=True)
CSS = open(os.path.join(HERE, 'ap.css'), encoding='utf-8').read()
G = json.load(open(os.path.join(HERE, 'glyphs.json'), encoding='utf-8'))
PREVIEW = '--preview' in sys.argv

def ru(text, gap=1.0):
    out = []
    for ch in text:
        g = G.get(ch)
        if g:
            out.append('<svg class="sv-g" viewBox="0 -800 %d 1000" style="width:%.3fem;margin-right:%.1fpx"><path d="%s"/></svg>' % (g[0], g[0] / 1000, gap, g[1]))
        elif ch == ' ':
            out.append('<span style="display:inline-block;width:.32em"></span>')
        else:
            out.append('<span style="font-family:DejaVu Sans;font-weight:bold">%s</span>' % ch)
    return ''.join(out)

def T(x, y, w, text, size=11, align='center', col='#e6e3d6', gap=1.0):
    # tekst wycentrowany w poziomie w pasie [x, x+w], y = środek linii
    return ('<div class="an-t" style="left:%dpx;top:%dpx;width:%dpx;font-size:%dpx;text-align:%s;color:%s;height:%dpx;line-height:%dpx">%s</div>'
            % (x, y - size // 2 - 1, w, size, align, col, size + 2, size + 2, ru(text, gap)))

def panel(x, y, w, h, title=None, center=False, wear='side'):
    s = '<div class="an-blk an-sidepl wear-%s" style="position:absolute;left:%dpx;top:%dpx;width:%dpx;height:%dpx;padding:0;flex:none"></div>' % (wear, x, y, w, h)
    pts = [(x + 5, y + 5), (x + w - 18, y + 5), (x + 5, y + h - 18), (x + w - 18, y + h - 18)] if h >= 100 else [(x + 5, y + h // 2 - 6), (x + w - 18, y + h // 2 - 6)]
    for sx, sy in pts:
        s += '<div class="sv-screw" style="left:%dpx;top:%dpx"></div>' % (sx, sy)
    if title:
        s += T(x + (0 if center else 30), y + 17, w if center else w - 60, title, 12, 'center' if center else 'left', gap=2.2)
    return s

def frame(x, y, w, h):     # ramka jak licznik/ekran (sv-ctr)
    return '<div class="sv-ctr" style="position:absolute;margin:0;left:%dpx;top:%dpx;width:%dpx;height:%dpx;padding:0"></div>' % (x, y, w, h)

def hsep(x0, x1, y):
    return '<div class="an-hsep" style="left:%dpx;right:auto;width:%dpx;top:%dpx"></div>' % (x0, x1 - x0, y)

def vsep(x, y0, y1):
    return '<div class="an-sep" style="left:%dpx;top:%dpx;height:%dpx"></div>' % (x, y0, y1 - y0)

def knob_marks(cx, cy, r, pos, caption):
    import math
    n = len(pos); span = 70 if n <= 2 else 100; s = ''
    for i, p in enumerate(pos):
        a = math.radians(-span / 2 + span * i / max(1, n - 1)); dx, dy = math.sin(a), -math.cos(a)
        x1, y1 = cx + dx * (r + 4), cy + dy * (r + 4)
        s += '<div style="position:absolute;left:%.1fpx;top:%.1fpx;width:2px;height:7px;background:#e6e3d6;opacity:.9;transform-origin:1px 7px;transform:rotate(%.1fdeg)"></div>' % (x1 - 1, y1 - 7, math.degrees(a))
        s += T(int(cx + dx * (r + 22) - 30), int(cy + dy * (r + 22)), 60, p, 11)
    if caption: s += T(int(cx - 90), int(cy + r + 16), 180, caption, 9, gap=1.6)
    return s

def lv_labels(cx, cy, up, down, caption=None):
    s = T(int(cx - 60), int(cy - 45), 120, up, 9, gap=1.4) + T(int(cx - 60), int(cy + 45), 120, down, 9, gap=1.4)
    if caption: s += T(int(cx - 60), int(cy + 50), 120, caption, 10, gap=1.6)
    return s

def page(w, h, body, transparent=False):
    bg = 'transparent' if transparent else '#000'
    return ('<!doctype html><html><head><meta charset="utf-8"><style>%s\n'
            'html,body{margin:0;padding:0;background:%s}'
            '.win{position:relative;width:%dpx;height:%dpx;overflow:hidden;color:#d9d5c2;word-spacing:.3em}'
            '.an-sidepl.wear-side::before{background-image:url(file:///tmp/aptex/AP_TEX_AN_side.png)}'
            '.an-sidepl.wear-low::before{background-image:url(file:///tmp/aptex/AP_TEX_AN_low.png)}'
            '.an-sidepl.wear-top::before{background-image:url(file:///tmp/aptex/AP_TEX_AN_top.png)}'
            '.an-sidepl::before{content:"";position:absolute;left:0;top:0;right:0;bottom:0;border-radius:inherit;pointer-events:none;background:0 0/100%% 100%% no-repeat}'
            '.an-sep{border-left:1px dashed rgba(236,235,228,.5)}'
            '</style></head><body><div class="win" id="win">%s</div></body></html>' % (CSS, bg, w, h, body))

def body_bg(w, h):
    return '<div class="sv-body" style="position:absolute;left:0;top:0;width:%dpx;height:%dpx;padding:0;border-radius:5px"></div>' % (w, h)

# ------------------------------------------------------------------ okno КУРС (700 x 466) – współrzędne jak w DockingScreen.cs
def dock(dyn=False):
    b = body_bg(700, 466)
    b += panel(10, 10, 330, 368, 'ТВ · ВСК', True)
    b += frame(31, 38, 288, 216)
    b += hsep(24, 326, 260)
    b += knob_marks(120, 318, 16, ['60°', '20°', '6°'], 'ПОЛЕ ЗРЕНИЯ')
    b += lv_labels(250, 318, 'ТВ ВКЛ', 'ОТКЛ')
    b += panel(350, 10, 340, 176, 'КУРС')
    for i, n in enumerate(['ЦЕЛЬ', 'ПРИЧАЛ', 'КАСАНИЕ', 'СЦЕПКА']):
        b += T(392 + i * 85 - 50, 84, 100, n, 9, gap=1.4)
    b += panel(350, 196, 340, 182, 'СМЕЩ. · РАССОГЛ.')
    b += hsep(364, 676, 290)
    b += panel(10, 388, 680, 68, None, wear='low')
    b += frame(32, 400, 224, 44)
    b += '<div class="sv-status" style="position:absolute;margin:0;left:272px;top:400px;width:396px;height:44px;min-height:0;padding:0"></div>'
    return b

# ------------------------------------------------------------------ okno ПУМ (700 x 536) – współrzędne jak w ArmPanel.cs (2 położenia, 4 przeguby)
def arm(dyn=False):
    b = body_bg(700, 574)
    b += panel(10, 10, 680, 140, None, wear='low')
    top, bot, cy = 20, 142, 90
    b += T(20, top + 7, 160, 'ПОЛОЖЕНИЕ', 11, gap=2)
    x0 = 180; b += vsep(x0, top, bot)
    b += T(x0, top + 7, 90, 'СТОП', 11, gap=2)
    x0 += 90; b += vsep(x0, top, bot)
    b += T(x0, top + 7, 200, 'СХВАТ', 11, gap=2)
    b += lv_labels(x0 + 36, cy, 'ВЗВЕД.', 'СНЯТ')
    b += T(x0 + 100 - 50, 100, 100, 'ЗАХВАТ', 9, gap=1.4)
    b += T(x0 + 160 - 50, 118, 100, 'РАСЦЕП', 9, gap=1.4)
    x0 += 200; b += vsep(x0, top, bot)
    b += T(x0, top + 7, 90, 'ШАРНИР', 11, gap=2)
    b += lv_labels(x0 + 45, cy, 'СВОБОД.', 'ЖЁСТКО')
    x0 += 90; b += vsep(x0, top, bot)
    zw = 680 - (x0 - 10) - 6
    b += T(x0, top + 7, zw, 'ЗАМКИ', 11, gap=2)
    b += lv_labels(int(x0 + zw * 0.35), cy, 'ВКЛ', 'ОТКЛ')
    GY, gh = 160, 330
    b += panel(10, GY, 330, gh, 'КАМЕРА СХВАТА', True)
    b += frame(31, GY + 30, 288, 186)
    ky = GY + 30 + 186 + 52
    b += knob_marks(120, ky, 16, ['60°', '25°'], 'ПОЛЕ ЗРЕНИЯ')
    b += lv_labels(250, ky, 'ТВ ВКЛ', 'ОТКЛ')
    b += panel(350, GY, 340, gh, 'ЗВЕНЬЯ · УГОЛ / ЗАДАН.', True)
    sy = GY + gh - 58
    b += hsep(364, 676, sy - 56)
    b += knob_marks(520, sy, 16, ['2', '10', '30'], 'СКОРОСТЬ ПРИВОДОВ, °/С')
    py = GY + gh + 10
    b += panel(10, py, 680, 64, None, wear='low')
    b += '<div class="sv-status" style="position:absolute;margin:0;left:32px;top:%dpx;width:636px;height:44px;min-height:0;padding:0"></div>' % (py + 10)
    return b

# ------------------------------------------------------------------ sprite'y
def lamp(col, on, d=30):
    pad = 16
    return (d + 2 * pad, d + 2 * pad,
            '<div class="an-lamp an-%s" %s style="left:%dpx;top:%dpx;width:%dpx;height:%dpx;border-width:2px"></div>' % (col, 'activated="true"' if on else '', pad, pad, d, d))

def rbtn(d=36, red=False):
    pad = 8
    extra = 'background:radial-gradient(circle at 38% 32%,#b03a28 0%,#6a1408 55%,#2a0602 100%);' if red else ''
    return (d + 2 * pad, d + 2 * pad,
            '<div class="an-rbtn" style="left:%dpx;top:%dpx;width:%dpx;height:%dpx;border-width:3px;%s"></div>'
            '<style>.an-rbtn::after{width:12px;height:12px;margin:-6px 0 0 -6px}</style>' % (pad, pad, d, d, extra))

def lever(pos):
    return (30, 72, '<div class="an-lv" data-pos="%s" style="left:0;top:1px"><div class="an-lvbase"></div><div class="an-bat"></div></div>' % pos)

def knob(size=60):
    return (size, size, '<div class="kn-img kn-base" style="left:0;top:0;width:%dpx;height:%dpx;background-size:%dpx %dpx"></div>' % (size, size, size, size))

def knobspec(size=60):
    return (size, size, '<div class="kn-img kn-spec" style="left:0;top:0;width:%dpx;height:%dpx;background-size:%dpx %dpx"></div>' % (size, size, size, size))

def ann(text, kind, on, w=62, h=16):
    pad = 8
    cls = {'red': '', 'amb': ' sv-amb', 'grn': ' sv-grn'}[kind]
    return (w + 2 * pad, h + 2 * pad,
            '<div class="sv-ann%s" %s style="position:absolute;left:%dpx;top:%dpx;width:%dpx;height:%dpx;min-width:0;padding:0;font-size:8px;cursor:default">%s</div>'
            % (cls, 'activated="true"' if on else '', pad, pad, w, h, ru(text, 0.6)))

def cell(ch, w, h, size):
    return (w, h, '<div class="sv-cell" style="position:absolute;left:0;top:0;margin:0;width:%dpx;height:%dpx;font-size:%dpx;line-height:%dpx;color:#ece7d2">%s</div>' % (w, h, size, h, ru(ch, 0)))

def status_over(w=64, h=44):
    return (w, h, '<div style="position:absolute;left:0;top:0;width:%dpx;height:%dpx;background:repeating-linear-gradient(0deg,rgba(0,0,0,.26) 0,rgba(0,0,0,.26) 1px,rgba(0,0,0,0) 1px,rgba(0,0,0,0) 3px)"></div>' % (w, h))

SPR = {}
for c in ['amber', 'green']:
    for on in (0, 1):
        SPR['lamp_%s_%d' % (c, on)] = lamp(c, on)
SPR['rbtn'] = rbtn(); SPR['rbtn_red'] = rbtn(red=True)
SPR['lever_up'] = lever('up'); SPR['lever_down'] = lever('down')
SPR['knob'] = knob(); SPR['knob_spec'] = knobspec()
for txt, kind in [('СКОРОСТЬ', 'red'), ('РАССОГЛ.', 'red')]:
    for on in (0, 1):
        SPR['ann_%s_%d' % (txt.replace('.', ''), on)] = ann(txt, kind, on)
for ch in '0123456789+-.':
    nm = {'+': 'plus', '-': 'minus', '.': 'dot'}.get(ch, ch)
    SPR['cell14_%s' % nm] = cell(ch, 7 if ch == '.' else 14, 26, 19)
    SPR['cell11_%s' % nm] = cell(ch, 5 if ch == '.' else 11, 20, 15)
SPR['status_lines'] = status_over()
def glass(w, h, hi=.17, mid=.05, inset=7, curve=False):
    s = ('<div style="position:absolute;left:0;top:0;width:%dpx;height:%dpx;border-radius:3px;'
         'background:linear-gradient(118deg,rgba(255,255,255,%.2f) 0%%,rgba(255,255,255,%.2f) 38%%,rgba(255,255,255,0) 39%%);'
         'box-shadow:inset 0 0 %dpx #000"></div>' % (w, h, hi, mid, inset))
    if curve:   # wypukła szyba kineskopu: miękki odblask u góry i ciemniejsze rogi
        s += ('<div style="position:absolute;left:0;top:0;width:%dpx;height:%dpx;border-radius:3px;'
              'background:radial-gradient(ellipse 70%% 45%% at 38%% 12%%,rgba(255,255,255,.10) 0%%,rgba(255,255,255,0) 100%%),'
              'radial-gradient(ellipse at 50%% 50%%,rgba(0,0,0,0) 62%%,rgba(0,0,0,.45) 100%%)"></div>' % (w, h))
    return (w, h, s)
SPR['glass_ctr'] = glass(96, 40)
SPR['glass_tv'] = glass(282, 210, .12, .04, 14, True)
SPR['glass_tv2'] = glass(282, 180, .12, .04, 14, True)
SPR['glass_plot'] = glass(218, 38, .10, .03, 8)
SPR['glass_st1'] = glass(396, 44, .10, .03, 10)
SPR['glass_st2'] = glass(636, 44, .10, .03, 10)


GLYPH_EXTRA = "φψγωДЁ'’abcdefghijklmnopqrstuvwxyząćęłńóśźżĄĆĘŁŃÓŚŹŻ…—–()%"

async def main():
    async with async_playwright() as p:
        br = await p.chromium.launch(executable_path='/usr/bin/google-chrome', args=['--allow-file-access-from-files'])
        pg = await br.new_page(device_scale_factor=2)
        async def shot(name, w, h, body, transparent=True, scale=2):
            await pg.set_viewport_size({'width': w, 'height': h})
            path = os.path.join(HERE, 'tmp.html'); open(path, 'w', encoding='utf-8').write(page(w, h, body, transparent))
            await pg.goto('file://' + path); await pg.wait_for_timeout(150)
            await pg.locator('#win').screenshot(path=os.path.join(OUT, name + '.png'), omit_background=transparent)
        await shot('bg_dock', 700, 466, dock(), transparent=True)
        await shot('bg_arm', 700, 574, arm(), transparent=True)
        for k, (w, h, b) in SPR.items():
            await shot(k, w, h, b, transparent=True)
        # atlas liter: wektorowe litery AP-28 + brakujące znaki z DejaVu Sans Bold
        E = 32
        chars = ''.join(sorted(G.keys())) + ' ' + ''.join(c for c in GLYPH_EXTRA if c not in G)
        html = ['<div id="win" style="position:relative;width:1024px;height:%dpx">' % (E * 1.25 * ((len(chars) * E * 0.9) // 1024 + 2))]
        x, y, met = 2, 0, []
        for ch in chars:
            g = G.get(ch)
            adv = (g[0] / 1000 * E) if g else None
            if g:
                svg = '<svg viewBox="0 -800 %d 1000" style="position:absolute;left:%.1fpx;top:%dpx;width:%.2fpx;height:%dpx;fill:#fff"><path d="%s"/></svg>' % (g[0], x, y, adv, E, g[1])
                html.append(svg)
            else:
                html.append('<canvas data-ch="%s" style="position:absolute;left:%.1fpx;top:%dpx" width="%d" height="%d"></canvas>' % (ch.replace('"', '&quot;'), x, y, E * 2, E * 2))
                adv = E * 0.62
            met.append([ch, x, y, adv])
            x += (adv if g else E * 1.0) + 4
            if x > 1024 - E * 1.2: x = 2; y += int(E * 1.25)
        html.append('</div>')
        H = y + int(E * 1.25) + 4
        path = os.path.join(HERE, 'tmp.html')
        open(path, 'w', encoding='utf-8').write('<!doctype html><html><head><meta charset="utf-8"><style>html,body{margin:0;background:transparent}</style></head><body>%s</body></html>' % ''.join(html).replace('height:%dpx' % (E * 1.25 * ((len(chars) * E * 0.9) // 1024 + 2)), 'height:%dpx' % H, 1))
        await pg.set_viewport_size({'width': 1024, 'height': H})
        await pg.goto('file://' + path)
        widths = await pg.evaluate('''(E) => { const out = {}; document.querySelectorAll('canvas').forEach(c => { const ctx = c.getContext('2d');
            ctx.font = 'bold ' + (('φψγω'.includes(c.dataset.ch)) ? E*0.98 : E*0.72) + 'px DejaVu Sans'; ctx.fillStyle = '#fff'; ctx.textBaseline = 'alphabetic';
            const ch = c.dataset.ch; ctx.fillText(ch, 0, E*0.8); out[ch] = ctx.measureText(ch).width; }); return out; }''', E)
        await pg.wait_for_timeout(100)
        await pg.locator('#win').screenshot(path=os.path.join(OUT, 'glyphs.png'), omit_background=True)
        with open(os.path.join(OUT, 'glyphs.cfg'), 'w', encoding='utf-8') as f:
            f.write('// Atlas liter pulpitów (litery wektorowe z panelu AP-28, brakujące z DejaVu Sans Bold). em = %d px, skala tekstury 2x\n' % E)
            f.write('RSSB_GLYPHS\n{\n\tem = %d\n\tscale = 2\n' % E)
            for ch, gx, gy, adv in met:
                if ch in widths: adv = widths[ch]
                code = ord(ch)
                f.write('\tg = %d, %.1f, %d, %.2f\n' % (code, gx, gy, adv))
            f.write('}\n')
        await br.close()

asyncio.run(main())
print('ok', len(SPR))
