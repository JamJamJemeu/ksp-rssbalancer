using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8: zakładka Statek.</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: Statek

        private void DrawShipTab()
        {
            GUILayout.Label("Ustawia wszystkie silniki statku naraz.");

            GUILayout.Label("ISP ×: " + ispMult.ToString("F2"));
            ispMult = Slider(ispMult, ModuleEngineBalancer.MinIspMult, ModuleEngineBalancer.MaxIspMult);
            GUILayout.Space(4f);

            GUILayout.Label("Ciąg ×: " + thrustMult.ToString("F2"));
            thrustMult = Slider(thrustMult, ModuleEngineBalancer.MinThrustMult, ModuleEngineBalancer.MaxThrustMult);
            GUILayout.Space(8f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Apply"))
            {
                SetAll(ispMult, thrustMult);
                ApplyGroups(false);
                status = "Zastosowano do całego statku.";
            }
            if (GUILayout.Button("Reset"))
            {
                ispMult = 1f;
                thrustMult = 1f;
                SetAll(1f, 1f);
                foreach (EngineGroup g in groups) g.engMass = 1f;
                ApplyGroups(true);
                // Zbiorniki: masa pustych ×1, obecne paliwo zostaje i staje się nowym ×1.
                if (EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                    foreach (Part p in EditorLogic.fetch.ship.parts)
                    {
                        foreach (ModuleTankBalancer tb in p.FindModulesImplementing<ModuleTankBalancer>()) tb.ResetKeepCapacity();
                        foreach (ModuleEngineBalancer eb in p.FindModulesImplementing<ModuleEngineBalancer>()) { eb.scaleWholePart = false; eb.massMultiplier = 1f; }
                        p.UpdateMass();
                    }
                ModuleEngineBalancer.NotifyEditor();
                Refresh();
                status = "Przywrócono oryginalne wartości silników (ISP, ciąg, masa) i masy pustych zbiorników (paliwo bez zmian).";
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(10f);
            double vac, asl;
            bool hasVac = StockDeltaV.TotalVac(out vac);
            bool hasAsl = StockDeltaV.TotalAsl(out asl);
            GUILayout.Label("Δv statku: " + (hasVac ? Ms(vac) : "–") + " (próżnia), " + (hasAsl ? Ms(asl) : "–") + " (poziom morza)");
            GUILayout.Label("TWR na starcie: " + Twr(CurrentTwr()));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Dopasuj Δv (próżnia) do:", GUILayout.Width(170f));
            totalTarget = GUILayout.TextField(totalTarget ?? "", 8, GUILayout.Width(80f));
            GUILayout.Label("m/s", GUILayout.Width(30f));
            if (GUILayout.Button("Dopasuj"))
            {
                double t;
                if (TryNum(totalTarget, out t) && t > 0) FitTotal(t);
                else status = "Wpisz docelową Δv w m/s.";
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("Mnoży ISP wszystkich grup o ten sam współczynnik – dokładne, bo Δv rośnie razem z ISP.");

            GUILayout.Space(10f);
            bool tm = GUILayout.Toggle(BalancerSettings.Telemetry, " Ekran telemetrii w locie (parametry, stopnie, wykres trajektorii, porównanie z poprzednim lotem)");
            if (tm != BalancerSettings.Telemetry) { BalancerSettings.Telemetry = tm; BalancerSettings.Save(); }
            if (BalancerSettings.Telemetry)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(20f);
                bool ru = GUILayout.Toggle(BalancerSettings.TelemetryRussian, " opisy po rosyjsku (jak w ЦУП)");
                if (ru != BalancerSettings.TelemetryRussian) { BalancerSettings.TelemetryRussian = ru; BalancerSettings.Save(); }
                bool f2 = GUILayout.Toggle(BalancerSettings.TelemetryOnF2, " zostaje po F2 (ukryty interfejs)");
                if (f2 != BalancerSettings.TelemetryOnF2) { BalancerSettings.TelemetryOnF2 = f2; BalancerSettings.Save(); }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                GUILayout.Space(20f);
                GUILayout.Label("Skala ekranu telemetrii: ×" + BalancerSettings.TelemetryScale.ToString("F2"), GUILayout.Width(200f));
                float ts = GUILayout.HorizontalSlider(BalancerSettings.TelemetryScale, 0.5f, 1.6f);
                ts = Mathf.Round(ts * 20f) / 20f;
                if (Math.Abs(ts - BalancerSettings.TelemetryScale) > 0.001f) { BalancerSettings.TelemetryScale = ts; BalancerSettings.Save(); }
                if (GUILayout.Button("1:1", GUILayout.Width(40f))) { BalancerSettings.TelemetryScale = 1f; BalancerSettings.Save(); }
                GUILayout.EndHorizontal();
            }
            bool fl = GUILayout.Toggle(BalancerSettings.FlightLog, " Zapisuj dziennik lotu (CSV, co sekundę: wysokość, prędkości, apocentrum, pochylenie, ciśnienie dynamiczne, temperatury, zdarzenia)");
            if (fl != BalancerSettings.FlightLog) { BalancerSettings.FlightLog = fl; BalancerSettings.Save(); }
            if (BalancerSettings.FlightLog)
                GUILayout.Label(string.IsNullOrEmpty(FlightLogger.CurrentFile)
                    ? "Dziennik zacznie się przy starcie. Pliki: GameData\\RSSBalancer\\PluginData\\Logs\\"
                    : "Ostatni dziennik: " + FlightLogger.CurrentFile);
        }

    }
}
