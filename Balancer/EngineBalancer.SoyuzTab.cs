using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8, zakładka Rakiety: wzorzec Sojuza.</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: Sojuz

        private void DrawSoyuzTab()
        {
            GUILayout.Label("Wzorzec R-7 / Sojuz: wspólne ISP dla bocznych bloków i rdzenia (jak RD-107A/RD-108A), osobny ciąg dla każdego – tak, by czasy pracy i TWR zgadzały się z oryginałem.");

            SoyuzTemplate.Result id = SoyuzTemplate.Identify(groups);
            GUILayout.BeginVertical("box");
            if (id.ok)
            {
                GUILayout.Label("Boczne bloki:  " + id.boosters.Label + "  ·  teraz " + Sec(id.boosters.BurnTimeNow) + ", ISP " + Sec(id.boosters.ispVac) + " (oryg. ≈320 s)");
                GUILayout.Label("Rdzeń:  " + id.core.Label + "  ·  teraz " + Sec(id.core.BurnTimeNow) + ", ISP " + Sec(id.core.ispVac) + " (oryg. ≈320 s)");
                GUILayout.Label(id.upper != null
                    ? "III stopień:  " + id.upper.Label + "  ·  teraz " + Sec(id.upper.BurnTimeNow) + ", ISP " + Sec(id.upper.ispVac) + " (oryg. 326–359 s)"
                    : "III stopień: nie znaleziono");
                GUILayout.Label("TWR na starcie: teraz " + Twr(CurrentTwr()));
            }
            else
            {
                GUILayout.Label(id.message);
            }
            GUILayout.EndVertical();

            GUILayout.Space(4f);
            Field("Czas pracy bocznych bloków:", ref sBooster, "s");
            Field("Czas pracy rdzenia (od startu):", ref sCore, "s");
            Field("TWR na starcie:", ref sTwr, "");
            GUILayout.BeginHorizontal();
            BalancerSettings.DoUpper = GUILayout.Toggle(BalancerSettings.DoUpper, " III stopień, czas pracy:", GUILayout.Width(230f));
            sUpper = GUILayout.TextField(sUpper ?? "", 6, GUILayout.Width(60f));
            GUILayout.Label("s");
            GUILayout.EndHorizontal();
            GUILayout.Label("Sojuz-2: bloki 118 s, rdzeń 286 s, III stopień 270 s (2.1b) / 250 s (2.1a), TWR ≈ 1,35.");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Wartości Sojuza-2"))
            {
                BalancerSettings.BoosterTime = SoyuzTemplate.BoosterTime;
                BalancerSettings.CoreTime = SoyuzTemplate.CoreTime;
                BalancerSettings.LiftoffTwr = SoyuzTemplate.LiftoffTwr;
                BalancerSettings.UpperTime = SoyuzTemplate.UpperTime;
                BalancerSettings.Save();
                LoadSoyuzFields();
            }
            GUI.enabled = id.ok;
            if (GUILayout.Button("Oblicz i zastosuj"))
                RunSoyuzSolve();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            if (HighLogic.LoadedSceneIsEditor && id.ok) DrawSoyuzTanks(id);
            DrawFlightOptions();
        }

        private static float sDry = 1f, sUpperFuel = 1f;
        private static bool sTanksInit;

        private void DrawSoyuzTanks(SoyuzTemplate.Result id)
        {
            if (!sTanksInit)
            {
                sTanksInit = true;
                if (id.core.tanks.Count > 0) sDry = id.core.appliedDry;
                if (id.upper != null && id.upper.tanks.Count > 0) sUpperFuel = id.upper.appliedFuel;
            }

            GUILayout.Space(8f);
            GUILayout.BeginVertical("box");
            GUILayout.Label("Zbiorniki – więcej Δv bez zmiany czasów pracy");

            GUILayout.Label("Masa pustych zbiorników × (bloki, rdzeń, III stopień): " + sDry.ToString("F2"));
            sDry = Slider(sDry, ModuleTankBalancer.MinDry, ModuleTankBalancer.MaxDry);

            if (id.upper != null && id.upper.tanks.Count > 0)
            {
                GUILayout.Label("Paliwo III stopnia ×: " + sUpperFuel.ToString("F2") + "   (Blok I Sojuza-2 ma ok. 25 t paliwa; teraz " +
                                (id.upper.propMass * sUpperFuel / Math.Max(0.01f, id.upper.appliedFuel)).ToString("F1") + " t)");
                sUpperFuel = Slider(sUpperFuel, ModuleTankBalancer.MinFuel, ModuleTankBalancer.MaxFuel);
            }

            double vac;
            GUILayout.Label("Δv statku (próżnia): " + (StockDeltaV.TotalVac(out vac) ? Ms(vac) : "–") + "  – porównaj z zakładką Misja.");

            if (GUILayout.Button("Zastosuj zbiorniki i przelicz Sojuza"))
            {
                foreach (EngineGroup g in new[] { id.boosters, id.core, id.upper })
                    if (g != null && g.tanks.Count > 0) g.dry = sDry;
                if (id.upper != null && id.upper.tanks.Count > 0) id.upper.fuel = sUpperFuel;

                ApplyGroups(false);
                Refresh();
                RunSoyuzSolve();
            }
            GUILayout.Label("Po zmianie zbiorników mod od razu przelicza ISP i ciąg, żeby czasy pracy i TWR zostały jak w Sojuzie.");
            GUILayout.EndVertical();
        }

        private void RunSoyuzSolve()
        {
            double tb, tc, twr, tu;
            if (!TryNum(sBooster, out tb) || !TryNum(sCore, out tc) || !TryNum(sTwr, out twr) || tb <= 0 || tc <= 0 || twr <= 0)
            {
                status = "Wpisz poprawne czasy pracy i TWR.";
                return;
            }
            if (tc <= tb)
            {
                status = "Rdzeń musi pracować dłużej niż boczne bloki.";
                return;
            }
            if (!TryNum(sUpper, out tu) || tu <= 0) tu = SoyuzTemplate.UpperTime;

            BalancerSettings.BoosterTime = tb;
            BalancerSettings.CoreTime = tc;
            BalancerSettings.LiftoffTwr = twr;
            BalancerSettings.UpperTime = tu;
            BalancerSettings.Save();

            Refresh();
            SoyuzTemplate.Result r = SoyuzTemplate.Solve(groups, CurrentTwr(), tb, tc, twr, BalancerSettings.DoUpper, tu);
            if (r.ok) ApplyGroups(false);
            status = r.message + (r.ok ? "\nZastosowano. Liczby w stockowym oknie Delta-V odświeżą się za chwilę." : "");
        }

        private void DrawFlightOptions()
        {
            GUILayout.Space(10f);
            GUILayout.BeginVertical("box");
            GUILayout.Label("W locie (działa automatycznie, gdy mod rozpozna układ Sojuza)");

            bool changed = false;

            bool kc = GUILayout.Toggle(BalancerSettings.KorolevCross, " Krzyż Korolewa – bloki odchylają się ogonem i odpadają na boki");
            if (kc != BalancerSettings.KorolevCross) { BalancerSettings.KorolevCross = kc; changed = true; }

            if (BalancerSettings.KorolevCross)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("   Siła: " + BalancerSettings.KorolevStrength.ToString("F1"), GUILayout.Width(90f));
                float ks = Mathf.Round(GUILayout.HorizontalSlider(BalancerSettings.KorolevStrength, 0f, 3f) * 10f) / 10f;
                if (!Mathf.Approximately(ks, BalancerSettings.KorolevStrength)) { BalancerSettings.KorolevStrength = ks; changed = true; }
                GUILayout.EndHorizontal();
            }

            GUILayout.BeginHorizontal();
            bool hs = GUILayout.Toggle(BalancerSettings.HotStaging, " Gorące rozdzielenie – zapłon III stopnia", GUILayout.Width(280f));
            if (hs != BalancerSettings.HotStaging) { BalancerSettings.HotStaging = hs; changed = true; }
            sLead = GUILayout.TextField(sLead ?? "", 4, GUILayout.Width(40f));
            GUILayout.Label("s przed końcem");
            GUILayout.EndHorizontal();
            double lead;
            if (TryNum(sLead, out lead) && lead > 0 && lead <= 10 && !Mathf.Approximately((float)lead, BalancerSettings.HotStagingLead))
            {
                BalancerSettings.HotStagingLead = (float)lead;
                changed = true;
            }

            bool ac = GUILayout.Toggle(BalancerSettings.AutoCoreSeparation, " Sam odrzuć rdzeń po jego wypaleniu (wyłącz, jeśli staging robi MechJeb)");
            if (ac != BalancerSettings.AutoCoreSeparation) { BalancerSettings.AutoCoreSeparation = ac; changed = true; }

            bool tl = GUILayout.Toggle(BalancerSettings.Timeline, " Oś czasu lotu w porównaniu z oryginałem");
            if (tl != BalancerSettings.Timeline) { BalancerSettings.Timeline = tl; changed = true; }

            GUILayout.EndVertical();

            if (changed) BalancerSettings.Save();
        }

    }
}
