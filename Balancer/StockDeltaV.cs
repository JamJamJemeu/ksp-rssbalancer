using System.Collections.Generic;

namespace RSSBalancer
{
    /// <summary>Odczyt stockowych statystyk Δv/TWR/czasu pracy (te same, co w oknie Delta-V Stats w grze).</summary>
    public static class StockDeltaV
    {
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

        public static bool TotalVac(out double dv)
        {
            dv = 0.0;
            VesselDeltaV v = Current();
            if (v == null) return false;
            dv = v.TotalDeltaVVac;
            return dv > 0.0;
        }

        /// <summary>Δv (próżnia) tylko stage'ów o numerze ≥ minStage – np. bez silników statku nad rakietą.</summary>
        public static bool TotalVacFrom(int minStage, out double dv)
        {
            dv = 0.0;
            if (minStage <= 0) return TotalVac(out dv);
            VesselDeltaV v = Current();
            if (v == null || v.OperatingStageInfo == null) return false;
            foreach (DeltaVStageInfo s in v.OperatingStageInfo)
                if (s != null && s.stage >= minStage) dv += s.deltaVinVac;
            return dv > 0.0;
        }

        /// <summary>Δv (próżnia) stage'ów o numerze &lt; maxStage – z tej samej listy co <see cref="TotalVacFrom"/> (spójnie, bez TotalDeltaVVac).</summary>
        public static double VacBelow(int maxStage)
        {
            VesselDeltaV v = Current();
            if (v == null || v.OperatingStageInfo == null) return 0.0;
            double dv = 0.0;
            foreach (DeltaVStageInfo s in v.OperatingStageInfo)
                if (s != null && s.stage < maxStage) dv += s.deltaVinVac;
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
            VesselDeltaV v = Current();
            if (v == null) return false;
            dv = v.TotalDeltaVASL;
            return dv > 0.0;
        }

        /// <summary>Statystyki stopnia o numerze z listy stage'ów (jak w VAB).</summary>
        public static DeltaVStageInfo Stage(int stage)
        {
            VesselDeltaV v = Current();
            if (v == null || v.OperatingStageInfo == null) return null;

            foreach (DeltaVStageInfo s in v.OperatingStageInfo)
                if (s != null && s.stage == stage)
                    return s;

            return null;
        }

        /// <summary>TWR na poziomie morza w stage'u startowym (najwyższy numer na liście).</summary>
        public static double LiftoffTwr()
        {
            VesselDeltaV v = Current();
            if (v == null || v.OperatingStageInfo == null) return 0.0;

            DeltaVStageInfo best = null;
            foreach (DeltaVStageInfo s in v.OperatingStageInfo)
                if (s != null && (best == null || s.stage > best.stage))
                    best = s;

            return best != null ? best.TWRASL : 0.0;
        }
    }
}
