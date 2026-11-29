using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8: zakładka Grupy.</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: Grupy

        private void DrawGroupsTab()
        {
            if (groups.Count == 0)
            {
                GUILayout.Label("Brak silników z RSSBalancer na tym statku.");
                return;
            }

            GUILayout.Label("Grupa = silniki odpalane i odrzucane w tych samych stage'ach (np. boczne bloki osobno od rdzenia).");
            GUILayout.Label("TWR na starcie: " + Twr(CurrentTwr()) + PreviewTwrSuffix());

            groupScroll = GUILayout.BeginScrollView(groupScroll, GUILayout.Height(Mathf.Min(430f, 190f * groups.Count)));
            foreach (EngineGroup g in groups)
            {
                GUILayout.BeginVertical("box");
                GUILayout.Label(g.Label + (g.mixed ? "  (różne ustawienia w grupie)" : ""));

                GUILayout.Label("ISP ×: " + g.isp.ToString("F2") + Was(g.isp, g.appliedIsp));
                g.isp = Slider(g.isp, ModuleEngineBalancer.MinIspMult, ModuleEngineBalancer.MaxIspMult);
                GUILayout.Label("Ciąg ×: " + g.thrust.ToString("F2") + Was(g.thrust, g.appliedThrust));
                g.thrust = Slider(g.thrust, ModuleEngineBalancer.MinThrustMult, ModuleEngineBalancer.MaxThrustMult);

                if (g.tanks.Count > 0 && HighLogic.LoadedSceneIsEditor)
                {
                    GUILayout.Label("Masa pustych zbiorników ×: " + g.dry.ToString("F2") + Was(g.dry, g.appliedDry) + "   (zbiorniki: " + g.tanks.Count + ")");
                    g.dry = Slider(g.dry, ModuleTankBalancer.MinDry, ModuleTankBalancer.MaxDry);
                    GUILayout.Label("Paliwo ×: " + g.fuel.ToString("F2") + Was(g.fuel, g.appliedFuel));
                    g.fuel = Slider(g.fuel, ModuleTankBalancer.MinFuel, ModuleTankBalancer.MaxFuel);
                }

                double tNow = g.BurnTimeNow;
                if (tNow > 0)
                {
                    GUILayout.Label(g.Changed
                        ? "Czas pracy: " + Sec(tNow) + " → " + Sec(g.BurnTimeAfter(tNow))
                        : "Czas pracy: " + Sec(tNow));

                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Dopasuj czas pracy do:", GUILayout.Width(150f));
                    g.targetTime = GUILayout.TextField(g.targetTime ?? "", 6, GUILayout.Width(60f));
                    GUILayout.Label("s", GUILayout.Width(15f));
                    if (GUILayout.Button("Ustaw (ISP)"))
                    {
                        double t;
                        if (TryNum(g.targetTime, out t) && t > 0)
                        {
                            // Przy obecnym suwaku ciągu: czas ∝ ISP / ciąg
                            double isp = g.appliedIsp * (t / tNow) * (g.thrust / g.appliedThrust);
                            g.isp = Round2(Mathf.Clamp((float)isp, ModuleEngineBalancer.MinIspMult, ModuleEngineBalancer.MaxIspMult));
                            status = "ISP × " + g.isp.ToString("F2") + " – kliknij „Zastosuj grupy”.";
                        }
                        else status = "Wpisz docelowy czas pracy w sekundach.";
                    }
                    GUILayout.EndHorizontal();
                }
                else
                {
                    GUILayout.Label("Czas pracy: brak danych (brak paliwa albo silnik wyłączony).");
                }
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Zastosuj grupy"))
            {
                ApplyGroups(false);
                status = "Zastosowano ustawienia grup.";
            }
            if (GUILayout.Button("Cofnij zmiany"))
            {
                foreach (EngineGroup g in groups) { g.isp = g.appliedIsp; g.thrust = g.appliedThrust; g.dry = g.appliedDry; g.fuel = g.appliedFuel; }
                status = null;
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("Czas pracy rośnie z ISP i paliwem, maleje z ciągiem (czas = paliwo × ISP × g ÷ ciąg). Lżejsze zbiorniki dają więcej Δv bez zmiany czasów pracy.");
        }

        private string PreviewTwrSuffix()
        {
            double twr0 = CurrentTwr();
            if (twr0 <= 0 || groups.Count == 0) return "";

            int launch = int.MinValue;
            foreach (EngineGroup g in groups) launch = Math.Max(launch, g.ignition);

            double f0 = 0, f1 = 0;
            bool changed = false;
            foreach (EngineGroup g in groups)
            {
                if (g.ignition != launch) continue;
                f0 += g.thrustAsl;
                f1 += g.thrustAsl * g.thrust / g.appliedThrust;
                if (!Mathf.Approximately(g.thrust, g.appliedThrust)) changed = true;
            }
            return changed && f0 > 0 ? " → " + Twr(twr0 * f1 / f0) : "";
        }

    }
}
