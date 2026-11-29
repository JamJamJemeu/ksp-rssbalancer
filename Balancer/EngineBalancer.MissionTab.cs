using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8: zakładka Misja.</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: Misja

        private static readonly string[] MissionModes = { "Orbita celu", "Lądowanie", "Lądowanie + powrót" };

        private void DrawMissionTab()
        {
            CelestialBody launch = LaunchBody();
            if (launch == null)
            {
                GUILayout.Label("Brak danych o planecie startowej.");
                return;
            }

            if (launch != lastLaunchBody)
            {
                lastLaunchBody = launch;
                targetIdx = -1;
                altKm = (double.IsNaN(BalancerSettings.OrbitAltKm)
                            ? Math.Round(DeltaVPlanner.LowOrbitAlt(launch) / 1000.0)
                            : BalancerSettings.OrbitAltKm).ToString(CultureInfo.InvariantCulture);
                latDeg = DefaultLatitude().ToString("F1", CultureInfo.InvariantCulture);
            }

            List<CelestialBody> targets = DeltaVPlanner.Targets(launch);
            if (targetIdx >= targets.Count) targetIdx = -1;

            BeginSection("Start i cel");
            GUILayout.Label("Start z: " + DeltaVPlanner.Name(launch));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Orbita startowa:", GUILayout.Width(110f));
            altKm = GUILayout.TextField(altKm ?? "", 6, GUILayout.Width(60f));
            GUILayout.Label("km    szer. geogr.:", GUILayout.Width(115f));
            latDeg = GUILayout.TextField(latDeg ?? "", 6, GUILayout.Width(50f));
            GUILayout.Label("°");
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Cel:", GUILayout.Width(40f));
            if (GUILayout.Button("◀", GUILayout.Width(30f))) targetIdx = targetIdx <= -1 ? targets.Count - 1 : targetIdx - 1;
            GUILayout.Label(targetIdx < 0 ? "(tylko orbita)" : DeltaVPlanner.Name(targets[targetIdx]), GUILayout.ExpandWidth(true));
            if (GUILayout.Button("▶", GUILayout.Width(30f))) targetIdx = targetIdx >= targets.Count - 1 ? -1 : targetIdx + 1;
            GUILayout.EndHorizontal();

            double alt, lat;
            if (!TryNum(altKm, out alt) || alt < 0) alt = DeltaVPlanner.LowOrbitAlt(launch) / 1000.0;
            else if (HighLogic.LoadedSceneIsEditor && (double.IsNaN(BalancerSettings.OrbitAltKm) || Math.Abs(alt - BalancerSettings.OrbitAltKm) > 1e-6))
            {
                BalancerSettings.OrbitAltKm = alt;
                BalancerSettings.Save();
            }
            if (!TryNum(latDeg, out lat)) lat = 0.0;
            else if (HighLogic.LoadedSceneIsEditor && Math.Abs(lat - BalancerSettings.LaunchLatitude) > 1e-6)
            {
                BalancerSettings.LaunchLatitude = lat;
                BalancerSettings.Save();
            }

            CelestialBody target = targetIdx < 0 ? null : targets[targetIdx];
            DvPlan p = DeltaVPlanner.Plan(launch, target, alt * 1000.0, lat);

            EndSection();

            BeginSection("Potrzebna Δv");
            Row("Na orbitę " + alt.ToString("F0") + " km", p.toOrbit);
            double required = p.toOrbit;

            if (target != null)
            {
                string tn = DeltaVPlanner.Name(target);
                Row("Odlot do: " + tn, p.transfer);
                Row("Wejście na orbitę " + tn + " (" + (p.targetLowAlt / 1000.0).ToString("F0") + " km)", p.capture);
                if (p.targetAtmosphere) GUILayout.Label("Lądowanie: ≈ 0 m/s (atmosfera – spadochrony / aerohamowanie)");
                else Row("Lądowanie", p.landing);

                GUILayout.Space(4f);
                missionMode = GUILayout.Toolbar(missionMode, MissionModes);

                Row("Razem do orbity " + tn, p.ToTargetOrbit);
                Row("Razem z lądowaniem", p.ToLanding);
                Row("Razem z powrotem", p.RoundTrip);

                required = missionMode == 0 ? p.ToTargetOrbit : (missionMode == 1 ? p.ToLanding : p.RoundTrip);
            }
            GUILayout.Label("Szacunek: transfery Hohmanna, bez zmiany nachylenia orbity, dokładność ok. ±10%. Doliczone straty na grawitację i opór przy starcie.");
            EndSection();

            BeginSection("Rakieta");
            double vac;
            if (StockDeltaV.TotalVac(out vac))
            {
                double diff = vac - required;
                GUILayout.Label("Potrzeba: " + Ms(required) + "    Rakieta (próżnia): " + Ms(vac) + "    " +
                                (diff >= 0 ? "zapas " + Ms(diff) : "BRAKUJE " + Ms(-diff)));

                if (GUILayout.Button("Dopasuj ISP rakiety do tej misji (+5% zapasu)"))
                    FitTotal(required * 1.05);
            }
            else
            {
                GUILayout.Label("Potrzeba: " + Ms(required) + "    (brak danych Δv rakiety)");
            }
            EndSection();
        }

    }
}
