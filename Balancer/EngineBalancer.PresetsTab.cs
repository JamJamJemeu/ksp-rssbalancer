using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8: zakładka Presety (mnożniki grup silników zapisane pod nazwą).</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: Presety

        private void DrawPresetsTab()
        {
            BeginSection("Zapisz obecne ustawienia");
            GUILayout.Label("Preset zapamiętuje ISP × i Ciąg × każdej grupy silników oraz masę pustych × i paliwo × jej zbiorników.");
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
            EndSection();

            BeginSection("Zapisane presety");
            if (GUILayout.Button("Wczytaj presety ponownie (bez restartu gry)"))
            {
                int n = PresetStore.Reload();
                pendingDelete = null;
                status = string.IsNullOrEmpty(PresetStore.LastError)
                    ? "Wczytano presety: " + n + " (presets.cfg + folder PluginData/Presets)."
                    : PresetStore.LastError;
            }
            if (PresetStore.Presets.Count == 0)
            {
                GUILayout.Label("Brak zapisanych presetów.");
                EndSection();
                return;
            }

            // usunięcie dopiero po narysowaniu listy (nie zmieniamy listy w trakcie pętli)
            Preset toDelete = null;
            presetScroll = GUILayout.BeginScrollView(presetScroll, GUILayout.Height(Mathf.Min(200f, 28f * PresetStore.Presets.Count + 8f)));
            for (int i = 0; i < PresetStore.Presets.Count; i++)
            {
                Preset p = PresetStore.Presets[i];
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
                    if (GUILayout.Button("Na pewno?", GUILayout.Width(75f))) toDelete = p;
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
            EndSection();
            if (toDelete != null)
            {
                status = PresetStore.Delete(toDelete) ? "Usunięto: " + toDelete.name : PresetStore.LastError;
                pendingDelete = null;
            }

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
