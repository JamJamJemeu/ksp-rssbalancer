# Grafika pulpitów КУРС i ПУМ

Tła okien, lampki, przyciski, dźwignie, pokrętło, lampki sygnalizacji, komórki liczników i atlas liter
są wypiekane w Chrome z CSS i tekstur panelu AP-28 (skórka An-28, repo `ap28-autopilot-panel`).

1. Wyciągnij z `AP28Panel.js` tekstury (`AP_TEX`, `AP_TEX_AN`) do `/tmp/aptex`, CSS (`AP_SKIN_CSS` + `AP_AN_CSS`) do `ap.css` i litery (`AP_GLYPHS`) do `glyphs.json`.
2. `python3 bake.py` – PNG i `glyphs.cfg` lądują w `out/` (skala 2x), skopiuj je do `PluginData/Panels`.
3. `python3 preview_art.py` – podgląd okien złożony z tych PNG według współrzędnych z `DockingScreen.cs` / `ArmPanel.cs`.

Współrzędne w `bake.py` muszą się zgadzać z `DockingScreen.DrawWindow` i `ArmPanel.DrawWindow`.
