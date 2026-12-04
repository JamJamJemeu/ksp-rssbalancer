using System.Collections.Generic;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Odczyt stockowych statystyk Δv/TWR/czasu pracy (te same, co w oknie Delta-V Stats w grze).</summary>
    /// <summary>Kopia statystyk jednego stage'a z kalkulatora KSP (te same nazwy pól co DeltaVStageInfo).</summary>
    public class StageDv
    {
        public int stage;
        public double deltaVinVac, deltaVinASL, TWRASL, TWRVac, stageBurnTime;
    }

    /// <summary>
    /// Odczyt stockowych statystyk Δv/TWR/czasu pracy (te same, co w oknie Delta-V Stats w grze).
    /// 1.60.1: w locie KSP liczy Δv bez przerwy, stage po stage'u przez kilka klatek – odczyt w trakcie dawał sumy częściowe
    /// (Proton z Kvantem-2 na wyrzutni, 4.12.2026: 2936 → 6336 → 9935 → 10592 → brak, w kółko; „miganie” w zakładce Misja).
    /// Dlatego bierzemy z ostatnich 3 s najnowszy odczyt z pełną listą stage'ów (najwięcej stage'ów); przy zmianie stage'a statku
    /// historia jest czyszczona. Sumy liczymy z tej listy, nie z TotalDeltaVVac.
    /// </summary>
    public static class StockDeltaV
    {
        private class Sample { public float t; public List<StageDv> st; public double asl; }
        private static readonly List<Sample> hist = new List<Sample>();
        private static object histSrc;
        private static int histStage = int.MinValue, lastFrame = -1;
        private static List<StageDv> cur;

        public static VesselDeltaV Current()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                if (EditorLogic.fetch == null || EditorLogic.fetch.ship == null) return null;
                return EditorLogic.fetch.ship.vesselDeltaV;
            }

            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
                return FlightGlobals.ActiveVessel.VesselDeltaV;

            return null;
        }

        /// <summary>Pełna (ustabilizowana) lista stage'ów z Δv; null = brak danych.</summary>
        public static List<StageDv> Stages()
        {
            VesselDeltaV v = Current();
            if (v == null) { cur = null; return null; }
            if (Time.frameCount == lastFrame) return cur;
            lastFrame = Time.frameCount;
            float now = Time.realtimeSinceStartup;
            int stg = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.currentStage : int.MinValue;
            if (!ReferenceEquals(histSrc, v) || stg != histStage) { hist.Clear(); histSrc = v; histStage = stg; }
            List<DeltaVStageInfo> live = v.OperatingStageInfo;
            if (live != null && live.Count > 0)
            {
                var copy = new List<StageDv>(live.Count);
                foreach (DeltaVStageInfo s in live)
                    if (s != null) copy.Add(new StageDv { stage = s.stage, deltaVinVac = s.deltaVinVac, deltaVinASL = s.deltaVatASL, TWRASL = s.TWRASL, TWRVac = s.TWRVac, stageBurnTime = s.stageBurnTime });
                hist.Add(new Sample { t = now, st = copy });
            }
            hist.RemoveAll(h => now - h.t > 3f);
            Sample best = null;
            foreach (Sample h in hist) if (best == null || h.st.Count >= best.st.Count) best = h;
            cur = best != null ? best.st : null;
            return cur;
        }

        public static bool TotalVac(out double dv)
        {
            dv = 0.0;
            List<StageDv> l = Stages();
            if (l == null) return false;
            foreach (StageDv s in l) dv += s.deltaVinVac;
            return dv > 0.0;
        }

        /// <summary>Δv (próżnia) tylko stage'ów o numerze ≥ minStage – np. bez silników statku nad rakietą.</summary>
        public static bool TotalVacFrom(int minStage, out double dv)
        {
            dv = 0.0;
            List<StageDv> l = Stages();
            if (l == null) return false;
            foreach (StageDv s in l) if (s.stage >= minStage) dv += s.deltaVinVac;
            return dv > 0.0;
        }

        /// <summary>Δv (próżnia) stage'ów o numerze &lt; maxStage – z tej samej listy co <see cref="TotalVacFrom"/>.</summary>
        public static double VacBelow(int maxStage)
        {
            List<StageDv> l = Stages();
            if (l == null) return 0.0;
            double dv = 0.0;
            foreach (StageDv s in l) if (s.stage < maxStage) dv += s.deltaVinVac;
            return dv;
        }

        /// <summary>
        /// Własny szacunek Δv statku nad rakietą (bez stockowego kalkulatora): części, które nie odpadają w stage'ach ≥ lastStage,
        /// ich masa, paliwo silników statku i ISP próżniowe (średnie ważone ciągiem) → wzór Ciołkowskiego.
        /// </summary>
        public static double ShipEstimate(Vessel v, int lastStage, out string info)
        {
            info = "";
            if (v == null || v.parts == null) return 0.0;
            List<Part> ship = new List<Part>();
            foreach (Part p in v.parts)
                if (p != null && EngineGroups.JettisonStage(p) < lastStage) ship.Add(p);
            double m0 = 0.0, thrust = 0.0, thrustIsp = 0.0;
            HashSet<string> props = new HashSet<string>();
            foreach (Part p in ship)
            {
                m0 += p.mass + p.GetResourceMass();
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                {
                    if (e == null || e.maxThrust <= 0 || e.atmosphereCurve == null || e.propellants == null) continue;
                    double isp = e.atmosphereCurve.Evaluate(0f);
                    if (isp <= 0) continue;
                    double t = e.maxThrust * e.thrustPercentage / 100.0;
                    thrust += t; thrustIsp += t / isp;
                    foreach (Propellant pr in e.propellants)
                        if (pr != null && pr.name != "ElectricCharge") props.Add(pr.name);
                }
            }
            if (thrust <= 0 || m0 <= 0) { info = "statek bez silników"; return 0.0; }
            double ispAvg = thrust / thrustIsp, prop = 0.0;
            foreach (Part p in ship)
                foreach (PartResource r in p.Resources)
                    if (r != null && r.info != null && props.Contains(r.resourceName)) prop += r.amount * r.info.density;
            if (prop <= 0 || prop >= m0) { info = "statek bez paliwa"; return 0.0; }
            info = "masa " + m0.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " t, paliwo " + prop.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                   " t, ISP " + ispAvg.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " s";
            return ispAvg * 9.80665 * System.Math.Log(m0 / (m0 - prop));
        }

        public static bool TotalAsl(out double dv)
        {
            dv = 0.0;
            List<StageDv> l = Stages();
            if (l == null) return false;
            foreach (StageDv s in l) dv += s.deltaVinASL;
            return dv > 0.0;
        }

        /// <summary>Statystyki stopnia o numerze z listy stage'ów (jak w VAB).</summary>
        public static StageDv Stage(int stage)
        {
            List<StageDv> l = Stages();
            if (l == null) return null;
            foreach (StageDv s in l) if (s.stage == stage) return s;
            return null;
        }

        /// <summary>TWR na poziomie morza w stage'u startowym (najwyższy numer na liście).</summary>
        public static double LiftoffTwr()
        {
            List<StageDv> l = Stages();
            if (l == null) return 0.0;
            StageDv best = null;
            foreach (StageDv s in l) if (best == null || s.stage > best.stage) best = s;
            return best != null ? best.TWRASL : 0.0;
        }
    }

    /// <summary>Próbkuje listę stage'ów KSP co klatkę, żeby <see cref="StockDeltaV.Stages"/> miał z czego wybrać pełny odczyt.</summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class StockDeltaVSampler : MonoBehaviour
    {
        private void Update()
        {
            if (HighLogic.LoadedSceneIsFlight || HighLogic.LoadedSceneIsEditor) StockDeltaV.Stages();
        }
    }
}
