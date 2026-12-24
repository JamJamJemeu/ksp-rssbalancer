using System;
using System.Collections.Generic;

namespace RSSBalancer
{
    /// <summary>
    /// 1.68: liczby klap z profilu samolotu (węzeł FLAPS w Vehicles/*.cfg). Prędkości EAS w km/h dla masy refMass;
    /// przy innej masie mnożone przez √(masa/refMass). Kąty w stopniach (deployAngle modułu ModuleControlSurface).
    /// Bez węzła FLAPS w profilu: null – autopilot nie rusza klap ani wyważenia (samolot leci jak dotąd).
    /// </summary>
    public class FlapsCfg
    {
        public double[] positions = { 0, 15, 30 };       // przyciski panelu (najwyżej 3)
        public double refMass = 118;                      // [t]
        public double takeoff = 15;                       // klapy do startu
        public double retractSpeed = 330, retractHeight = 100;   // po starcie chowanie: powyżej [km/h], [m nad terenem] i przy wznoszeniu
        public double app1 = 15, app1Speed = 360;         // podejście: 1. stopień poniżej [km/h]
        public double app2 = 30, app2Speed = 310;         // podejście: 2. stopień poniżej [km/h], na prostej z podwoziem
        public double hyst = 20;                          // histereza [km/h]
        public double touchdownTime = 1;                  // koła główne na ziemi dłużej niż [s] → klapy 0
        public double taxiSpeed = 40;                     // po dobiegu poniżej [km/h] przez 5 s – znów ustawienie startowe
        public double rate = 3;                           // płynna zmiana kąta [°/s] – autopilot sam przesuwa deployAngle (z AtmosphereAutopilot napęd klap nie działa)
        public double gaThrottle = 0.9, gaVs = 2, gaTime = 2;   // odejście: gaz ≥, wznoszenie > [m/s] przez [s]
        public readonly List<double[]> limits = new List<double[]>();   // {kąt, prędkość [km/h], na kąt}: zabezpieczenie
        public double[] trimX, trimY;                     // kąt klap → ster wysokości [°] potrzebny do lotu poziomego
        public bool trimUp;                               // 1.68.1: trimUp – stopnie „nos w górę” (dodatnie = drążek do siebie); trim – pole deflection (znak z pomiaru)
        public double trimWash = 8, trimMax = 0.35;       // korekta wyprzedzająca wygasa w [s]; najwyżej [wychylenie drążka]
        public double asymDeg = 4;                        // różnica wychyleń klap [°] → stop
        public double rollStop = 8;                       // niezadany przechył [°] w ruchu klap → stop
        public double rollCtrl = 0.6;                     // lotki ponad tyle [−1…1] przez 1 s w ruchu klap → stop

        public bool HasTrim { get { return trimX != null && trimX.Length > 0; } }
        public double Trim(double flap) { return HasTrim ? Interp(flap, trimX, trimY) : 0; }

        public static double Interp(double x, double[] xs, double[] ys)
        {
            if (x <= xs[0]) return ys[0];
            for (int i = 1; i < xs.Length; i++) if (x <= xs[i]) return ys[i - 1] + (ys[i] - ys[i - 1]) * (x - xs[i - 1]) / (xs[i] - xs[i - 1]);
            return ys[ys.Length - 1];
        }
    }

    /// <summary>1.68: hamowanie śmigłami/odwracaczem (węzeł REVERSE): animacja ModuleAnimateGeneric (Toggle, animTime 0 = ciąg normalny, 1 = wsteczny).</summary>
    public class ReverseCfg
    {
        public string anim = "";
        public double offSpeed = 60;                      // poniżej [km/h]: gaz 0, potem wyłączenie
        public double throttle = 1;                       // gaz na wstecznym
        public bool auto = true;                          // sam po przyziemieniu (program lądowania albo klapy AUTO)
        public double maxSpeed = 200;                     // 1.68.1: włączanie dopiero poniżej [km/h]
        public double groundTime = 2;                     // … i po tylu [s] wszystkich kół na ziemi (bez odbić)
        public double pitchStop = 3, yawRateStop = 4;     // przerwanie: nos w górę o [°] od włączenia albo obrót > [°/s]
    }

    /// <summary>Wejście jednego kroku logiki klap.</summary>
    public struct FlapsIn
    {
        public double t;                // czas [s]
        public double eas;              // [km/h]
        public double mass;             // [t]
        public double agl;              // [m nad terenem]
        public double vs;               // [m/s]
        public double throttle;         // 0…1
        public bool mainGround;         // koła główne na ziemi
        public bool gearDown;
        public bool program;            // program АП-105 prowadzi samolot
        public bool final;              // program: na prostej do lądowania (podejście)
        public double current;          // obecne ustawienie (do startu AUTO w locie)
    }

    /// <summary>
    /// Fazy AUTO klap – czysta logika (bez Unity), sprawdzana offline (tools/flaps_test). Fazy:
    /// ZIEMIA (start) → WZNOSZENIE (po oderwaniu, chowanie przy prędkości/wysokości/wznoszeniu) → PRZELOT (0) →
    /// PODEJŚCIE (stopnie od prędkości, 2. tylko na prostej z podwoziem) → DOBIEG (0 od razu po przyziemieniu).
    /// Odejście na drugi krąg: najpierw 1. stopień, potem jak po starcie. Zabezpieczenie prędkości we wszystkich fazach lotu.
    /// </summary>
    public class FlapsLogic
    {
        public enum Phase { None, Ground, Climb, Cruise, Approach, Rollout }
        public Phase phase = Phase.None;
        public double target;                 // ustawienie zadane [°]
        public string evt = "";               // zdarzenie tego kroku (do dziennika), "" = brak
        private readonly FlapsCfg c;
        private double groundT = -1, airT = -1, slowT = -1, gaT = -1;
        private double stage;                 // stopień w podejściu
        private double protMax = double.PositiveInfinity, protClr;   // zabezpieczenie: najwyżej, zwolnienie poniżej [km/h]

        public FlapsLogic(FlapsCfg cfg) { c = cfg; }

        /// <summary>Nowe liczby (plik profilu zmieniony w trakcie lotu) – faza i stan zostają.</summary>
        public FlapsLogic(FlapsCfg cfg, FlapsLogic prev) : this(cfg)
        {
            if (prev == null) return;
            phase = prev.phase; target = prev.target; groundT = prev.groundT; airT = prev.airT; slowT = prev.slowT; gaT = prev.gaT;
            stage = prev.stage; protMax = prev.protMax; protClr = prev.protClr;
        }

        public static string Name(Phase p)
        {
            switch (p)
            {
                case Phase.Ground: return "ZIEMIA";
                case Phase.Climb: return "WZNOSZENIE";
                case Phase.Cruise: return "PRZELOT";
                case Phase.Approach: return "PODEJŚCIE";
                case Phase.Rollout: return "DOBIEG";
            }
            return "-";
        }

        private void Go(Phase p, string why)
        {
            if (p == phase) return;
            evt += (evt.Length > 0 ? "; " : "") + "klapy: " + Name(phase) + " → " + Name(p) + (why.Length > 0 ? " (" + why + ")" : "");
            phase = p;
        }

        public double Step(FlapsIn i)
        {
            evt = "";
            double k = Math.Sqrt(Math.Max(1, i.mass) / c.refMass), V = i.eas;
            if (i.mainGround) { if (groundT < 0) groundT = i.t; airT = -1; } else { if (airT < 0) airT = i.t; groundT = -1; }
            double gT = groundT < 0 ? 0 : i.t - groundT, aT = airT < 0 ? 0 : i.t - airT;
            bool air = !i.mainGround;

            if (phase == Phase.None)
            {
                // włączenie AUTO: na ziemi – start, w locie – po obecnym stanie
                if (!air) { phase = Phase.Ground; target = c.takeoff; }
                else if (i.gearDown && i.vs <= 0) { phase = Phase.Approach; stage = Snap(i.current); target = stage; }
                else if (i.current > 0.5) { phase = Phase.Climb; target = Snap(i.current); }
                else { phase = Phase.Cruise; target = 0; }
                evt = "klapy AUTO: faza " + Name(phase);
            }

            // przyziemienie: koła główne na ziemi dłużej niż touchdownTime → 0 (klapy odciążają koła)
            if (phase == Phase.Climb || phase == Phase.Cruise || phase == Phase.Approach)
                if (!air && gT > c.touchdownTime) { Go(Phase.Rollout, "przyziemienie"); target = 0; }

            switch (phase)
            {
                case Phase.Ground:
                    target = c.takeoff;
                    if (air && aT > 0.5 && i.agl > 3) Go(Phase.Climb, "oderwanie");
                    break;

                case Phase.Rollout:
                    target = 0;
                    if (!air && V < c.taxiSpeed) { if (slowT < 0) slowT = i.t; if (i.t - slowT > 5) { Go(Phase.Ground, "koniec dobiegu"); target = c.takeoff; } }
                    else slowT = -1;
                    if (air && aT > 1 && i.agl > 3) Go(Phase.Climb, "w powietrzu po przyziemieniu");
                    break;

                case Phase.Climb:
                    if (target > 0 && V > c.retractSpeed * k && i.agl > c.retractHeight && i.vs > 0)
                    { target = 0; Go(Phase.Cruise, "chowanie: " + V.ToString("F0") + " km/h, " + i.agl.ToString("F0") + " m"); }
                    else if (target <= 0) Go(Phase.Cruise, "");
                    else if (i.final || (!i.program && i.gearDown && i.vs < 0 && aT > 20)) { stage = Snap(target); Go(Phase.Approach, i.final ? "prosta" : "podwozie, opadanie"); }
                    break;

                case Phase.Cruise:
                    target = 0;
                    if (i.final || (!i.program && i.gearDown)) { stage = 0; Go(Phase.Approach, i.final ? "prosta" : "podwozie"); }
                    break;

                case Phase.Approach:
                    {
                        bool fin = i.final || !i.program;                     // bez programu: pilot sam – podwozie wystarcza
                        if (stage < c.app1 - 0.1 && V < c.app1Speed * k) stage = c.app1;
                        else if (stage >= c.app1 - 0.1 && stage < c.app2 - 0.1 && V > c.app1Speed * k + c.hyst) stage = 0;
                        if (stage >= c.app1 - 0.1 && stage < c.app2 - 0.1 && V < c.app2Speed * k && fin && i.gearDown) stage = c.app2;
                        else if (stage >= c.app2 - 0.1 && (V > c.app2Speed * k + c.hyst || !i.gearDown)) stage = c.app1;
                        target = stage;
                        // odejście na drugi krąg: gaz + wznoszenie → 1. stopień, dalej jak po starcie
                        if (i.throttle >= c.gaThrottle && i.vs > c.gaVs) { if (gaT < 0) gaT = i.t; } else gaT = -1;
                        if (gaT >= 0 && i.t - gaT >= c.gaTime)
                        {
                            gaT = -1;
                            target = Math.Min(stage, c.app1);
                            Go(Phase.Climb, "odejście na drugi krąg");
                        }
                        else if (!i.final && !i.gearDown && (i.program || stage <= 0)) Go(stage > 0 ? Phase.Climb : Phase.Cruise, "podwozie schowane");
                        break;
                    }
            }

            // zabezpieczenie prędkości (w locie): np. 30→15 powyżej 350, 15→0 powyżej 400; ponowne wysunięcie dopiero
            // poniżej progu − histereza
            if (air)
            {
                if (V < protClr) protMax = double.PositiveInfinity;
                foreach (double[] l in c.limits)
                    if (target >= l[0] - 0.1 && V > l[1] * k && l[2] < protMax)
                    {
                        protMax = l[2]; protClr = l[1] * k - c.hyst;
                        evt += (evt.Length > 0 ? "; " : "") + "klapy: zabezpieczenie " + l[0].ToString("F0") + "→" + l[2].ToString("F0") + " przy " + V.ToString("F0") + " km/h";
                    }
                if (target > protMax) { target = protMax; if (phase == Phase.Approach) stage = Math.Min(stage, protMax); }
            }
            else protMax = double.PositiveInfinity;
            return target;
        }

        private double Snap(double a)
        {
            double best = 0, bd = double.MaxValue;
            foreach (double p in c.positions) if (Math.Abs(p - a) < bd) { bd = Math.Abs(p - a); best = p; }
            return best;
        }
    }
}
