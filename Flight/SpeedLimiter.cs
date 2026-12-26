using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>1.70: ogranicznik prędkości dla każdego samolotu (okno АП-105). Granica główna: ciśnienie dynamiczne q (profil:
    /// limit.q / limit.qWarn / limit.qRed, bez profilu 50/45/60 kPa), dalej temperatura najgorętszej części (limit.temp, % limitu)
    /// i opcjonalnie Mach (limit.mach). Wskaźnik: V / Vmax na bieżącej wysokości, q / qMax, najmniejsza wysokość dla obecnej
    /// prędkości, ostrzeżenie z prognozą 10 s. AUTO: najpierw więcej wznoszenia (gdy autopilot trzyma prędkość pionową), potem
    /// mniej gazu – nie przy granicy przeciągnięcia i nie dla samej rakiety (bez pracujących silników odrzutowych).
    /// Obejście: osobny przycisk, kasuje się samo po lim.bypassSec (60 s) albo po rozdzieleniu statku.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class SpeedLimiter : MonoBehaviour
    {
        public enum Mode { Off, Ind, Auto }
        public static Mode CurrentMode = Mode.Ind;
        public static SpeedLimiter Instance;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public SpeedLimitLogic L = new SpeedLimitLogic(new SpeedLimitCfg());
        public Vessel V;                                  // statek, dla którego liczone
        public double Q, QMax, Vtas, Vmax, HMin = double.NaN, TempPct, Mach;
        public bool HasAtm, Bypass;
        public float BypassLeft;
        public string ProfileName = "";

        private float bypassUntil = -1, nextProf, nextTemp, nextLog, lastStateLog;
        private int partCount = -1;
        private VehicleProfile prof;
        private Vessel fbwVessel; private bool fbwHooked, wasCapping;
        private SpeedLimitLogic.St lastState = SpeedLimitLogic.St.Ok;
        private double vsBase = double.NaN, vsWritten = double.NaN;

        private void Awake() { Instance = this; }
        private void OnDestroy() { Unhook(); if (Instance == this) Instance = null; }

        /// <summary>Dodatek do prędkości pionowej [m/s] od ogranicznika (AUTO) – dla programów, które same piszą prędkość pionową.</summary>
        public static double VsBoost(Vessel v) { SpeedLimiter s = Instance; return s != null && s.V == v && s.L.Acting ? s.L.VsBoost : 0; }
        public static bool Capping(Vessel v) { SpeedLimiter s = Instance; return s != null && s.V == v && s.L.Capping; }

        public void PressBypass()
        {
            if (Bypass) { Bypass = false; bypassUntil = -1; FlightLogger.Event("Ogranicznik prędkości: obejście wyłączone ręcznie"); return; }
            Bypass = true; bypassUntil = Time.realtimeSinceStartup + (float)Math.Max(5, Tun.D("lim.bypassSec"));
            FlightLogger.Event("Ogranicznik prędkości: OBEJŚCIE na " + Tun.D("lim.bypassSec").ToString("0", Inv) + " s");
        }

        public static void SetMode(Mode m)
        {
            if (m == CurrentMode) return;
            CurrentMode = m;
            FlightLogger.Event("Ogranicznik prędkości: tryb " + (m == Mode.Off ? "WYŁ" : m == Mode.Ind ? "WSKAŹNIK" : "AUTO"));
        }

        private void FixedUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != V) { Unhook(); V = v; partCount = -1; prof = null; nextProf = 0; vsBase = double.NaN; if (Bypass) { Bypass = false; FlightLogger.Event("Ogranicznik prędkości: obejście skasowane – inny statek"); } }
            if (v == null) return;
            // obejście: czas albo rozdzielenie statku (mniej części)
            if (Bypass && Time.realtimeSinceStartup > bypassUntil) { Bypass = false; FlightLogger.Event("Ogranicznik prędkości: obejście skończone (czas)"); }
            if (partCount >= 0 && v.parts.Count < partCount && Bypass) { Bypass = false; FlightLogger.Event("Ogranicznik prędkości: obejście skasowane – rozdzielenie statku"); }
            partCount = v.parts.Count;
            BypassLeft = Bypass ? Mathf.Max(0, bypassUntil - Time.realtimeSinceStartup) : 0;

            if (Time.realtimeSinceStartup > nextProf || prof == null)
            {
                nextProf = Time.realtimeSinceStartup + 2f;
                prof = VehicleProfile.ForVessel(v) ?? VehicleProfile.Default;
                ProfileName = prof.name ?? "";
                SpeedLimitCfg c = L.cfg;
                c.qMax = prof.limitQ; c.qWarn = prof.limitQWarn; c.qRed = prof.limitQRed; c.machMax = prof.limitMach; c.tempMax = prof.limitTemp;
            }
            HasAtm = v.mainBody.atmosphere && v.altitude < v.mainBody.atmosphereDepth;
            if (Time.realtimeSinceStartup > nextTemp)
            {
                nextTemp = Time.realtimeSinceStartup + 0.5f; TempPct = HottestPct(v);
                // najmniejsza wysokość dla obecnej prędkości
                HMin = HasAtm && v.srfSpeed > 30 ? MinAltitude(v.mainBody, 2 * L.cfg.qMax * 1000 / (v.srfSpeed * v.srfSpeed)) : double.NaN;
            }
            Q = v.dynamicPressurekPa; QMax = L.cfg.qMax; Vtas = v.srfSpeed; Mach = v.mach;
            double rho = v.atmDensity;
            Vmax = rho > 1e-6 ? Math.Sqrt(2 * QMax * 1000 / rho) : double.PositiveInfinity;
            object ap = FlightProgramRunner.AirplaneOf(v);
            bool vsHold = ap != null && FlightProgramRunner.GetB(ap, "VertSpeedHoldEnabled") && !FlightProgramRunner.GetB(ap, "AltitudeHoldEnabled");
            FlightProgramRunner run = FlightProgramRunner.Instance;
            bool progClimb = run != null && run.ClimbsWithLimiter;
            bool progOther = run != null && run.AircraftProgramFlying && !progClimb;
            double eas = Math.Sqrt(2 * Q * 1000 / 1.225);
            double easMin = 1.2 * prof.StallEas(v.totalMass);
            L.Step(new SpeedLimitIn
            {
                dt = TimeWarp.fixedDeltaTime, q = Q, mach = Mach, tempPct = TempPct, eas = eas, easMin = easMin,
                airbreathing = JetsRunning(v), landed = v.Landed || v.Splashed || !HasAtm,
                auto = CurrentMode == Mode.Auto, bypass = Bypass, canClimb = progClimb || (vsHold && !progOther)
            });
            if (CurrentMode == Mode.Off) { lastState = SpeedLimitLogic.St.Ok; }

            // AUTO: wznoszenie przez MechJeba, gdy autopilot trzyma prędkość pionową, a program jej sam nie pisze
            if (ap != null && vsHold && !progClimb && !progOther && !ReferenceEquals(ap, Ap105Panel.OwnedAp))
            {
                double cur = FlightProgramRunner.GetD(ap, "VertSpeedTarget");
                if (double.IsNaN(vsWritten) || Math.Abs(cur - vsWritten) > 0.05) vsBase = cur;   // pilot/okno zmieniło – nowa podstawa
                double want = vsBase + (L.Acting ? L.VsBoost : 0);
                if (!double.IsNaN(vsBase) && Math.Abs(want - cur) > 0.05) { FlightProgramRunner.SetF(ap, "VertSpeedTarget", want); vsWritten = want; }
                else vsWritten = cur;
            }
            else { vsBase = double.NaN; vsWritten = double.NaN; }

            // gaz: ograniczenie w OnFlyByWire – podpięte na końcu (po MechJebie) w chwili, gdy zaczyna ciąć
            bool cap = L.Capping;
            if (cap && (!wasCapping || !fbwHooked)) Hook(v);
            if (cap != wasCapping)
                FlightLogger.Event(cap ? "Ogranicznik prędkości AUTO: ujmuję gaz (" + L.Reason + ") – q " + Q.ToString("F1", Inv) + "/" + QMax.ToString("F0", Inv) + " kPa, prognoza " + L.QPred.ToString("F0", Inv) + ", Mach " + Mach.ToString("F2", Inv) + ", " + (v.altitude / 1000).ToString("F1", Inv) + " km, dodatek wznoszenia " + L.VsBoost.ToString("F0", Inv) + " m/s"
                                       : "Ogranicznik prędkości AUTO: gaz wolny – q " + Q.ToString("F1", Inv) + " kPa");
            wasCapping = cap;
            if (L.Acting && L.VsBoost > 0.5 && Time.realtimeSinceStartup > nextLog)
            { nextLog = Time.realtimeSinceStartup + 10f; FlightLogger.Event("Ogranicznik prędkości AUTO: +" + L.VsBoost.ToString("F0", Inv) + " m/s wznoszenia, gaz ≤ " + (L.Cap * 100).ToString("F0", Inv) + " %, q " + Q.ToString("F1", Inv) + "/" + QMax.ToString("F0", Inv) + " kPa (" + L.Reason + ")"); }
            if (CurrentMode != Mode.Off && L.State != lastState && (L.State > lastState || Time.realtimeSinceStartup - lastStateLog > 5f))
            {
                if (L.State >= SpeedLimitLogic.St.Warn)
                    FlightLogger.Event("Ogranicznik prędkości: " + StateName(L.State) + " – q " + Q.ToString("F1", Inv) + "/" + QMax.ToString("F0", Inv) + " kPa (prognoza 10 s " + L.QPred.ToString("F0", Inv) + "), V " + Vtas.ToString("F0", Inv) + "/" + Vmax.ToString("F0", Inv) + " m/s, Mach " + Mach.ToString("F2", Inv) + ", temp. " + TempPct.ToString("F0", Inv) + " %" + (Bypass ? ", OBEJŚCIE" : ""));
                lastState = L.State; lastStateLog = Time.realtimeSinceStartup;
            }
        }

        public static string StateName(SpeedLimitLogic.St s)
        {
            switch (s) { case SpeedLimitLogic.St.Warn: return "OSTRZEŻENIE"; case SpeedLimitLogic.St.Over: return "PRZEKROCZENIE"; case SpeedLimitLogic.St.Red: return "CZERWONE"; }
            return "w normie";
        }

        private void Hook(Vessel v)
        {
            Unhook();
            v.OnFlyByWire -= Fbw; v.OnFlyByWire += Fbw;           // na końcu listy – po MechJebie i po sterowaniu programu
            fbwVessel = v; fbwHooked = true;
        }

        private void Unhook()
        {
            if (fbwVessel != null) fbwVessel.OnFlyByWire -= Fbw;
            fbwVessel = null; fbwHooked = false; wasCapping = false;
        }

        private void Fbw(FlightCtrlState s)
        {
            if (!L.Capping) return;
            if (s.mainThrottle > L.Cap) s.mainThrottle = (float)L.Cap;
        }

        private static bool JetsRunning(Vessel v)
        {
            foreach (Part p in v.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited && !e.flameout && e.propellants.Exists(x => x.name == "IntakeAir" || x.name == "IntakeAtm")) return true;
            return false;
        }

        /// <summary>Najgorętsza część [% limitu] – wnętrze albo poszycie, jak kolumna „temp. [% limitu]” w dzienniku.</summary>
        public static double HottestPct(Vessel v)
        {
            double m = 0;
            foreach (Part p in v.parts)
            {
                if (p.maxTemp > 0) m = Math.Max(m, p.temperature / p.maxTemp);
                if (p.skinMaxTemp > 0) m = Math.Max(m, p.skinTemperature / p.skinMaxTemp);
            }
            return m * 100;
        }

        /// <summary>Najmniejsza wysokość [m n.p.m.], na której przy obecnej prędkości q nie przekracza granicy (gęstość ≤ rhoT).</summary>
        private static double MinAltitude(CelestialBody b, double rhoT)
        {
            if (b.GetDensity(b.GetPressure(0), b.GetTemperature(0)) <= rhoT) return 0;
            double lo = 0, hi = Math.Min(100000, b.atmosphereDepth);
            for (int i = 0; i < 28; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (b.GetDensity(b.GetPressure(mid), b.GetTemperature(mid)) > rhoT) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }
    }
}
