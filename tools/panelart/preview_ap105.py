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
ImageDraw.Draw(c).polygon([P(240 + s * 50, 300 + k * 50), P(240 + s * 58 + k * 5, 300 + k * 58 - s * 5), P(240 + s * 58 - k * 5, 300 + k * 58 + s * 5)], fill=(240, 160, 32, 255))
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
for i, (x, t) in enumerate(zip([30, 200, 370, 520], ['243', '00500', '345', '+00'])):
    counter(c, x, 444, t, True)
text(c, 380, 560, 'ВКЛ  СТАБ.ОТКЛ  КУРС 250  ВЫС 500 М  СКОР 345 КМ/Ч', 13, (255, 174, 32))
text(c, 40, 574, 'КРУГ: ПРОСТАЯ ДО ВЫХОДА НА ГЛИССАДУ  D 6.1 КМ', 13, (255, 174, 32))
c.save('/tmp/mig/ap105_preview.png')
print('ok')
