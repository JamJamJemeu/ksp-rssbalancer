using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8, zakładka Rakiety: wzorzec Energii.</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: Energia

        private static string eTB, eTC, eIspB, eIspC, ePropB, ePropC, eMass, eDryB, eDryC;
        private static int eMode = 0;
        private static readonly string[] EModes = { "Konstrukcja jak w oryginale", "Masa startowa", "Suwak" };
        private static float eDry = 0.3f;

        private static void EnergiaDefaults()
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            eTB = EnergiaTemplate.BoosterTime.ToString("F0", c);
            eTC = EnergiaTemplate.CoreTime.ToString("F0", c);
            eIspB = EnergiaTemplate.BoosterIspVac.ToString("F0", c);
            eIspC = EnergiaTemplate.CoreIspVac.ToString("F0", c);
            ePropB = EnergiaTemplate.BoosterProp.ToString("F0", c);
            ePropC = EnergiaTemplate.CoreProp.ToString("F1", c);
            eMass = EnergiaTemplate.LiftoffMass.ToString("F0", c);
            eDryB = EnergiaTemplate.BoosterDry.ToString("F0", c);
            eDryC = EnergiaTemplate.CoreDry.ToString("F1", c);
        }

        private void DrawEnergiaTab()
        {
            if (eTB == null) EnergiaDefaults();
            GUILayout.Label("Wzorzec Energia / Buran: boczne bloki A (RD-170, nafta) i rdzeń Ц (RD-0120, wodór) mają własne ISP. " +
                            "Dla każdego mod ustawia paliwo, ISP i ciąg tak, by masa paliwa, ISP w próżni i czas pracy były jak w oryginale.");

            SoyuzTemplate.Result id = SoyuzTemplate.Identify(groups);
            GUILayout.BeginVertical("box");
            if (id.ok)
            {
                GUILayout.Label("Bloki A:  " + id.boosters.Label + "  ·  teraz " + Sec(id.boosters.BurnTimeNow) + ", ISP " + Sec(id.boosters.ispVac) +
                                ", paliwo " + id.boosters.propMass.ToString("F0") + " / " + id.boosters.propCapacity.ToString("F0") + " t");
                GUILayout.Label("Rdzeń Ц:  " + id.core.Label + "  ·  teraz " + Sec(id.core.BurnTimeNow) + ", ISP " + Sec(id.core.ispVac) +
                                ", paliwo " + id.core.propMass.ToString("F0") + " / " + id.core.propCapacity.ToString("F0") + " t");
                GUILayout.Label(id.upper != null
                    ? "Orbiter (ОДУ):  " + id.upper.Label + "  ·  ISP " + Sec(id.upper.ispVac) + ", paliwo " + id.upper.propMass.ToString("F1") + " t (bez zmian)"
                    : "Silniki orbitera: nie znaleziono");
                GUILayout.Label("Masa startowa: teraz " + ShipMassNoClamps().ToString("F0") + " t · TWR na starcie: teraz " + Twr(CurrentTwr()));
            }
            else
            {
                GUILayout.Label(id.message);
            }
            GUILayout.EndVertical();

            GUILayout.Space(4f);
            GUILayout.Label("                                        Bloki A           Rdzeń Ц");
            Row3("Czas pracy od startu [s]:", ref eTB, ref eTC);
            Row3("ISP w próżni [s]:", ref eIspB, ref eIspC);
            Row3("Paliwo [t] (bloki razem):", ref ePropB, ref ePropC);
            GUILayout.Label("Masa pustych bloków i rdzenia:");
            eMode = GUILayout.Toolbar(eMode, EModes);
            if (eMode == 0)
                Row3("Konstrukcja bez paliwa [t]:", ref eDryB, ref eDryC);
            else if (eMode == 1)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Masa startowa (wspólny mnożnik):", GUILayout.Width(200f));
                eMass = GUILayout.TextField(eMass ?? "", 7, GUILayout.Width(80f));
                GUILayout.Label("t");
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label("Masa pustych zbiorników × (bloki i rdzeń): " + eDry.ToString("F2"));
                eDry = Slider(eDry, ModuleTankBalancer.MinDry, ModuleTankBalancer.MaxDry);
            }
            GUILayout.Label("Energia-Buran 1K1: bloki 143 s, rdzeń 466 s, ISP 338 / 454 s, paliwo 1228 / 704 t, konstrukcja 262 / 73 t, Buran ≈105 t, masa startowa 2375 t, TWR ≈ 1,48.");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Wartości Energii (1K1)")) EnergiaDefaults();
            GUI.enabled = id.ok && HighLogic.LoadedSceneIsEditor;
            if (GUILayout.Button("Oblicz i zastosuj")) RunEnergiaSolve();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (!HighLogic.LoadedSceneIsEditor)
                GUILayout.Label("Paliwo i zbiorniki da się zmieniać tylko w VAB.");

            GUILayout.Space(6f);
            GUILayout.BeginVertical("box");
            GUILayout.Label("Profil lotu jak w oryginale:\n" +
                            "• T+143 s – wyłączenie i odrzut bloków A (parami),\n" +
                            "• T+466 s – wyłączenie rdzenia na torze z perygeum ok. −10 km (rdzeń spada do oceanu),\n" +
                            "• kilkanaście sekund później – odłączenie orbitera,\n" +
                            "• w apogeum – impuls silników orbitera (ОДУ), który podnosi perygeum i daje orbitę.\n" +
                            "W MechJeb (PVG): orbita docelowa Pe −10 km / Ap ok. 150–160 km, Last Stage = stage odrzutu rdzenia.");
            GUILayout.EndVertical();
        }

        private static void Row3(string label, ref string a, ref string b)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(200f));
            a = GUILayout.TextField(a ?? "", 7, GUILayout.Width(80f));
            GUILayout.Space(30f);
            b = GUILayout.TextField(b ?? "", 7, GUILayout.Width(80f));
            GUILayout.EndHorizontal();
        }

        private void RunEnergiaSolve()
        {
            EnergiaTemplate.Targets t = new EnergiaTemplate.Targets { mode = (EnergiaTemplate.DryMode)eMode, dry = eDry };
            if (!TryNum(eTB, out t.tB) || !TryNum(eTC, out t.tC) || !TryNum(eIspB, out t.ispB) || !TryNum(eIspC, out t.ispC) ||
                !TryNum(ePropB, out t.propB) || !TryNum(ePropC, out t.propC) || (eMode == 1 && !TryNum(eMass, out t.mass)) ||
                (eMode == 0 && (!TryNum(eDryB, out t.dryB) || !TryNum(eDryC, out t.dryC) || t.dryB <= 0 || t.dryC <= 0)) ||
                t.tB <= 0 || t.tC <= t.tB || t.ispB <= 0 || t.ispC <= 0 || t.propB <= 0 || t.propC <= 0 || (eMode == 1 && t.mass <= 0))
            {
                status = "Wpisz poprawne wartości (rdzeń musi pracować dłużej niż bloki).";
                return;
            }

            Refresh();
            CelestialBody body = LaunchBody();
            double g = body != null ? body.gravParameter / (body.Radius * body.Radius) : 9.80665;
            EnergiaTemplate.Result r = EnergiaTemplate.Solve(groups, ShipMassNoClamps(), g, t);
            if (r.ok)
            {
                // Energia: mnożniki masy obejmują całą część (też masę z TweakScale itp.).
                foreach (EngineGroup g2 in new[] { r.id.boosters, r.id.core })
                {
                    foreach (ModuleTankBalancer tb in g2.tanks)
                        if (tb != null) tb.scaleWholePart = true;
                    foreach (Part p in g2.parts)
                        foreach (ModuleEngineBalancer eb in p.FindModulesImplementing<ModuleEngineBalancer>())
                            eb.scaleWholePart = true;
                }
                ApplyGroups(false);
                foreach (EngineGroup g2 in new[] { r.id.boosters, r.id.core })
                {
                    foreach (ModuleTankBalancer tb in g2.tanks) if (tb != null && tb.part != null) tb.part.UpdateMass();
                    foreach (Part p in g2.parts) if (p != null) p.UpdateMass();
                }
                EngineGroups.FillTanks(r.id.boosters);
                EngineGroups.FillTanks(r.id.core);
                ModuleEngineBalancer.NotifyEditor();
                Refresh();
            }
            status = r.message + (r.ok ? "\nZastosowano, zbiorniki bloków i rdzenia zatankowane do pełna." : "");
        }

        /// <summary>Masa statku bez klamer startowych [t] – z ciągu i TWR liczonych tak samo jak w całym modzie.</summary>
        private double ShipMassNoClamps()
        {
            CelestialBody body = LaunchBody();
            double twr = CurrentTwr();
            if (body == null || twr <= 0) return TotalMass();
            int launch = int.MinValue;
            foreach (EngineGroup g in groups) launch = Math.Max(launch, g.ignition);
            double thrust = 0;
            foreach (EngineGroup g in groups) if (g.ignition == launch) thrust += g.thrustAsl;
            return thrust / (twr * body.gravParameter / (body.Radius * body.Radius));
        }

    }
}
