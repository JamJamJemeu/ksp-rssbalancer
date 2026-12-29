using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.77: PRZERWANIE LĄDOWANIA (ПРЕРЫВАНИЕ ПОСАДКИ) – przycisk na pulpicie AbortWindow, działa z programem i bez niego.
    /// Jak w projekcie LK: lądownik zostawia stopień hamujący (Blok D) i wraca na orbitę na własnym silniku (Blok E: RD-858,
    /// gdy nie da ciągu – zapasowy RD-859), potem MechJeb domyka orbitę bezpieczną nad górami. Dalej spotkanie z LOK.
    ///  1. stop: lądowanie MechJeba i program lotu przerwane,
    ///  2. stopień hamujący: silniki wyłączone, po 0,3 s odrzut, zapłon silnika lądownika (bez odłącznika – pracuje to, co jest),
    ///  3. wznoszenie: najpierw zatrzymanie opadania (nos 75° w górę), potem coraz bardziej poziomo wzdłuż toru,
    ///     aż apocentrum ≥ abortAp (domyślnie 30 km; najwyższe góry Księżyca ~11 km),
    ///  4. kołowanie w apocentrum (węzeł MechJeba, z przyspieszaniem czasu), koniec: orbita awaryjna.
    /// </summary>
    public partial class FlightProgramRunner
    {
        public enum AbortPh { None, Drop, Climb, Coast, Circ, Done, Failed }
        public AbortPh AbortPhase = AbortPh.None;
        public string AbortInfo = "";
        public static double AbortApKm = 30;
        double abortT0 = double.NaN, abortDropUT = double.NaN, abortIgnUT = double.NaN;
        bool abortBackup;
        object abortExec;

        public bool LandingActive { get { return Active && blk != null && blk.kind == "mjland" && (blk.st == 0 || blk.st == 1); } }
        public bool BrakeStageAttached
        {
            get
            {
                Vessel v = FlightGlobals.ActiveVessel;
                string dp = string.IsNullOrEmpty(mjDropPart) ? @"^rn\.n1\.lk\.dec$" : mjDropPart;
                if (v == null) return false;
                try { var rx = new System.Text.RegularExpressions.Regex(dp, System.Text.RegularExpressions.RegexOptions.IgnoreCase); return v.parts.Any(p => p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name)); }
                catch { return false; }
            }
        }
        public bool AbortActive { get { return AbortPhase != AbortPh.None && AbortPhase != AbortPh.Done && AbortPhase != AbortPh.Failed; } }

        /// <summary>Wołane przyciskiem „АВАРИЙНЫЙ ВЗЛЁТ”.</summary>
        public void StartAbort()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            if (v.Landed || v.Splashed) { AbortInfo = "Statek stoi na powierzchni – przerwanie lądowania niepotrzebne."; return; }
            if (Active) { FlightLogger.Event("PRZERWANIE LĄDOWANIA – program „" + Running.name + "” zatrzymany"); Stop(); }
            else StopMoon();
            vessel = v;
            if (string.IsNullOrEmpty(mjDropPart)) { mjDropPart = @"^rn\.n1\.lk\.dec$"; mjDropIgnite = @"^rn\.lk\.rd858"; }   // bez programu: N1-L3 (LK)
            double now = Planetarium.GetUniversalTime();
            abortT0 = now; abortBackup = false; abortIgnUT = double.NaN; abortExec = null;
            if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
            double fL, mL, fD; List<ModuleEngines> dEng;
            bool hasDrop = DropSides(out fL, out mL, out fD, out dEng) && dEng.Count > 0;
            if (hasDrop)
            {
                // Blok D przy statku: najpierw on zatrzymuje opadanie (pełny ciąg, pionowo), aż lądownik sam zdąży – potem odrzut.
                foreach (ModuleEngines e in dEng) e.thrustPercentage = 100f;
                FlightInputHandler.state.mainThrottle = 1f;
                abortDropUT = double.NaN; AbortPhase = AbortPh.Drop;
                AbortLog("PRZERWANIE LĄDOWANIA: " + Agl().ToString("F0", Inv) + " m, " + v.srfSpeed.ToString("F0", Inv) + " m/s – stopień hamujący na pełnym ciągu zatrzymuje opadanie, potem odrzut");
            }
            else
            {
                AbortPhase = AbortPh.Climb; abortIgnUT = now;
                FlightInputHandler.state.mainThrottle = 1f;
                AbortLog("PRZERWANIE LĄDOWANIA: " + Agl().ToString("F0", Inv) + " m, " + v.srfSpeed.ToString("F0", Inv) + " m/s – bez stopnia do odrzucenia, wznoszenie na obecnym silniku");
            }
        }

        void AbortLog(string m) { AbortInfo = m; FlightLogger.Event(m); }

        /// <summary>Krok automatu przerwania (FixedUpdate, także bez programu).</summary>
        void AbortTick()
        {
            if (!AbortActive) return;
            if (vessel == null || vessel != FlightGlobals.ActiveVessel) { vessel = FlightGlobals.ActiveVessel; if (vessel == null) return; }
            double now = Planetarium.GetUniversalTime();
            CelestialBody b = vessel.mainBody;
            switch (AbortPhase)
            {
                case AbortPh.Drop:
                {
                    if (double.IsNaN(abortDropUT))
                    {
                        double fL, mL, fD; List<ModuleEngines> dEng;
                        bool ok = DropSides(out fL, out mL, out fD, out dEng);
                        double gS = b.gravParameter / (b.Radius * b.Radius), aL = ok ? fL / mL - gS : 0, vs0 = vessel.verticalSpeed, agl0 = Agl();
                        bool dry = now > abortT0 + 2 && TotalThrust(vessel) < 0.01;
                        bool canLk = vs0 > 0 || aL > 0 && vs0 * vs0 <= 2 * aL * 0.85 * Math.Max(0, agl0 - 200);
                        if (!ok || dry || canLk)
                        {
                            int off = 0;
                            foreach (ModuleEngines e in dEng) if (e.EngineIgnited && !e.flameout) { e.Shutdown(); off++; }
                            abortDropUT = now + 0.3;
                            AbortLog(agl0.ToString("F0", Inv) + " m, pion " + vs0.ToString("F0", Inv) + " m/s – " + (dry ? "stopień bez paliwa" : "lądownik sam zdąży") + ": stopień wyłączony (" + off + "), odrzut za 0,3 s");
                            return;
                        }
                        holdHeading = 0; holdPitch = 90; holdMode = Hold.SurfaceNorth; HoldAttitude();
                        FlightInputHandler.state.mainThrottle = 1f;
                        AbortInfo = "BLOK D ZATRZYMUJE OPADANIE: " + agl0.ToString("F0", Inv) + " m, pion " + vs0.ToString("F0", Inv) + " m/s";
                        return;
                    }
                    if (now < abortDropUT) return;
                    {
                        int d = PartsAct(mjDropPart, "decouple"), ig = PartsAct(mjDropIgnite, "ignite");
                        FlightInputHandler.state.mainThrottle = 1f;
                        abortIgnUT = now; AbortPhase = AbortPh.Climb;
                        AbortLog("ODRZUT stopnia hamującego (" + d + "), zapłon silnika lądownika (" + ig + ") – wznoszenie na orbitę ≥ " + AbortApKm.ToString("F0", Inv) + " km");
                    }
                    return;
                }
                case AbortPh.Climb:
                {
                    // silnik nie daje ciągu po 2 s – zapasowy (RD-859)
                    if (!abortBackup && now > abortIgnUT + 2 && TotalThrust(vessel) < 0.01)
                    {
                        abortBackup = true;
                        int ig = PartsAct(@"^rn\.lk\.rd859", "ignite");
                        AbortLog(ig > 0 ? "Silnik główny bez ciągu – ZAPASOWY RD-859 zapalony" : "Brak ciągu i brak silnika zapasowego!");
                        if (ig == 0) { AbortPhase = AbortPh.Failed; return; }
                    }
                    Vector3d up = (vessel.CoMD - b.position).normalized, vo = vessel.obt_velocity;
                    double vs = Vector3d.Dot(vo, up);
                    Vector3d hv = vo - up * vs; double hs = hv.magnitude;
                    double vCirc = Math.Sqrt(b.gravParameter / (vessel.CoMD - b.position).magnitude);
                    double agl = Agl();
                    // najpierw zatrzymać opadanie (pionowo), potem pion trzymany ~40 m/s do 20 km (dalej maleje), reszta ciągu poziomo.
                    // Symulacja offline (LK 5,6 t, 17–20 kN, od 300 m / −20 m/s do 8 km / −150 m/s): orbita bez dotknięcia gruntu,
                    // zużycie 2,2–2,6 t z ~3,8 t, kołowanie w apocentrum ~35–40 m/s.
                    double rr = (vessel.CoMD - b.position).magnitude, gg = b.gravParameter / (rr * rr);
                    double thr = TotalThrust(vessel), mm = vessel.GetTotalMass();
                    double pitch;
                    if (vs < 0 || agl < 500 || thr < 0.01) pitch = 90;
                    else
                    {
                        double h = vessel.altitude, vsT = h < 20000 ? 40 : Math.Max(5, (AbortApKm * 1000 - h) / 40);
                        double av = gg - hs * hs / rr + 0.2 * (vsT - vs);
                        pitch = Math.Asin(Math.Max(0.05, Math.Min(1, av / (thr / mm)))) * 180 / Math.PI;
                    }
                    Vector3d north = Vector3d.Exclude(up, b.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
                    Vector3d hd = hs > 5 ? hv / hs : east;
                    holdHeading = (Math.Atan2(Vector3d.Dot(hd, east), Vector3d.Dot(hd, north)) * 180 / Math.PI + 360) % 360;
                    holdPitch = pitch; holdMode = Hold.SurfaceNorth;
                    HoldAttitude();
                    FlightInputHandler.state.mainThrottle = 1f;
                    AbortInfo = "WZNOSZENIE: " + agl.ToString("F0", Inv) + " m, pion " + vs.ToString("F0", Inv) + " m/s, poziom " + hs.ToString("F0", Inv) + " m/s, nos " + pitch.ToString("F0", Inv) + "°, apocentrum " + (vessel.orbit.ApA / 1000).ToString("F1", Inv) + " km";
                    if (vessel.orbit.ApA >= AbortApKm * 1000 && vessel.orbit.PeA >= 0 && vessel.orbit.eccentricity < 1)
                    {
                        FlightInputHandler.state.mainThrottle = 0f;
                        ReleaseAttitude();
                        AbortPhase = AbortPh.Coast;
                        AbortLog("Apocentrum " + (vessel.orbit.ApA / 1000).ToString("F1", Inv) + " km – silnik wyłączony, kołowanie w apocentrum");
                    }
                    else if (now > abortIgnUT + 5 && TotalThrust(vessel) < 0.01 && abortBackup)
                    { AbortPhase = AbortPh.Failed; AbortLog("Koniec paliwa przy wznoszeniu – apocentrum " + (vessel.orbit.ApA / 1000).ToString("F1", Inv) + " km"); }
                    return;
                }
                case AbortPh.Coast:
                {
                    object core = MjMaster();
                    if (core == null) { AbortPhase = AbortPh.Done; AbortLog("Brak MechJeba – orbitę domknij ręcznie w apocentrum"); return; }
                    try
                    {
                        Assembly asm = core.GetType().Assembly;
                        Orbit o = vessel.orbit;
                        double tAp = now + o.timeToAp;
                        Vector3d dv = (Vector3d)asm.GetType("MuMech.OrbitalManeuverCalculator").GetMethod("DeltaVToCircularize", new[] { typeof(Orbit), typeof(double) }).Invoke(null, new object[] { o, tAp });
                        vessel.RemoveAllManeuverNodesSafe();
                        asm.GetType("MuMech.VesselExtensions").GetMethod("PlaceManeuverNode", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { vessel, o, dv, tAp });
                        abortExec = Module(core, "MechJebModuleNodeExecutor");
                        string err; MechJebPresets.SetMember(abortExec, "Autowarp", "True", out err);
                        MjCall(abortExec, "ExecuteOneNode", this);
                        abortT0 = now; AbortPhase = AbortPh.Circ;
                        AbortLog("Kołowanie: węzeł w apocentrum za " + KSPUtil.PrintTimeCompact(o.timeToAp, false) + ", Δv " + dv.magnitude.ToString("F0", Inv) + " m/s – wykonuje MechJeb");
                    }
                    catch (Exception e) { AbortPhase = AbortPh.Done; AbortLog("Kołowanie nie wyszło (" + e.Message + ") – domknij orbitę ręcznie w apocentrum"); }
                    return;
                }
                case AbortPh.Circ:
                    AbortInfo = "KOŁOWANIE: apocentrum za " + KSPUtil.PrintTimeCompact(Math.Max(0, vessel.orbit.timeToAp), false) + ", orbita " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + " × " + (vessel.orbit.ApA / 1000).ToString("F0", Inv) + " km";
                    if (now > abortT0 + 3 && !MjEnabled(abortExec))
                    {
                        vessel.RemoveAllManeuverNodesSafe();
                        AbortPhase = AbortPh.Done;
                        AbortLog("ORBITA AWARYJNA: " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + " × " + (vessel.orbit.ApA / 1000).ToString("F0", Inv) + " km przy " + b.bodyName + " – dalej spotkanie z LOK (program spotkania)");
                    }
                    return;
            }
        }
    }
}
