using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8: zakładka MechJeb (presety ustawień MechJeba z PluginData/MechJeb).</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: MechJeb
        private void DrawMechJebTab()
        {
            if (!mjLoaded) { MechJebPresets.Reload(); mjLoaded = true; }
            BeginSection("Presety MechJeba");
            GUILayout.Label("Presety ustawień MechJeba (Ascent Guidance / PVG, przepustnica, staging) z plików\nGameData/RSSBalancer/PluginData/MechJeb/*.cfg. „Wczytaj” wpisuje je do MechJeba na tym statku – także w locie.");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Odśwież listę", GUILayout.Width(140f))) { MechJebPresets.Reload(); status = "Znaleziono presetów: " + MechJebPresets.Presets.Count; }
            GUILayout.Label(MechJebPresets.MechJebPresent ? "MechJeb na statku: tak" : "MechJeb na statku: nie");
            GUILayout.EndHorizontal();
            if (MechJebPresets.Presets.Count == 0) { GUILayout.Label("Brak presetów w folderze."); EndSection(); return; }
            mjScroll = GUILayout.BeginScrollView(mjScroll, GUILayout.Height(320f));
            foreach (MechJebPresets.Preset p in MechJebPresets.Presets)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.BeginHorizontal();
                GUILayout.Label(p.name + "  (" + p.file + ")");
                if (GUILayout.Button("Wczytaj", GUILayout.Width(90f))) status = MechJebPresets.Apply(p);
                GUILayout.EndHorizontal();
                foreach (string d in p.description) GUILayout.Label("• " + d);
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();
            EndSection();
        }
    }
}
