using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: przyspieszanie czasu do kroku i ograniczenia warpa.</summary>
    public partial class FlightProgramRunner
    {
        // ------------------------------------------------------------------ przyspieszanie czasu do kroku
        // Krok, którego chwilę da się policzyć z orbity (impuls „deorbitin”, wysokość „alt < X” nad atmosferą),
        // przeskakujemy warpem „na szynach” (jak warp do manewru). Kroki w atmosferze – przyspieszeniem fizycznym ×3
        // aż program dojdzie do wybranego kroku (wtedy wraca ×1). Wcześniejsze kroki i tak wykonują się po drodze:
        // warp na szynach zatrzymuje się przed impulsem, a przy wejściu w atmosferę KSP sam go przerywa.
        private int physWarpTarget = -1;
        public int PhysWarpTarget { get { return physWarpTarget; } }

        // ---- dla pulpitu odliczania (CountdownWindow)
        public enum CdKind { None, Launch, StepDelay, Met, Deorbit, Maneuver, Atmosphere }
        /// <summary>Najbliższy przewidywalny moment programu: UT i rodzaj. false = nic do odliczania (czekamy na warunek bez prognozy).</summary>
        public bool Countdown(out double ut, out CdKind kind)
        {
            ut = double.NaN; kind = CdKind.None;
            if (!Active || vessel == null) return false;
            double now = Planetarium.GetUniversalTime();
            if (!double.IsNaN(launchHoldUT))
            {
                if (double.IsPositiveInfinity(launchHoldUT)) return false;
                ut = launchHoldUT; kind = CdKind.Launch; return true;
            }
            FlightPrograms.Step st = Running.steps[Current];
            double delay = Num(st.node.GetValue("delay"), 0);
            if (delay > 0 && now - lastActivation < delay) { ut = lastActivation + delay; kind = CdKind.StepDelay; return true; }
            string when = st.node.GetValue("when") ?? "always";
            string op; double met = FirstNumberAfter(when, "met", out op);
            if (!double.IsNaN(met) && op.StartsWith(">") && vessel.missionTime < met && vessel.situation != Vessel.Situations.PRELAUNCH)
            { ut = now + (met - vessel.missionTime); kind = CdKind.Met; return true; }
            string name; double ev = NextFlightEvent(out name);
            // 1.55.1: impulsy klocków spotkania (phasingPlan → apsisBurn, transferBurn, planeBurn, matchVelocity) i starego
            // „rendezvous” też na pulpicie – tylko do wyświetlania (osłona warpu dalej korzysta z samego NextFlightEvent)
            double rb = PendingRdvBurnUT();
            if (!double.IsNaN(rb) && (double.IsNaN(ev) || rb < ev)) { ut = rb; kind = CdKind.Maneuver; RdvCountdown = true; return true; }
            RdvCountdown = false;
            if (double.IsNaN(ev)) return false;
            ut = ev;
            kind = name.StartsWith("okno") ? CdKind.Launch : name.StartsWith("impuls hamujący") ? CdKind.Deorbit : name.StartsWith("impuls manewru") ? CdKind.Maneuver : CdKind.Atmosphere;
            return true;
        }
        /// <summary>Pulpit liczy do impulsu spotkania (opis w RendezvousInfo zamiast ManeuverInfo).</summary>
        public bool RdvCountdown { get; private set; }
        private double PendingRdvBurnUT()
        {
            double now = Planetarium.GetUniversalTime();
            if (blk != null && blk.st == 0 && !double.IsNaN(blk.ut) && blk.ut > now) return blk.ut;
            if (rdv != RDV.None && rdv != RDV.Done && rdv != RDV.Failed && !IsBurnRdv(rdv) && !double.IsNaN(rdvBurnUT) && rdvBurnUT > now) return rdvBurnUT;
            return double.NaN;
        }
        public string CurrentWhen { get { return Active ? (Running.steps[Current].node.GetValue("when") ?? "always") : ""; } }
        public bool LaunchHold { get { return !double.IsNaN(launchHoldUT); } }
        public bool ManeuverActive { get { return mph != MPh.None && mph != MPh.Done; } }
        public bool SeparationActive { get { return sepOn; } }

        private static double FirstNumberAfter(string when, string key, out string op)
        {
            op = "";
            int i = when.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return double.NaN;
            string rest = when.Substring(i + key.Length).TrimStart();
            int k = 0;
            while (k < rest.Length && "<>=!".IndexOf(rest[k]) >= 0) k++;
            op = rest.Substring(0, k);
            rest = rest.Substring(k).TrimStart();
            int e = 0;
            while (e < rest.Length && (char.IsDigit(rest[e]) || rest[e] == '.' || rest[e] == '-')) e++;
            double v;
            return double.TryParse(rest.Substring(0, e), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
        }

        /// <summary>Najbliższa chwila, w której statek schodzi (malejący promień) do promienia r; NaN gdy nie schodzi.</summary>
        private static double NextDescentToRadius(Orbit o, double now, double r)
        {
            if (o.PeR >= r) return double.NaN;
            double period = o.eccentricity < 1 ? o.period : 86400;
            double step = Math.Max(5, Math.Min(60, period / 400));
            double tPrev = now, rPrev = o.getRelativePositionAtUT(now).magnitude;
            if (rPrev <= r) return now;
            for (double t = now + step; t <= now + period + step; t += step)
            {
                double rr = o.getRelativePositionAtUT(t).magnitude;
                if (rr <= r)
                {
                    double lo = tPrev, hi = t;
                    for (int i = 0; i < 30; i++) { double m = 0.5 * (lo + hi); if (o.getRelativePositionAtUT(m).magnitude > r) lo = m; else hi = m; }
                    return hi;
                }
                tPrev = t; rPrev = rr;
            }
            return double.NaN;
        }

        public string WarpToStep(int k)
        {
            if (!Active || vessel == null) return "Program nie działa.";
            if (k < Current) return "Ten krok już się wykonał.";
            physWarpTarget = -1;
            double now = Planetarium.GetUniversalTime();
            CelestialBody b = vessel.mainBody;
            double atmTop = b.atmosphere ? b.atmosphereDepth : 0;
            bool inAtm = b.atmosphere && vessel.altitude < atmTop;
            string when = Running.steps[k].node.GetValue("when") ?? "always";
            string op;

            // 0) trwa manewr orbitalny – przyspieszamy tylko do jego impulsu (zrzut 24.11 18:43: przycisk proponował
            //    „do granicy atmosfery”, czyli przez impuls ОДУ-1; na szynach impuls by przepadł)
            if (mph != MPh.None && mph != MPh.Done)
            {
                if (IsBurnPhase(mph)) return "Trwa impuls – bez przyspieszania.";
                if (sepOn) { warpAfterSep = true; return "Najpierw odejście od rdzenia (do " + SepSafeDist.ToString("F0") + " m) – potem sam przyspieszę do impulsu."; }
                if (double.IsNaN(mBurnUT)) return "Impuls jeszcze nie policzony – spróbuj za chwilę.";
                double tb = mBurnUT - now;
                if (tb <= 90) return "Do impulsu " + tb.ToString("F0") + " s – nie ma czego przeskakiwać.";
                ProgWarpTo(mBurnUT - 60);
                return "Przyspieszam do 1 min przed impulsem (" + ManeuverInfo + ").";
            }

            if (!inAtm)
            {
                // 1) impuls hamujący – według planu (krok z deorbitin albo dowolny późniejszy, gdy impulsu jeszcze nie było)
                double din = FirstNumberAfter(when, "deorbitin", out op);
                if (siteSet && vessel.orbit.PeA > atmTop) DeorbitIn();
                bool burnPending = !double.IsNaN(planUT) && planUT > now && vessel.orbit.PeA > atmTop;
                if (!double.IsNaN(din) || burnPending)
                {
                    double tin = DeorbitIn();
                    if (double.IsNaN(tin)) return "Brak planu zejścia: " + PlanInfo;
                    double lead = !double.IsNaN(din) && op.StartsWith("<") ? Math.Max(din, 20) : 60;
                    if (tin <= lead + 5) return "Do impulsu zostało " + tin.ToString("F0") + " s – nie ma czego przeskakiwać.";
                    ProgWarpTo(planUT - lead);
                    return "Przyspieszam do " + lead.ToString("F0") + " s przed impulsem" + (double.IsNaN(din) ? " (najpierw impuls – dalsze kroki po nim)." : ".");
                }
                // 2) wysokość nad atmosferą – z orbity
                double altKm = FirstNumberAfter(when, "alt", out op);
                if (!double.IsNaN(altKm) && op.StartsWith("<"))
                {
                    double r = b.Radius + Math.Max(altKm * 1000.0, atmTop + 1000);
                    if (vessel.orbit.PeR >= r) return "Orbita nie schodzi tak nisko – najpierw impuls hamujący.";
                    double t = NextDescentToRadius(vessel.orbit, now, r);
                    if (double.IsNaN(t) || t <= now + 30) return "Ten punkt jest za chwilę.";
                    ProgWarpTo(t - 20);
                    return "Przyspieszam do " + (Math.Max(altKm * 1000.0, atmTop + 1000) / 1000).ToString("F0") + " km.";
                }
                // 3) nie da się policzyć – szyny do granicy atmosfery, jeśli tam schodzimy
                if (vessel.orbit.PeA < atmTop)
                {
                    double t = NextDescentToRadius(vessel.orbit, now, b.Radius + atmTop + 1000);
                    if (!double.IsNaN(t) && t > now + 30) { ProgWarpTo(t - 20); physWarpTarget = k; return "Przyspieszam do granicy atmosfery, dalej ×3 do kroku „" + Running.steps[k].name + "”."; }
                }
                return "Tego kroku nie umiem przewidzieć na orbicie.";
            }

            if (vessel.LandedOrSplashed) return "Już na ziemi.";
            physWarpTarget = k;
            TimeWarp.fetch.Mode = TimeWarp.Modes.LOW;
            TimeWarp.SetRate(Math.Min(2, TimeWarp.fetch.physicsWarpRates.Length - 1), false);
            return "Przyspieszenie fizyczne ×3 do kroku „" + Running.steps[k].name + "”.";
        }

        // Limity wysokości dla przyspieszenia czasu: w RSS na orbicie 155 km KSP pozwalał tylko na ×10 (lot 2026-11-19 21:20:
        // „Warping to … Max Rate Allowed: 10.0x” – godzina czekania na impuls = 6 minut). Na czas programu obniżamy je
        // do granicy atmosfery (+2 km na stopień) – na szynach orbita liczy się dokładnie, a WarpTo sam zwalnia przed celem.
        private float[] warpLimOrig; private CelestialBody warpLimBody;
        private void LowerWarpLimits()
        {
            if (vessel == null) return;
            CelestialBody b = vessel.mainBody;
            if (b == null || b.timeWarpAltitudeLimits == null || warpLimBody == b) return;
            RestoreWarpLimits();
            warpLimBody = b; warpLimOrig = (float[])b.timeWarpAltitudeLimits.Clone();
            float top = b.atmosphere ? (float)b.atmosphereDepth : 0f;
            for (int i = 1; i < b.timeWarpAltitudeLimits.Length; i++)
                b.timeWarpAltitudeLimits[i] = Mathf.Min(warpLimOrig[i], top + 2000f * i);
        }
        private void RestoreWarpLimits()
        {
            if (warpLimBody != null && warpLimOrig != null) warpLimBody.timeWarpAltitudeLimits = warpLimOrig;
            warpLimBody = null; warpLimOrig = null;
        }

        private void PhysWarpUpdate()
        {
            if (physWarpTarget < 0 || vessel == null) return;
            CelestialBody b = vessel.mainBody;
            bool inAtm = b.atmosphere && vessel.altitude < b.atmosphereDepth;
            if (!Active || Current >= physWarpTarget || approachOn || vessel.LandedOrSplashed)
            {
                if (inAtm && TimeWarp.CurrentRateIndex > 0 && TimeWarp.WarpMode == TimeWarp.Modes.LOW) TimeWarp.SetRate(0, false);
                physWarpTarget = -1;
                return;
            }
            // po przerwaniu warpa „na szynach” przy wejściu w atmosferę – włącz fizyczne ×3
            if (inAtm && TimeWarp.CurrentRateIndex == 0)
            {
                TimeWarp.fetch.Mode = TimeWarp.Modes.LOW;
                TimeWarp.SetRate(Math.Min(2, TimeWarp.fetch.physicsWarpRates.Length - 1), false);
            }
        }
    }
}
