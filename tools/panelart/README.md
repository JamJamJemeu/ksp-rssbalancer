# Grafika pulpitów КУРС i ПУМ

Tła okien, lampki, przyciski, dźwignie, pokrętło, lampki sygnalizacji, komórki liczników i atlas liter
są wypiekane w Chrome z CSS i tekstur panelu AP-28 (skórka An-28, repo `ap28-autopilot-panel`).

1. Wyciągnij z `AP28Panel.js` tekstury (`AP_TEX`, `AP_TEX_AN`) do `/tmp/aptex`, CSS (`AP_SKIN_CSS` + `AP_AN_CSS`) do `ap.css` i litery (`AP_GLYPHS`) do `glyphs.json`.
2. `python3 bake.py` – PNG i `glyphs.cfg` lądują w `out/` (skala 2x), skopiuj je do `PluginData/Panels`.
3. `python3 preview_art.py` – podgląd okien złożony z tych PNG według współrzędnych z `DockingScreen.cs` / `ArmPanel.cs`.

Współrzędne w `bake.py` muszą się zgadzać z `DockingScreen.DrawWindow` i `ArmPanel.DrawWindow`.

## Okno АП-105 (MiG-105)

Po kroku 1 (wyciągnięte tekstury, `ap.css`, `glyphs.json`): `python3 bake_ap105.py` – tło `bg_ap105.png` (turkusowa tablica
jak w kabinie MiG-105.11, bloki i elementy AP-28) i sprite'y przyrządów `ap105_*.png` (tarcze УС, ВД-10, ВАР, ОБОРОТЫ,
ramka АГД, róża i szyba ПНП). `python3 preview_ap105.py` – podgląd z przykładowym stanem lotu.
Współrzędne w `bake_ap105.py` muszą się zgadzać ze stałymi na górze `Windows/Ap105Panel.cs`.
