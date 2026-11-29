using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8: zakładki MechJeb i Presety.</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: MechJeb
        private void DrawMechJebTab()
        {
            if (!mjLoaded) { MechJebPresets.Reload(); mjLoaded = true; }
            GUILayout.Label("Presety ustawień MechJeba (Ascent Guidance / PVG, przepustnica, staging) z plików\nGameData/RSSBalancer/PluginData/MechJeb/*.cfg. „Wczytaj” wpisuje je do MechJeba na tym statku – także w locie.");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Odśwież listę", GUILayout.Width(140f))) { MechJebPresets.Reload(); status = "Znaleziono presetów: " + MechJebPresets.Presets.Count; }
            GUILayout.Label(MechJebPresets.MechJebPresent ? "MechJeb na statku: tak" : "MechJeb na statku: nie");
            GUILayout.EndHorizontal();
            if (MechJebPresets.Presets.Count == 0) { GUILayout.Label("Brak presetów w folderze."); return; }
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
        }

        // ================================================================== zakładka: Presety

        private void DrawPresetsTab()
        {
            GUILayout.Label("Preset zapamiętuje ISP × i Ciąg × każdej grupy silników oraz masę pustych × i paliwo × jej zbiorników.");
            if (GUILayout.Button("Wczytaj presety ponownie (bez restartu gry)"))
            {
                int n = PresetStore.Reload();
                pendingDelete = null;
                status = string.IsNullOrEmpty(PresetStore.LastError)
                    ? "Wczytano presety: " + n + " (presets.cfg + folder PluginData\\Presets)."
                    : PresetStore.LastError;
            }

            GUILayout.BeginHorizontal();
            presetName = GUILayout.TextField(presetName ?? "", 40, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Z rakiety", GUILayout.Width(75f)))
                presetName = CurrentShipName();
            GUILayout.EndHorizontal();

            if (GUILayout.Button("Zapisz preset"))
            {
                string name = PresetStore.Clean(presetName);
                if (name.Length == 0)
                    status = "Wpisz nazwę presetu.";
                else
                {
                    Refresh();
                    List<StagePreset> list = new List<StagePreset>();
                    foreach (EngineGroup g in groups)
                        list.Add(new StagePreset
                        {
                            stage = g.ignition, jettison = g.jettison, isp = g.appliedIsp, thrust = g.appliedThrust,
                            dry = g.tanks.Count > 0 ? g.appliedDry : float.NaN,
                            fuel = g.tanks.Count > 0 ? g.appliedFuel : float.NaN
                        });

                    bool existed = PresetStore.Find(name) != null;
                    status = PresetStore.SaveOrUpdate(name, list)
                        ? (existed ? "Nadpisano: " : "Zapisano: ") + name
                        : PresetStore.LastError;
                }
                pendingDelete = null;
            }

            if (PresetStore.Presets.Count == 0)
            {
                GUILayout.Label("Brak zapisanych presetów.");
                return;
            }

            presetScroll = GUILayout.BeginScrollView(presetScroll, GUILayout.Height(Mathf.Min(200f, 28f * PresetStore.Presets.Count + 8f)));
            foreach (Preset p in new List<Preset>(PresetStore.Presets))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(p.name + "  (" + p.Summary() + ")" +
                                (string.IsNullOrEmpty(p.description) ? "" : "\n" + p.description), GUILayout.ExpandWidth(true));

                if (GUILayout.Button("Wczytaj", GUILayout.Width(65f)))
                {
                    LoadPreset(p);
                    presetName = p.name;
                    pendingDelete = null;
                }

                if (pendingDelete == p)
                {
                    if (GUILayout.Button("Na pewno?", GUILayout.Width(75f)))
                    {
                        status = PresetStore.Delete(p) ? "Usunięto: " + p.name : PresetStore.LastError;
                        pendingDelete = null;
                    }
                }
                else
                {
                    GUI.enabled = !p.ReadOnly;
                    if (GUILayout.Button(p.ReadOnly ? "z pliku" : "Usuń", GUILayout.Width(75f)))
                        pendingDelete = p;
                    GUI.enabled = true;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            if (!string.IsNullOrEmpty(PresetStore.LastError) && string.IsNullOrEmpty(status))
                GUILayout.Label(PresetStore.LastError);
        }

        private void LoadPreset(Preset p)
        {
            Refresh();

            if (p.stages.Count == 0)
            {
                // Preset z wersji 1.3: wspólne wartości dla całego statku.
                SetAll(p.isp, p.thrust);
                ApplyGroups(false);
                status = "Wczytano: " + p.name;
                return;
            }

            int matched = 0;
            foreach (StagePreset sp in p.stages)
            {
                bool any = false;
                foreach (EngineGroup g in groups)
                {
                    // Presety z 1.4 nie mają numeru odrzutu – pasują do wszystkich grup z tym odpaleniem.
                    if (g.ignition != sp.stage) continue;
                    if (sp.jettison != StagePreset.AnyJettison && g.jettison != sp.jettison) continue;
                    g.isp = sp.isp;
                    g.thrust = sp.thrust;
                    if (g.tanks.Count > 0 && HighLogic.LoadedSceneIsEditor)
                    {
                        if (!float.IsNaN(sp.dry)) g.dry = sp.dry;
                        if (!float.IsNaN(sp.fuel)) g.fuel = sp.fuel;
                    }
                    any = true;
                }
                if (any) matched++;
            }
            ApplyGroups(false);

            status = matched == p.stages.Count
                ? "Wczytano: " + p.name
                : "Wczytano: " + p.name + " – pasuje " + matched + " z " + p.stages.Count + " grup (inna kolejność stage'ów?)";
        }

    }
}
