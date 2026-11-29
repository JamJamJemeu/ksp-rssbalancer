using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: plan zejścia z orbity (chwila impulsu z orbity Keplera).</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ plan zejścia z orbity
        // Zamiast „łapać” okno siteangle w locie (przy dużym przyspieszeniu czasu jedna klatka fizyki to setki
        // sekund i okno 14° po prostu się przeskakuje) liczymy z orbity Keplera chwilę impulsu z góry.

        private double planUT = double.NaN, planXr = double.NaN, nextPlan, planSun;
        private double warpGuardUT = double.NegativeInfinity;
        private string warpGuardName = "";

        /// <summary>Najbliższy przewidywalny moment lotu (UT), przed którym trzeba zwolnić czas: impuls hamujący z planu,
        /// impuls manewru orbitalnego, wejście w atmosferę. NaN = nic w zasięgu.</summary>
        private double NextFlightEvent(out string name)
        {
            name = ""; double best = double.NaN, now = Planetarium.GetUniversalTime();
            if (vessel == null) return best;
            CelestialBody b = vessel.mainBody;
            double atmTop = b.atmosphere ? b.atmosphereDepth : 0;
            if (!double.IsNaN(launchHoldUT) && !double.IsPositiveInfinity(launchHoldUT) && launchHoldUT > now) { best = launchHoldUT; name = "okno startowe"; }
            if (!double.IsNaN(planUT) && !burnOn && planUT > now && vessel.orbit.PeA > atmTop && (double.IsNaN(best) || planUT < best)) { best = planUT; name = "impuls hamujący"; }
            if (mph != MPh.None && mph != MPh.Done && !IsBurnPhase(mph) && !double.IsNaN(mBurnUT) && mBurnUT > now && (double.IsNaN(best) || mBurnUT < best))
            { best = mBurnUT; name = "impuls manewru (" + ManeuverInfo + ")"; }
            if (b.atmosphere && vessel.altitude > atmTop && vessel.orbit.PeA < atmTop)
            {
                double t = NextDescentToRadius(vessel.orbit, now, b.Radius + atmTop);
                if (!double.IsNaN(t) && t > now && (double.IsNaN(best) || t < best)) { best = t; name = "granica atmosfery"; }
            }
            return best;
        }

        // Przyspieszenie czasu (także ręczne) przed momentem lotu: przy dużym warpie oddajemy hamowanie stockowemu WarpTo
        // (zwalnia stopniowo – nagłe zrzucenie z ×100 000 psuło orbitę, loty 19.11 22:11 i 23:14), < 20 s – stop.
        // Lot 24.11 17:26: przy starcie impulsu ОДУ-1 trwało przyspieszenie, a osłona (1.39.4) wołała WarpTo(następny moment −30 s)
        // – czyli PRZYSPIESZAŁA do wejścia w atmosferę; impuls na szynach nie działa, ОДУ odpaliły się 9 min za późno
        // (Pe 116 km zamiast 251). Teraz osłona tylko ZWALNIA: zmniejsza stopień tak, żeby do momentu zostało ≥ 15 s
        // czasu rzeczywistego (płynnie; natychmiast tylko, gdy inaczej doleciałaby w < 50 klatek), < 20 s – stop.
        // W trakcie impulsu, spalania i odejścia od rdzenia przyspieszenia nie ma wcale (symulacja: zawsze stop ~20 s przed).
        /// <summary>Warp zlecony przez program (stockowe WarpTo samo zwalnia przed celem) – osłona go nie przycina.</summary>
        private double progWarpUT = double.NaN;
        private void ProgWarpTo(double ut) { progWarpUT = ut; TimeWarp.fetch.WarpTo(ut); }

        private void WarpEventGuard()
        {
            if (TimeWarp.CurrentRateIndex == 0) { progWarpUT = double.NaN; return; }
            if ((mph != MPh.None && mph != MPh.Done && IsBurnPhase(mph)) || burnOn || sepOn || RendezvousBurning || BlockBurning)
            {
                TimeWarp.SetRate(0, true);
                if (warpGuardName != "burn") { warpGuardName = "burn"; FlightLogger.Event("Przyspieszenie zatrzymane – trwa impuls/manewr"); }
                LastMessage = "Przyspieszenie zatrzymane: trwa impuls.";
                return;
            }
            if (TimeWarp.WarpMode != TimeWarp.Modes.HIGH) return;
            string name; double ev = NextFlightEvent(out name);
            if (double.IsNaN(ev)) return;
            double now = Planetarium.GetUniversalTime(), tin = ev - now;
            string key = name + ev.ToString("F0");
            // warp programu kończy się przed tym momentem – stockowe WarpTo samo zwolni, nie przeszkadzamy (bez „szarpania”)
            if (!double.IsNaN(progWarpUT) && progWarpUT > now && progWarpUT <= ev - 10 && tin >= 20) return;
            if (tin < 20)
            {
                TimeWarp.SetRate(0, TimeWarp.CurrentRate * TimeWarp.fixedDeltaTime * 50 > tin);
                if (warpGuardName != key) { warpGuardName = key; FlightLogger.Event("Przyspieszenie zatrzymane – za " + tin.ToString("F0", Inv) + " s " + name); }
                LastMessage = "Przyspieszenie zatrzymane: za " + tin.ToString("F0") + " s " + name + ".";
                return;
            }
            float[] rates = TimeWarp.fetch != null ? TimeWarp.fetch.warpRates : null;
            if (rates == null) return;
            int idx = TimeWarp.CurrentRateIndex, allowed = idx;
            while (allowed > 0 && rates[allowed] * 15.0 > tin) allowed--;
            if (allowed < idx)
            {
                bool instant = TimeWarp.CurrentRate * TimeWarp.fixedDeltaTime * 50 > tin;
                TimeWarp.SetRate(allowed, instant);
                if (Math.Abs(warpGuardUT - ev) > 1) { warpGuardUT = ev; FlightLogger.Event("Przyspieszenie: zwalniam przed – " + name + " (za " + KSPUtil.PrintTimeCompact(tin, false) + ")"); }
                LastMessage = "Zwalniam przyspieszenie: za " + KSPUtil.PrintTimeCompact(tin, false) + " " + name + ".";
            }
        }

        private string loggedPlan = "";
        private void LogPlanInfo()
        {
            if (string.IsNullOrEmpty(PlanInfo) || PlanInfo == "przeliczam…") return;
            // do logu tylko gdy zmienił się sens (bez odliczania „impuls za …”)
            string key = PlanInfo.StartsWith("impuls za") ? "plan:" + (double.IsNaN(planUT) ? "-" : planUT.ToString("F0")) : PlanInfo;
            if (key == loggedPlan) return;
            loggedPlan = key;
            FlightLogger.Event("Plan zejścia: " + PlanInfo);
        }
        private double planMaxXrLeft = 1000, planMinEntryMet = 0;
        private double planAngle = 185, planMaxXr = 1000, planApA = double.NaN, planPeA = double.NaN;
        public bool RequireDaylight;
        public void Replan() { planUT = double.NaN; nextPlan = 0; planApA = double.NaN; PlanInfo = "przeliczam…"; }

        /// <summary>Wysokość Słońca nad horyzontem w miejscu lądowania w chwili ut (stopnie).</summary>
        private double SunElevationAtSite(CelestialBody b, double ut)
        {
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            if (sun == null || sun == b) return 90;
            double now = Planetarium.GetUniversalTime();
            double dLon = b.rotates && b.rotationPeriod > 0 ? 360.0 * (ut - now) / b.rotationPeriod : 0;
            Vector3d siteUp = (b.GetWorldSurfacePosition(siteLat, siteLon + dLon, 0) - b.position).normalized;
            Vector3d toSun = (sun.position - b.position).normalized;      // przez kilka dób kierunek Słońca prawie stały
            return 90 - Vector3d.Angle(siteUp, toSun);
        }
        public string PlanInfo = "";
        public string SiteInfo
        {
            get
            {
                if (!Active || !siteSet || vessel == null) return "";
                double a = SiteAngle(false), x = SiteAngle(true);
                return "miejsce lądowania: " + a.ToString("F1") + "° przed statkiem, odejście boczne " + x.ToString("F0") + " km";
            }
        }

        private double DeorbitIn()
        {
            double now = Planetarium.GetUniversalTime();
            // plan „zamrażamy” na ostatnie 10 min przed impulsem i do 10 min po nim (żeby warunek „<= 0” był stabilny)
            bool locked = !double.IsNaN(planUT) && now > planUT - 600 && now < planUT + 600;
            // plan fizyczny jest kosztowny – liczymy go raz, a ponownie tylko gdy orbita się zmieni albo plan minął
            bool orbitChanged = vessel != null && vessel.orbit != null && (double.IsNaN(planApA) || Math.Abs(vessel.orbit.ApA - planApA) > 500 || Math.Abs(vessel.orbit.PeA - planPeA) > 500);
            bool need = entryRangeKm > 0 ? (double.IsNaN(planUT) || orbitChanged || planUT < now - 600) && Time.realtimeSinceStartup > nextPlan : Time.realtimeSinceStartup > nextPlan;
            if (!locked && need)
            {
                nextPlan = Time.realtimeSinceStartup + (entryRangeKm > 0 ? 20f : 5f);
                PlanDeorbit();
                if (vessel != null && vessel.orbit != null) { planApA = vessel.orbit.ApA; planPeA = vessel.orbit.PeA; }
            }
            return double.IsNaN(planUT) ? double.NaN : planUT - now;
        }

        private Vector3d PosAt(Orbit o, CelestialBody b, double ut) { return o.getPositionAtUT(ut) - b.position; }

        private double AngleAt(Orbit o, CelestialBody b, double ut, bool xr)
        {
            Vector3d r = PosAt(o, b, ut), r2 = PosAt(o, b, ut + 1);
            Vector3d h = Vector3d.Cross(r, r2 - r).normalized;
            return SiteGeometry(b, r, h, ut + siteLead, xr);
        }

        // ---- planowanie impulsu fizycznie (od wersji 1.30): dla każdej chwili impulsu liczymy orbitę po impulsie
        // (Δv wstecz do perygeum deorbitPeri), punkt wejścia (entryAlt) z obrotem Ziemi i odległość od niego do
        // lotniska po powierzchni. Impuls wtedy, gdy ta odległość = entryRange. Dawniej był stały kąt „deorbitAngle”,
        // dobierany na oko do jednej orbity – przy innej wysokości orbity trafiał gdzie indziej.
        private double entryRangeKm, deorbitPeriKm = 30, entryAltKm = 120, planDv = double.NaN, planDist = double.NaN, planEntryUT = double.NaN;

        private void GroundLL(Orbit n, CelestialBody b, double ut, out double lat, out double lon)
        {
            Vector3d w = n.getPositionAtUT(ut);
            lat = b.GetLatitude(w); lon = b.GetLongitude(w);
            if (b.rotates && b.rotationPeriod > 0) lon -= 360.0 * (ut - Planetarium.GetUniversalTime()) / b.rotationPeriod;
        }

        private readonly Orbit predOrbit = new Orbit();
        private bool PredictEntry(Orbit o, CelestialBody b, double tb, out double distKm, out double xrKm, out double tI, out double dv)
        {
            distKm = xrKm = tI = dv = double.NaN;
            Vector3d p = o.getRelativePositionAtUT(tb), v = o.getOrbitalVelocityAtUT(tb), vn = v.normalized;
            double targetPe = b.Radius + deorbitPeriKm * 1000;
            Orbit n = predOrbit;
            n.UpdateFromStateVectors(p, v, b, tb);
            double lo = 0, hi = 800;
            if (n.PeR <= targetPe) hi = 0;
            else for (int i = 0; i < 18; i++) { double m = 0.5 * (lo + hi); n.UpdateFromStateVectors(p, v - vn * m, b, tb); if (n.PeR > targetPe) lo = m; else hi = m; }
            dv = hi;
            n.UpdateFromStateVectors(p, v - vn * dv, b, tb);
            tI = NextDescentToRadius(n, tb, b.Radius + entryAltKm * 1000);
            if (double.IsNaN(tI)) return false;
            double lat1, lon1, lat2, lon2, trk, brg;
            GroundLL(n, b, tI, out lat1, out lon1); GroundLL(n, b, tI + 10, out lat2, out lon2);
            GreatCircle(lat1, lon1, lat2, lon2, out trk);
            double ang = GreatCircle(lat1, lon1, siteLat, siteLon, out brg);
            double rel = ((brg - trk + 540) % 360) - 180;
            xrKm = Math.Asin(Math.Max(-1, Math.Min(1, Math.Sin(ang) * Math.Sin(rel * Math.PI / 180)))) * b.Radius / 1000;   // + = lotnisko w prawo
            distKm = ang * b.Radius / 1000;
            if (Math.Abs(rel) > 90) distKm = -distKm;          // lotnisko za plecami
            return true;
        }

        private double EngineThrustKN()
        {
            double t = 0;
            foreach (Part pp in vessel.parts)
                foreach (ModuleEngines e in pp.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited && !e.flameout) t += e.maxThrust;
            return t;
        }

        /// <summary>Odejście boczne ze znakiem (+ = lotnisko w prawo) w limicie: w prawo maxCrossRange, w lewo maxCrossRangeLeft.</summary>
        private bool XrOk(double xr) { return xr >= 0 ? xr <= planMaxXr : -xr <= planMaxXrLeft; }
        private static string XrText(double xr) { return Math.Abs(xr).ToString("F0", Inv) + " km " + (xr >= 0 ? "w prawo" : "w lewo"); }

        private void PlanDeorbitPhysical()
        {
            planUT = double.NaN; planXr = double.NaN;
            Orbit o = vessel.orbit; CelestialBody b = vessel.mainBody;
            if (o.eccentricity >= 1 || o.PeA < (b.atmosphere ? b.atmosphereDepth : 0)) { PlanInfo = "orbita nie jest zamknięta nad atmosferą"; return; }
            double incl = o.inclination > 90 ? 180 - o.inclination : o.inclination;
            double reachDeg = incl + Math.Max(planMaxXr, planMaxXrLeft) / (b.Radius / 1000) * 180 / Math.PI;
            if (reachDeg < Math.Abs(siteLat))
            {
                PlanInfo = "nachylenie orbity " + o.inclination.ToString("F1") + "° – orbita nigdy nie przechodzi bliżej niż " + ((Math.Abs(siteLat) - incl) * b.Radius / 1000 * Math.PI / 180).ToString("F0") +
                           " km od lotniska (szer. " + siteLat.ToString("F1") + "°); potrzeba nachylenia ≥ " + (Math.Abs(siteLat) - Math.Max(planMaxXr, planMaxXrLeft) / (b.Radius / 1000) * 180 / Math.PI).ToString("F1") + "° (1K1: 51,6°)";
                return;
            }
            double now = Planetarium.GetUniversalTime(), step = 30, horizon = 6 * 86400;
            double bestXr = double.MaxValue; int nightSkips = 0, earlySkips = 0;
            double launchUT = vessel.missionTime > 0 ? now - vessel.missionTime : double.NaN;
            double tPrev = double.NaN, dPrev = double.NaN;
            for (double t = now + 120; t < now + horizon; t += step)
            {
                double a = AngleAt(o, b, t, false);
                if (a < 30 || a > 270) { tPrev = double.NaN; continue; }   // lotnisko daleko – szybki odsiew
                double d, xr, tI, dv;
                if (!PredictEntry(o, b, t, out d, out xr, out tI, out dv)) { tPrev = double.NaN; continue; }
                if (!double.IsNaN(tPrev) && dPrev > entryRangeKm && d <= entryRangeKm && d > 0)
                {
                    double lo = tPrev, hi = t;
                    for (int i = 0; i < 12; i++) { double m = 0.5 * (lo + hi), dm, xm, tm, vm; if (PredictEntry(o, b, m, out dm, out xm, out tm, out vm) && dm > entryRangeKm) lo = m; else hi = m; }
                    PredictEntry(o, b, hi, out d, out xr, out tI, out dv);
                    if (Math.Abs(xr) < bestXr) bestXr = Math.Abs(xr);
                    bool early = planMinEntryMet > 0 && !double.IsNaN(launchUT) && tI - launchUT < planMinEntryMet;
                    if (early && XrOk(xr)) earlySkips++;
                    if (!early && XrOk(xr))
                    {
                        double tLand = tI + 1900;
                        double sunEl = SunElevationAtSite(b, tLand);
                        if (!RequireDaylight || sunEl >= 10)
                        {
                            double thr = EngineThrustKN();
                            double half = thr > 1 ? 0.5 * dv * vessel.totalMass / thr : 0;
                            planUT = hi - half; planXr = xr; planSun = sunEl; planDv = dv; planDist = d; planEntryUT = tI;
                            break;
                        }
                        nightSkips++;
                    }
                }
                tPrev = t; dPrev = d;
            }
            if (double.IsNaN(planUT))
                PlanInfo = nightSkips > 0 && bestXr <= planMaxXr
                    ? "brak okna w dzień w 6 dobach – " + nightSkips + " przelotów pasowało (odejście ≥ " + bestXr.ToString("F0") + " km), ale lądowanie wypadało przy Słońcu < 10°; wyłącz „lądowanie w dzień” albo startuj w oknie startowym"
                    : "brak okna w 6 dób (najmniejsze odejście boczne " + (bestXr < 1e9 ? bestXr.ToString("F0") : "?") + " km; limit w prawo " + planMaxXr.ToString("F0") + ", w lewo " + planMaxXrLeft.ToString("F0") + " km)";
            else
                PlanInfo = "impuls za " + KSPUtil.PrintTimeCompact(planUT - now, false) + ", Δv " + planDv.ToString("F0") + " m/s, wejście (" + entryAltKm.ToString("F0") + " km) " +
                           planDist.ToString("F0") + " km od lotniska, odejście boczne " + XrText(planXr) + (planMinEntryMet > 0 && !double.IsNaN(launchUT) ? ", wejście T+" + KSPUtil.PrintTimeCompact(planEntryUT - launchUT, false) + (earlySkips > 0 ? " (pominięto " + earlySkips + " wcześniejszy przelot – minEntryMET)" : "") : "") + ", Słońce przy lądowaniu " + planSun.ToString("F0") + "° (" +
                           (planSun >= 10 ? "dzień" : planSun > -6 ? "zmierzch/świt" : "noc") + ")" + (nightSkips > 0 ? ", pominięto " + nightSkips + " nocnych przelotów" : "");
        }

        private void PlanDeorbit()
        {
            if (entryRangeKm > 0 && siteSet && vessel != null && vessel.orbit != null) { PlanDeorbitPhysical(); return; }
            planUT = double.NaN; planXr = double.NaN;
            if (!siteSet || vessel == null || vessel.orbit == null) { PlanInfo = "brak miejsca lądowania w programie"; return; }
            Orbit o = vessel.orbit; CelestialBody b = vessel.mainBody;
            if (o.eccentricity >= 1 || o.PeA < 0) { PlanInfo = "orbita nie jest zamknięta"; return; }
            double now = Planetarium.GetUniversalTime(), step = 20, horizon = 6 * 86400;
            double tPrev = now + 30, aPrev = AngleAt(o, b, tPrev, false);
            double bestXr = double.MaxValue;
            int nightSkips = 0;
            for (double t = tPrev + step; t < now + horizon; t += step)
            {
                double a = AngleAt(o, b, t, false);
                // kąt do miejsca maleje w miarę lotu; przejście przez planAngle (bez skoku 0↔360)
                if (aPrev > planAngle && a <= planAngle && aPrev - a < 90)
                {
                    double lo = t - step, hi = t;
                    for (int i = 0; i < 20; i++) { double m = 0.5 * (lo + hi); if (AngleAt(o, b, m, false) > planAngle) lo = m; else hi = m; }
                    double xr = AngleAt(o, b, hi, true);
                    if (xr < bestXr) bestXr = xr;
                    if (xr <= planMaxXr)
                    {
                        double sunEl = SunElevationAtSite(b, hi + siteLead);
                        if (!RequireDaylight || sunEl >= 10) { planUT = hi; planXr = xr; planSun = sunEl; break; }
                        nightSkips++;
                    }
                }
                tPrev = t; aPrev = a;
            }
            if (double.IsNaN(planUT))
                PlanInfo = "brak okna w 6 dób (najmniejsze odejście boczne " + (bestXr < 1e9 ? bestXr.ToString("F0") : "?") + " km > " + planMaxXr.ToString("F0") + ")" +
                           (nightSkips > 0 ? ", pominięto " + nightSkips + " nocnych" : "");
            else
                PlanInfo = "impuls za " + KSPUtil.PrintTimeCompact(planUT - now, false) + ", odejście boczne " + planXr.ToString("F0") + " km, Słońce nad lotniskiem przy lądowaniu " +
                           planSun.ToString("F0") + "° (" + (planSun >= 10 ? "dzień" : planSun > -6 ? "zmierzch/świt" : "noc") + ")" + (nightSkips > 0 ? ", pominięto " + nightSkips + " nocnych przelotów" : "");
        }

        private static int Running_(EngineGroup g, Vessel v)
        {
            if (g == null) return 0;
            int n = 0;
            foreach (Part p in g.parts)
            {
                if (p == null || p.vessel != v) continue;
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited && !e.flameout && e.finalThrust > 0.01f) { n++; break; }
            }
            return n;
        }

        private static double Num(string s, double def)
        {
            double d;
            return s != null && double.TryParse(s.Trim(), NumberStyles.Float, Inv, out d) ? d : def;
        }
    }
}
