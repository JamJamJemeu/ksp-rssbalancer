# Podgląd okna АП-105 złożony z wypieczonych PNG według współrzędnych z Ap105Panel.cs (skala 2x) – przykładowy stan lotu.
import math, sys
from PIL import Image, ImageDraw
sys.argv = ['x']
src = open(__file__.replace('preview_ap105.py', 'preview_art.py'), encoding='utf-8').read()
exec(src[:src.index('def dock(') if 'def dock(' in src else len(src)])
S = 2

def P(x, y): return (x * S, y * S)

def line(c, a, b, col, w):
    ImageDraw.Draw(c).line([P(*a), P(*b)], fill=col, width=int(w * S))

def needle(c, cx, cy, ang, r, col=(240, 239, 230, 255), w=2.4, tail=10):
    s, k = math.sin(math.radians(ang)), -math.cos(math.radians(ang))
    line(c, (cx - s * tail, cy - k * tail), (cx + s * r, cy + k * r), col, w)
    d = ImageDraw.Draw(c); d.ellipse([P(cx - 4, cy - 4), P(cx + 4, cy + 4)], fill=(30, 30, 30, 255), outline=(200, 200, 200, 255))

def rot_paste(c, name, cx, cy, ang):
    im = img(name).rotate(-ang, resample=Image.BICUBIC)
    c.alpha_composite(im, (int(cx * S - im.width / 2), int(cy * S - im.height / 2)))

def horizon(c, cx, cy, r, pitch, roll):
    im = Image.new('RGBA', (int(2 * r * S), int(2 * r * S)), (0, 0, 0, 0))
    big = Image.new('RGBA', (int(4 * r * S), int(4 * r * S)), (62, 128, 196, 255))
    d = ImageDraw.Draw(big)
    off = pitch * 1.6 * S
    d.rectangle([0, big.height / 2 + off, big.width, big.height], fill=(120, 74, 38, 255))
    d.line([0, big.height / 2 + off, big.width, big.height / 2 + off], fill=(255, 255, 255, 255), width=2 * S)
    for p in (-20, -10, 10, 20):
        y = big.height / 2 + off - p * 1.6 * S; w = (18 if p % 20 == 0 else 10) * S
        d.line([big.width / 2 - w, y, big.width / 2 + w, y], fill=(255, 255, 255, 255), width=S)
    big = big.rotate(roll, resample=Image.BICUBIC)
    im = big.crop((big.width / 2 - r * S, big.height / 2 - r * S, big.width / 2 + r * S, big.height / 2 + r * S))
    mask = Image.new('L', im.size, 0); ImageDraw.Draw(mask).ellipse([0, 0, im.width, im.height], fill=255)
    c.paste(im, (int((cx - r) * S), int((cy - r) * S)), mask)

c = img('bg_ap105').copy()
# --- przyrządy (przykład: krąg, 345 km/h, 500 m, wznoszenie 2 m/s, kurs 243°, przechylenie 20°)
ias, alt, vs, hdg, bug, pitch, roll, thr = 345, 512, 2.0, 243, 250, 3, 20, 62
paste(c, img('ap105_us'), 85 - 66, 112 - 66); needle(c, 85, 112, -150 + ias / 800 * 300, 56)
horizon(c, 240, 112, 58, pitch, roll); paste(c, img('ap105_agbez'), 240 - 70, 112 - 70)
line(c, (240 - 36, 112), (240 - 12, 112), (240, 160, 32, 255), 3); line(c, (240 + 12, 112), (240 + 36, 112), (240, 160, 32, 255), 3)
line(c, (240 - 12, 112), (240, 118), (240, 160, 32, 255), 3); line(c, (240, 118), (240 + 12, 112), (240, 160, 32, 255), 3)
paste(c, img('ap105_vd'), 395 - 66, 112 - 66); needle(c, 395, 112, alt % 1000 / 1000 * 360, 56); needle(c, 395, 112, alt / 10000 * 360, 34, w=4, tail=6)
paste(c, img('ap105_var'), 85 - 60, 300 - 60)
g = (abs(vs) / 10 * 90) if abs(vs) <= 10 else 90 + (abs(vs) - 10) / 20 * 70
needle(c, 85, 300, -90 + (g if vs >= 0 else -g), 50)
rot_paste(c, 'ap105_card', 240, 300, -hdg)
a = bug - hdg; s, k = math.sin(math.radians(a)), -math.cos(math.radians(a))
paste(c, img('ap105_pnp'), 240 - 70, 300 - 70)
paste(c, img('ap105_ob'), 395 - 60, 300 - 60); needle(c, 395, 300, -135 + thr / 110 * 270, 50)
# --- АВТОПИЛОТ
sprite_at(c, 'rbtn', 560, 80, 40 / 36); sprite_at(c, 'lamp_green_1', 650, 70, 22 / 30); sprite_at(c, 'lamp_amber_1', 710, 70, 22 / 30)
on = [0, 1, 1, 1, 0]
for i, x in enumerate([510, 560, 610, 660, 710]):
    sprite_at(c, 'lamp_green_%d' % on[i], x, 134, 12 / 30); sprite_at(c, 'rbtn', x, 157, 26 / 36)
# --- ПРОГРАММА
for i, x in enumerate([522, 584, 646]):
    sprite_at(c, 'lamp_amber_%d' % (1 if i == 1 else 0), x, 244, 14 / 30); sprite_at(c, 'rbtn', x, 270, 32 / 36)
sprite_at(c, 'rbtn_red', 715, 270, 34 / 36)
# --- ОГР. КРЕНА: pokrętło
for i, x in enumerate([628, 672, 716]): sprite_at(c, 'lamp_amber_%d' % (1 if i == 2 else 0), x, 356, 12 / 30)
sprite_at(c, 'rbtn', 710, 466, 28 / 36)
for x, w in zip([30, 200, 370, 520], [51, 81, 51, 51]):
    sprite_at(c, 'rbtn', 0, 0, 0.01)
def rock(x, y, g):
    fill(c, (x, y, 22, 16), (21, 22, 23, 255)); fill(c, (x + 1, y + 1, 20, 7), (44, 46, 48, 255))
    d = ImageDraw.Draw(c); cx, cy = x + 11, y + 8
    pts = [(cx, cy - 4), (cx - 5, cy + 3), (cx + 5, cy + 3)] if g == 'u' else [(cx, cy + 4), (cx - 5, cy - 3), (cx + 5, cy - 3)]
    d.polygon([P(*q) for q in pts], fill=(217, 213, 194, 255))
def bug(cx, cy, ang, r):
    a = math.radians(ang); dx, dy = math.sin(a), -math.cos(a); nx, ny = -dy, dx
    ImageDraw.Draw(c).polygon([P(cx + dx * (r - 9), cy + dy * (r - 9)), P(cx + dx * (r + 1) + nx * 6, cy + dy * (r + 1) + ny * 6), P(cx + dx * (r + 1) - nx * 6, cy + dy * (r + 1) - ny * 6)], fill=(240, 160, 32, 255))
bug(85, 112, -150 + 360 / 800 * 300, 66); bug(395, 112, 500 / 1000 * 360, 66); bug(240, 300, bug_rel := (250 - 243), 59)
now = ['243°', '512 М', '345 КМ/Ч', '+2 М/С']
for i, (x, t, w) in enumerate(zip([30, 200, 370, 520], ['250', '00500', '360', '+05'], [51, 81, 51, 51])):
    counter(c, x, 444, t, True); rock(x + w + 10, 442, 'u'); rock(x + w + 10, 462, 'd')
    text(c, x + 2, 494, 'ТЕК. ' + now[i], 9, (190, 199, 184))
text(c, 40, 757, 'АП ВКЛ  КУРС 250  ВЫС 500  СКОР 360  КРЕН МАКС 30°', 13, (255, 174, 32))
text(c, 40, 775, 'V 345 КМ/Ч  H 512 М  VY +2.0 М/С  ТЯГА 62%', 13, (255, 174, 32))
text(c, 38, 566, 'АВТО: MIG105', 12, (255, 174, 32)); text(c, 413, 566, 'JUBILEJNYJ (PAS 06/24)  2 КМ', 12, (255, 174, 32))
for x in (256, 278, 661, 683): rock(x, 555, 'u')
sprite_at(c, 'lamp_green_1', 325, 552, 8 / 30)
for x in (325, 368, 728): sprite_at(c, 'rbtn', x, 568, 20 / 36)
# --- ЗАКРЫЛКИ / РЕВЕРС (1.68.2)
text(c, 38, 634, '14.6°/15°  АВТО ВЗЛЁТ', 12, (255, 174, 32))
for x, g in ((187, 'd'), (209, 'u')): rock(x, 628, g)
sprite_at(c, 'lamp_amber_1', 252, 636, 14 / 30)
for x, t, on in ((294, '0', 0), (328, '15', 1), (362, '30', 0)):
    text(c, x - len(t) * 3.2, 619, t, 10, (255, 174, 32) if on else (190, 199, 184)); sprite_at(c, 'rbtn', x, 636, 24 / 36)
sprite_at(c, 'rbtn', 410, 636, 24 / 36); sprite_at(c, 'lamp_green_1', 432, 636, 10 / 30)
sprite_at(c, 'rbtn', 466, 636, 24 / 36)
text(c, 513, 634, 'ОТКЛ', 12, (255, 174, 32))
sprite_at(c, 'rbtn', 680, 636, 24 / 36); sprite_at(c, 'lamp_amber_0', 714, 636, 12 / 30)
# --- ОГРАНИЧЕНИЕ СКОРОСТИ (1.70)
text(c, 38, 704, 'Q 47/50  V 905/943 М/С  АВТО: VY+22 ТЯГА 86%', 12, (255, 174, 32))
for i, x in enumerate([406, 450, 494]):
    sprite_at(c, 'rbtn', x, 706, 24 / 36); sprite_at(c, 'lamp_green_1' if i == 2 else 'lamp_green_0', x + 17, 716, 8 / 30)
sprite_at(c, 'lamp_amber_1', 548, 706, 18 / 30)
sprite_at(c, 'rbtn_red', 630, 706, 26 / 36); sprite_at(c, 'lamp_amber_1', 662, 706, 14 / 30)
text(c, 676, 707, '42 С', 11, (255, 174, 32))
c.save('/tmp/mig/ap105_preview.png')
print('ok')
