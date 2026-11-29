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
            BeginSection("Wszystkie silniki statku naraz");
            GUILayout.Label("ISP ×: " + ispMult.ToString("F2"));
            ispMult = Slider(ispMult, ModuleEngineBalancer.MinIspMult, ModuleEngineBalancer.MaxIspMult);
            GUILayout.Space(4f);

            GUILayout.Label("Ciąg ×: " + thrustMult.ToString("F2"));
            thrustMult = Slider(thrustMult, ModuleEngineBalancer.MinThrustMult, ModuleEngineBalancer.MaxThrustMult);
            GUILayout.Space(8f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Zastosuj"))
            {
                SetAll(ispMult, thrustMult);
                ApplyGroups(false);
                status = "Zastosowano do całego statku.";
            }
            if (GUILayout.Button("Przywróć oryginał"))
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
            GUILayout.Label("„Przywróć oryginał” – ISP, ciąg i masa silników ×1, masa pustych zbiorników ×1 (paliwo zostaje).");
            EndSection();

            BeginSection("Δv i TWR");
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
            EndSection();

            GUILayout.Label("Ekrany w locie, dziennik i efekty (Krzyż Korolewa, gorące rozdzielenie): zakładka Ustawienia.");
        }
    }
}
