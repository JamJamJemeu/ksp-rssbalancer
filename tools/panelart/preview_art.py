# Podgląd okien КУРС i ПУМ złożony z wypieczonych PNG według tych samych współrzędnych i logiki co PanelArt.cs (skala 2x).
import math, re
from PIL import Image, ImageDraw
O = '/tmp/panelart/out/'
S = 2
def img(n): return Image.open(O + n + '.png').convert('RGBA')
atlas = img('glyphs')
G = {}; EM = 32
for line in open(O + 'glyphs.cfg', encoding='utf-8'):
    m = re.match(r'\s*g = (\d+), ([\d.]+), (\d+), ([\d.]+)', line)
    if m: G[chr(int(m.group(1)))] = (float(m.group(2)), int(m.group(3)), float(m.group(4)))

def paste(c, im, x, y, w=None, h=None):
    w = w or im.width / S; h = h or im.height / S
    im2 = im.resize((max(1, int(round(w * S))), max(1, int(round(h * S)))), Image.LANCZOS)
    c.alpha_composite(im2, (int(round(x * S)), int(round(y * S))))

def sprite_at(c, n, cx, cy, k=1.0, dy=0):
    im = img(n); w, h = im.width / S * k, im.height / S * k
    paste(c, im, cx - w / 2, cy - h / 2 + dy, w, h)

def tw(s, size, gap=1.0):
    k = size / EM; w = 0
    for ch in s:
        if ch == ' ': w += size * .32
        elif ch in G or ch.upper() in G: w += (G.get(ch) or G[ch.upper()])[2] * k + gap
        else: w += size * .6
    return w

def text(c, x, y, s, size, col, align=0, gap=1.0):
    W = tw(s, size, gap)
    if align == 1: x -= W / 2
    elif align == 2: x -= W
    k = size / EM; top = y - .44 * size
    for ch in s:
        if ch == ' ': x += size * .32; continue
        g = G.get(ch) or G.get(ch.upper())
        if not g: x += size * .6; continue
        gx, gy, adv = g
        cell = atlas.crop((int(gx * S), int(gy * S), int((gx + adv) * S), int((gy + EM) * S)))
        cell = cell.resize((max(1, int(adv * k * S)), max(1, int(EM * k * S))), Image.LANCZOS)
        col_im = Image.new('RGBA', cell.size, col + (255,)); col_im.putalpha(cell.split()[3])
        c.alpha_composite(col_im, (int(x * S), int(top * S)))
        x += adv * k + gap

def fill(c, r, col):
    d = ImageDraw.Draw(c); d.rectangle([r[0] * S, r[1] * S, (r[0] + r[2]) * S - 1, (r[1] + r[3]) * S - 1], fill=col)

def counter(c, x, y, s, big):
    pre = 'cell14_' if big else 'cell11_'; h = 26 if big else 20; cw = 14 if big else 11; dw = 7 if big else 5
    w = 6 + sum((dw if ch == '.' else cw) + 1 for ch in s)
    fill(c, (x - 4, y - 4, w + 8, h + 14), (12, 13, 13, 255)); fill(c, (x - 3, y - 3, w + 6, h + 12), (58, 60, 62, 255)); fill(c, (x - 1, y - 1, w + 2, h + 8), (0, 0, 0, 255))
    cx = x + 3
    for ch in s:
        n = {'+': 'plus', '-': 'minus', '.': 'dot'}.get(ch, ch); ww = dw if ch == '.' else cw
        paste(c, img(pre + n), cx, y + 3, ww, h); cx += ww + 1
    paste(c, img('glass_ctr'), x - 1, y - 1, w + 2, h + 8)
    return w

def cwidth(s, big):
    cw = 14 if big else 11; dw = 7 if big else 5
    return 6 + sum((dw if ch == '.' else cw) + 1 for ch in s)

def counters(c, x0, y0, width, vals, caps, big):
    slot = width / len(vals); h = 26 if big else 20
    for i, v in enumerate(vals):
        w = cwidth(v, big); counter(c, x0 + i * slot + (slot - w) / 2, y0, v, big)
        text(c, x0 + i * slot + slot / 2, y0 + h + 16, caps[i], 9, INK, 1, 1.6)

def knob(c, cx, cy, r, n, sel):
    span = 70 if n <= 2 else 100; ang = -span / 2 + span * sel / max(1, n - 1); k = 2 * r / 46
    im = img('knob'); w = im.width / S * k
    im2 = im.resize((int(w * S), int(w * S)), Image.LANCZOS).rotate(-ang, resample=Image.BICUBIC)
    c.alpha_composite(im2, (int((cx - w / 2) * S), int((cy - w / 2) * S)))
    d = ImageDraw.Draw(c); a = math.radians(ang)
    d.line([(cx + math.sin(a) * r * .15) * S, (cy - math.cos(a) * r * .15) * S, (cx + math.sin(a) * r * .85) * S, (cy - math.cos(a) * r * .85) * S], fill=(242, 240, 230, 255), width=5)
    sprite_at(c, 'knob_spec', cx, cy, k)

def lever(c, cx, cy, up):
    im = img('lever_up' if up else 'lever_down'); paste(c, im, cx - im.width / S / 2, cy - 37)

def tvbox(c, r):
    fill(c, r, (7, 16, 9, 255)); d = ImageDraw.Draw(c); x, y, w, h = r; g = (64, 143, 82, 255)
    cx, cy = x + w / 2, y + h / 2
    d.line([(x + 8) * S, cy * S, (cx - 10) * S, cy * S], fill=g, width=2); d.line([(cx + 10) * S, cy * S, (x + w - 8) * S, cy * S], fill=g, width=2)
    d.line([cx * S, (y + 8) * S, cx * S, (cy - 10) * S], fill=g, width=2); d.line([cx * S, (cy + 10) * S, cx * S, (y + h - 8) * S], fill=g, width=2)
    for rr in (34, 70): d.ellipse([(cx - rr) * S, (cy - rr) * S, (cx + rr) * S, (cy + rr) * S], outline=(40, 90, 52, 255), width=2)

INK = (230, 227, 214); AMB = (255, 174, 32); PH = (125, 255, 154)

def status(c, r, l1, l2):
    paste(c, img('glass_st2' if r[2] > 500 else 'glass_st1'), r[0], r[1], r[2], r[3])
    for (dx, dy, col) in [(1, 1, (255, 153, 26)), (0, 0, AMB)]:
        text(c, r[0] + 10 + dx, r[1] + 12 + dy, l1, 13, col, 0, 1.2); text(c, r[0] + 10 + dx, r[1] + 30 + dy, l2, 13, col, 0, 1.2)

# ---------------- КУРС
c = img('bg_dock')
tvbox(c, (34, 41, 282, 210))
d = ImageDraw.Draw(c)
p0 = (34 + 141 + 24, 41 + 105 - 14); rr = 16
pts = [(p0[0], p0[1] - rr), (p0[0] + rr, p0[1]), (p0[0], p0[1] + rr), (p0[0] - rr, p0[1]), (p0[0], p0[1] - rr)]
d.line([(x * S, y * S) for x, y in pts], fill=(125, 255, 154, 255), width=3)
d.line([(p0[0] + 4 - 9) * S, (p0[1] - 3) * S, (p0[0] + 4 + 9) * S, (p0[1] - 3) * S], fill=(255, 214, 64, 255), width=4)
d.line([(p0[0] + 4) * S, (p0[1] - 12) * S, (p0[0] + 4) * S, (p0[1] + 6) * S], fill=(255, 214, 64, 255), width=4)
text(c, 42, 53, 'Д 38.6 М', 11, PH); text(c, 308, 53, "Д' +0.31", 11, PH, 2); paste(c, img('glass_tv'), 34, 41, 282, 210)
knob(c, 120, 318, 16, 3, 1); lever(c, 250, 318, True)
sprite_at(c, 'ann_СКОРОСТЬ_0', 540+31, 26); sprite_at(c, 'ann_РАССОГЛ_1', 608+31, 26)
for i, (col, on) in enumerate([('green', 1), ('green', 1), ('amber', 0), ('green', 0)]): sprite_at(c, 'lamp_%s_%d' % (col, on), 392 + i * 85, 58, 28 / 30)
counters(c, 350, 106, 340, ['038.6', '+0.31'], ['Д, М', "Д', М/С"], True)
counters(c, 350, 226, 340, ['+01.2', '-00.4', '+0.02', '-0.01'], ['X, М', 'Y, М', 'VX, М/С', 'VY, М/С'], False)
counters(c, 350, 304, 340, ['+00.8', '-01.6', '+012'], ['φ, °', 'ψ, °', 'γ, °'], False)
fill(c, (35, 403, 218, 38), (7, 16, 9, 255)); paste(c, img('glass_plot'), 35, 403, 218, 38)
status(c, (272, 400, 396, 44), 'УЗЕЛ САЛЮТ-7 ПРК  Д 38.6 М', 'ω +0.02 -0.01 +0.03  КОРИДОР НОРМА')
c.resize((c.width // 2 * 2 // 2, c.height // 2)).save('/tmp/panelart/preview_kurs.png'); c.save('/tmp/panelart/preview_kurs_2x.png')

# ---------------- ПУМ
c = img('bg_arm')
for i, (nm, run) in enumerate([('РАБОЧЕЕ', 1), ('ТРАНСП.', 0)]):
    cx = 20 + 80 * (i + .5); sprite_at(c, 'lamp_amber_%d' % run, cx, 52, 16 / 30); sprite_at(c, 'rbtn', cx, 88, 34 / 36); text(c, cx, 120, nm, 9, INK, 1, 1.4)
sprite_at(c, 'rbtn_red', 225, 88, 40 / 36)
lever(c, 306, 90, True); sprite_at(c, 'lamp_green_0', 370, 80, 24 / 30); sprite_at(c, 'rbtn', 430, 90, 30 / 36)
lever(c, 515, 90, False); lever(c, 603, 90, False); sprite_at(c, 'lamp_amber_0', 657, 80, 16 / 30)
tvbox(c, (34, 193, 282, 180)); text(c, 42, 205, 'КАМЕРА СХВАТА', 10, PH); text(c, 308, 205, 'Д 0.84 М', 11, PH, 2); paste(c, img('glass_tv2'), 34, 193, 282, 180)
knob(c, 120, 428, 16, 2, 0); lever(c, 250, 428, True)
for i, (n, a, t, lk) in enumerate([('ПЛЕЧО-РЫСК.', '+015', '+15', 0), ('ПЛЕЧО-ТАНГ.', '+042', '+70', 0), ('ЛОКОТЬ', '-061', '-100', 0), ('КИСТЬ', '+000', '+0', 1)]):
    y = 196 + i * 36; gx = 350
    text(c, gx + 14, y + 13, n, 10, INK, 0, 1.2); counter(c, gx + 106, y, a, False); text(c, gx + 210, y + 13, t, 11, AMB, 2)
    for k in range(3):
        fill(c, (gx + 216 + 24 * k, y + 4, 22, 18), (0, 0, 0, 255)); fill(c, (gx + 217 + 24 * k, y + 5, 20, 16), (40, 42, 44, 255))
    sprite_at(c, 'lamp_amber_%d' % lk, gx + 308, y + 13, 16 / 30)
knob(c, 520, 432, 16, 3, 1)
status(c, (32, 510, 636, 44), 'ЭТАП 3/4 – РАБОЧЕЕ', 'СХВАТ ВЗВЕДЁН   Д 0.84 М   ЗАМКИ СНЯТЫ')
c.save('/tmp/panelart/preview_pum_2x.png')
print('ok')
