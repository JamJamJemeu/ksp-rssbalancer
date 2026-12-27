using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: HAC – okrąg wyrównania kursu i podejście Burana.</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ HAC – okrąg wyrównania kursu (1.41.3)
        // Lot 24.11 22:14 (lądowanie po 2 okrążeniach jak 1K1): Buran przejął podejście 10 km ZA pasem, lecąc od niego.
        // Stare podejście: koniec pasa „bliższy kursowi”, cel 12 km przed progiem po drugiej stronie, przy nadmiarze
        // krążenie, a w dolocie nurkowanie do EAS 150 m/s przy M 0,7–0,85 (doskonałość tylko ~2,6) → zjadło energię,
        // przyziemienie 2,7 km przed progiem i 3 km w bok. Teraz jak w Buranie/Shuttle: tor przez okrąg HAC stycznie do
        // osi pasa (wyjście na osi 12 km przed progiem, w razie braku energii 8 albo 5 km), wybór końca pasa i strony
        // okręgu po najkrótszym wystarczającym torze, energia z wysokości i prędkości: za mało – najlepsze szybowanie
        // (EAS ~1,4× przeciągnięcia), nadmiar – szybciej, hamulec, esowanie przed HAC, dodatkowe okrążenie na HAC.
        // Sprawdzone offline (model aerodynamiki z logów 18:34 i 22:14, ten sam autopilot): stare podejście odtwarza oba loty
        // (22:14: 2,1 km przed progiem; 18:34: na pasie), nowe ląduje w obu; przejęcie ≤ 15 km od pasa w losowym kursie:
        // 76/80 na pasie (stare 25/80), przy doskonałości −15%: 75/80 (stare 9/80).
        private bool hacFinal, hacSturn;
        // ---- schemat podejścia jak w 1K1 („scheme = 1K1” w programie powrotu; 1.42.0) ----
        // Źródła: buran.ru (landing.htm, algoritm.htm), MOKB „Марс” (Буран.pdf), ru.wikipedia (Полёт 1K1).
        // Na 20 km Buran ma lecieć stycznie do cylindra rozpraszania energii (ЦРЭ, promień 25 km, środek na przedłużeniu
        // osi pasa 24 km od jego środka, po stronie podejścia), 32 ± 13 km przed punktem styczności, z prędkością 520 ± 60 m/s;
        // ЦРЭ i kierunek lądowania wybiera wiatr (w 1K1 kurs 246° – pas 24, wschodni ЦРЭ, prawa styczna). Dalej okrąg
        // wyrównania kursu (ЦВК, północny albo południowy), punkt kluczowy 4 km ~14,5 km od środka pasa, stroma ścieżka.
        // W KSP nie ma wiatru – kurs lądowania podaje program (landingCourse).
        private bool s1k1, hacLatchOn, hacCommitted;
        private double s1k1Course = 246.6, s1k1CreD = 24000, s1k1CreR = 25000, s1k1TaemOff = 100000, s1k1Aim = 20000;
        private bool creDone, creFrozen;
        private Vector2d creAimPt, creAimDir;   // zamrożony cel wejścia (creAim przed punktem styczności ЦРЭ) i kierunek stycznej
        private int s1k1CreSide = 1;      // +1: ЦРЭ po prawej stronie toru (prawa styczna, obieg w prawo – jak 1K1)
        private bool creOn;               // wejście: już na okręgu ЦРЭ
        private int hacSide = 1, hacLap, hacSsgn = 1;
        private double hacXa = 12000, hacPrevArc = double.NaN;
        private Vector3d hacC0, hacE, hacN;              // płaski układ przy pasie: początek, wschód, północ
        private static double HacLDP { get { return Tun.D("hac.ldp"); } }
        private static double HacEM { get { return Tun.D("hac.em"); } }
        private static double HacBank { get { return VehicleProfile.Current.hacBank; } }
        private static readonly double[] HacXas = { 12000, 8000, 5000 };

        private Vector2d HacP(Vector3d pos) { Vector3d r = pos - hacC0; return new Vector2d(Vector3d.Dot(r, hacE), Vector3d.Dot(r, hacN)); }
        private Vector2d HacD(Vector3d dir) { Vector2d d = new Vector2d(Vector3d.Dot(dir, hacE), Vector3d.Dot(dir, hacN)); return d / d.magnitude; }
        private static double Mod(double a, double m) { a %= m; return a < 0 ? a + m : a; }
        private static double W180(double a) { return Mod(a + 180, 360) - 180; }
        /// <summary>Doskonałość Burana w locie poddźwiękowym z logów 18:34 i 22:14: zależy od EAS i Macha (M 0,6–0,9 tylko ~0,7×).</summary>
        private static double HacLD(double eas, double M) { return VehicleProfile.Current.GlideLD(eas, M); }
        private static double HacRh(double v) { return Math.Max(5000, Math.Min(9000, v * v / (9.81 * Math.Tan(HacBank * Math.PI / 180)))); }
        private static double HacRv(double v) { return v * v / (9.81 * Math.Tan(30 * Math.PI / 180)); }
        private double HacEreq(double L, double xa) { double vS = StallEas; return SteepPathHeight(xa) + HacEM + L / HacLDP + (1.6 * vS) * (1.6 * vS) / (2 * 9.81); }

        /// <summary>Długość toru: zakręt na styczną + prosta do okręgu + łuk do wyjścia na osi pasa (xa przed progiem).
        /// side = +1: środek okręgu na prawo od osi – obieg w prawo.</summary>
        private static double HacPath(Vector2d p, double psi, Vector2d thr, Vector2d dir, int side, double Rh, double Rv, double xa,
                                      out double tbDeg, out Vector2d C, out double arc)
        {
            Vector2d right = new Vector2d(dir.y, -dir.x);
            Vector2d X = thr - dir * xa; C = X + right * (side * Rh);
            bool cw = side > 0;
            Vector2d PC = C - p; double dc = PC.magnitude; if (dc < Rh * 1.02) dc = Rh * 1.02;
            double a = Math.Asin(Rh / dc), bC = Math.Atan2(PC.x, PC.y);
            double tb = cw ? bC - a : bC + a;
            double L1 = Math.Sqrt(Math.Max(0, dc * dc - Rh * Rh));
            Vector2d T = p + new Vector2d(Math.Sin(tb), Math.Cos(tb)) * L1;
            Vector2d tc = T - C, xc = X - C;
            double a0 = Math.Atan2(tc.x, tc.y), a1 = Math.Atan2(xc.x, xc.y);
            arc = cw ? Mod(a1 - a0, 2 * Math.PI) : Mod(a0 - a1, 2 * Math.PI);
            tbDeg = Mod(tb * 180 / Math.PI, 360);
            return Rv * Math.Abs(W180(tbDeg - psi)) * Math.PI / 180 + L1 + Rh * arc;
        }

        private struct HacOpt { public double exc, L, xa; public bool endA; public int side; }

        private HacOpt HacPick(Vector2d p, double psi, double v, double h)
        {
            Vector3d a3 = Surf(rwyLatA, rwyLonA, rwyAlt), b3 = Surf(rwyLatB, rwyLonB, rwyAlt);
            Vector2d A = HacP(a3), B = HacP(b3), ab = HacD(b3 - a3);
            double Rh = HacRh(v), Eh = h + v * v / (2 * 9.81), tb, arc; Vector2d C;
            HacOpt best = new HacOpt { exc = double.NegativeInfinity }; bool feas = false;
            Vector2d crs1 = new Vector2d(Math.Sin(s1k1Course * Math.PI / 180), Math.Cos(s1k1Course * Math.PI / 180));
            for (int e = 0; e < 2; e++)
            {
                if (s1k1 && Vector2d.Dot(e == 0 ? ab : -ab, crs1) < 0) continue;   // 1K1: tylko kurs lądowania z programu (wiatr)
                for (int sd = 1; sd >= -1; sd -= 2)
                    foreach (double xa in HacXas)
                    {
                        double L = HacPath(p, psi, e == 0 ? A : B, e == 0 ? ab : -ab, sd, Rh, HacRv(v), xa, out tb, out C, out arc);
                        HacOpt o = new HacOpt { exc = Eh - HacEreq(L, xa), L = L, xa = xa, endA = e == 0, side = sd };
                        bool f = o.exc >= 0;
                        // wystarczające: najdalsze wyjście (12 km), z nich najmniejszy nadmiar; brak – największa energia
                        if (f && (!feas || o.xa > best.xa || (o.xa == best.xa && o.exc < best.exc))) { best = o; feas = true; }
                        else if (!f && !feas && o.exc > best.exc) best = o;
                    }
            }
            return best;
        }

        private void HacApply(HacOpt o)
        {
            Vector3d a = Surf(rwyLatA, rwyLonA, rwyAlt), b = Surf(rwyLatB, rwyLonB, rwyAlt);
            Vector3d ab = (b - a).normalized;
            if (o.endA) { thrPos = a; rwyDir = ab; } else { thrPos = b; rwyDir = -ab; }
            rwyHeading = Mod(Math.Atan2(Vector3d.Dot(rwyDir, hacE), Vector3d.Dot(rwyDir, hacN)) * 180 / Math.PI, 360);
            hacSide = o.side; hacXa = o.xa;
        }

        private void HacInit()
        {
            Vector3d a = Surf(rwyLatA, rwyLonA, rwyAlt);
            hacC0 = a; Vector3d up = a.normalized;
            hacN = Vector3d.Exclude(up, vessel.mainBody.transform.up).normalized; hacE = Vector3d.Cross(up, hacN).normalized;
            hacSturn = false; hacLap = 0; hacSsgn = 1; hacPrevArc = double.NaN; hacLatchOn = hacCommitted = false;
        }

        /// <summary>Krok HAC: kurs, prędkość pionowa, limit przechylenia, hamulec. false – czas na końcówkę (stroma ścieżka).</summary>
        private bool HacStep(Vector3d pos, double h, double eas, double y, out double hdg, out double vs, out double roll, out bool brake)
        {
            double vSt = StallEas, v = vessel.srfSpeed, M = vessel.mach;
            Vector2d p = HacP(pos);
            Vector3d vel = vessel.srf_velocity;
            double psi = Mod(Math.Atan2(Vector3d.Dot(vel, hacE), Vector3d.Dot(vel, hacN)) * 180 / Math.PI, 360);
            Vector2d thr = HacP(thrPos), dir = HacD(rwyDir);
            double Rh = HacRh(v), tb, arc; Vector2d C;
            double L = HacPath(p, psi, thr, dir, hacSide, Rh, HacRv(v), hacXa, out tb, out C, out arc);
            bool cw = hacSide > 0;
            double dist = (p - C).magnitude;
            bool onHac = dist < Rh * 1.25 && Math.Abs(W180(tb - psi)) < 40;
            // 1K1: zatrzask – przy okręgu (≤1,6 R) albo po wejściu na niego bez ponownego wyboru; po wejściu na okrąg bez
            // przeskoku na drugą stronę osi (lot 24.11 23:35: przeskok w połowie zakrętu, wyjście 2,3 km nad ścieżką)
            bool near = false;
            if (s1k1)
            {
                if (onHac) { hacLatchOn = true; if (!hacCommitted) { hacCommitted = true; FlightLogger.Event("Podejście (1K1): na ЦВК " + (hacSide > 0 ? "w prawo" : "w lewo") + " – wybór zablokowany"); } }
                if (dist > 2 * Rh) hacLatchOn = false;
                near = hacLatchOn || dist < 1.6 * Rh;
            }
            double Eh = h + v * v / (2 * 9.81);
            double exc = Eh - HacEreq(L + hacLap * 2 * Math.PI * Rh, hacXa);
            if (!onHac && hacLap == 0 && !near)
            {
                // ponowny wybór (koniec pasa / strona okręgu / bliższe wyjście), gdy obecny tor nie wystarcza
                HacOpt bst = HacPick(p, psi, v, h);
                if (((exc < -300 && bst.exc >= 0) || (bst.exc >= 0 && bst.xa > hacXa) || (exc < -300 && bst.exc > exc + 500)) &&
                    !(s1k1 && hacCommitted && bst.side != hacSide))
                {
                    bool chg = bst.side != hacSide || bst.xa != hacXa || (bst.endA != (thrPos - Surf(rwyLatA, rwyLonA, rwyAlt)).magnitude < 1);
                    HacApply(bst);
                    if (chg) FlightLogger.Event("Podejście (HAC): nowy wybór – pas kurs " + rwyHeading.ToString("F0", Inv) + "°, okrąg " + (hacSide > 0 ? "w prawo" : "w lewo") + ", wyjście " + (hacXa / 1000).ToString("F0", Inv) + " km przed progiem, tor " + (bst.L / 1000).ToString("F0", Inv) + " km, zapas energii " + bst.exc.ToString("F0", Inv) + " m");
                    thr = HacP(thrPos); dir = HacD(rwyDir);
                    L = HacPath(p, psi, thr, dir, hacSide, Rh, HacRv(v), hacXa, out tb, out C, out arc); cw = hacSide > 0;
                    dist = (p - C).magnitude; exc = bst.exc;
                }
            }
            if (onHac)
            {
                if (!double.IsNaN(hacPrevArc) && arc > hacPrevArc + Math.PI && hacLap > 0) hacLap--;   // minął wyjście – koniec dodatkowego okrążenia
                hacPrevArc = arc;
                Vector2d r = p - C; double ang = Math.Atan2(r.x, r.y);
                double tang = Mod((ang + (cw ? Math.PI / 2 : -Math.PI / 2)) * 180 / Math.PI, 360);
                double corr = Math.Atan(2.0 * (dist - Rh) / Rh) * 180 / Math.PI;
                hdg = Mod(tang + (cw ? corr : -corr), 360);
                if (exc > 2 * Math.PI * Rh / 3.0 && hacLap == 0 && arc < Math.PI) { hacLap = 1; FlightLogger.Event("Podejście (HAC): nadmiar energii " + exc.ToString("F0", Inv) + " m – dodatkowe okrążenie"); }
                approachPhase = "HAC: " + (arc * 180 / Math.PI + 360 * hacLap).ToString("F0", Inv) + "° łuku do wyjścia" + (hacLap > 0 ? " (+okrążenie)" : "");
                if (hacLap == 0 && (arc < 8 * Math.PI / 180 || arc > 352 * Math.PI / 180) && Math.Abs(y) < 1500)
                {
                    hacFinal = true;
                    FlightLogger.Event("Podejście (HAC): wyjście na oś pasa " + (hacXa / 1000).ToString("F0", Inv) + " km przed progiem, h " + h.ToString("F0", Inv) + " m (stroma ścieżka na " + SteepPathHeight(hacXa).ToString("F0", Inv) + " m), EAS " + eas.ToString("F0", Inv) + " m/s");
                }
            }
            else
            {
                hdg = tb; approachPhase = "lot do HAC, tor " + (L / 1000).ToString("F0", Inv) + " km";
                // nadmiar większy, niż zje tor (szybciej + hamulec): esowanie
                double cap = L * (1 / 2.3 - 1 / HacLDP);
                if (exc > cap + 800 || (hacSturn && exc > cap))
                {
                    if (!hacSturn) { hacSturn = true; Vector2d pc = C - p; hacSsgn = W180(Math.Atan2(pc.x, pc.y) * 180 / Math.PI - psi) < 0 ? 1 : -1; }
                    if (W180(psi - tb) * hacSsgn >= 60) hacSsgn = -hacSsgn;
                    hdg = Mod(tb + hacSsgn * 75, 360);
                    approachPhase = "esowanie – nadmiar energii " + exc.ToString("F0", Inv) + " m";
                }
                else hacSturn = false;
            }
            lowEnergy = exc < 0;
            double easT = exc < 0 ? 1.4 * vSt : Math.Max(1.4 * vSt, Math.Min(170, 1.4 * vSt + exc / 40));
            brake = exc > 1500;
            vs = -v / Math.Max(2, HacLD(easT, M) * 0.9) - 1.0 * (easT - eas);
            roll = eas < 1.3 * vSt ? 20 : eas < 1.6 * vSt ? 30 : HacBank + 5;
            approachPhase += ", zapas energii " + exc.ToString("F0", Inv) + " m, EAS " + eas.ToString("F0", Inv) + "/" + easT.ToString("F0", Inv) + " m/s";
            return !hacFinal;
        }

        private void Approach()
        {
            object ap = Airplane();
            if (ap == null) { approachOn = false; return; }
            CelestialBody b = vessel.mainBody;
            Vector3d pos = vessel.CoMD - b.position;
            Vector3d up = pos.normalized;
            Vector3d rel = pos - thrPos;
            double d = -Vector3d.Dot(rel, rwyDir);                                // do progu wzdłuż osi
            Vector3d right = Vector3d.Cross(up, rwyDir).normalized * -1;          // w prawo od osi (patrząc w kierunku lądowania)
            double y = Vector3d.Dot(rel, right);                                  // odchyłka boczna
            double h = vessel.altitude - rwyAlt;
            double hr = vessel.heightFromTerrain > 0 && vessel.heightFromTerrain < 2000 ? vessel.heightFromTerrain : h;   // wysokość nad gruntem (radar)
            Vector3d v = vessel.srf_velocity;
            double vh = (v - up * Vector3d.Dot(v, up)).magnitude;

            VehicleProfile vp = VehicleProfile.Current;
            // 1.67.1: wyrównanie zależne od opadania – Tu-95 (szacunek profilu) zszedł na wyrównanie 30 m z 10 m/s i odbił się
            double sink = Math.Max(0, -vessel.verticalSpeed);
            double flH = Math.Max(vp.flareH, sink * vp.flareTime), flF = Math.Max(vp.flareFinal, sink * vp.flareFinalTime);
            if (vessel.Landed)
            {
                if (!landedDone)
                {
                    landedDone = true;
                    Call(ap, "DisableVertSpeedHold");
                    if (vp.powered) { Call(ap, "DisableSpeedHold"); FlightInputHandler.state.mainThrottle = 0f; }   // silnik na jałowy bieg
                    vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, false); brakesOut = false;   // hamulce kół dopiero poniżej ~250 km/h (lot 17:54: hamowanie przy 427 km/h → obrót na pasie)
                    rolloutNoseDown = true;
                    // na pasie czy obok? (d – odległość przed progiem; za progiem ujemna)
                    double len = (Surf(rwyLatB, rwyLonB, rwyAlt) - Surf(rwyLatA, rwyLonA, rwyAlt)).magnitude;
                    double past = -d;                                              // metry za progiem
                    bool onRwy = past >= -50 && past <= len + 50 && Math.Abs(y) <= 60;
                    double vsTd = Math.Abs(vessel.verticalSpeed);
                    string verdict = onRwy
                        ? "NA PASIE – " + past.ToString("F0", Inv) + " m za progiem, " + Math.Abs(y).ToString("F0", Inv) + " m od osi"
                        : "POZA PASEM – " + (Math.Sqrt(Math.Max(0, Math.Max(-past, past - len)) * Math.Max(0, Math.Max(-past, past - len)) + y * y) / 1000).ToString("F1", Inv) +
                          " km od pasa (" + (past < 0 ? (-past / 1000).ToString("F1", Inv) + " km przed progiem" : past > len ? ((past - len) / 1000).ToString("F1", Inv) + " km za końcem" : "na wysokości pasa") +
                          ", " + (Math.Abs(y) / 1000).ToString("F1", Inv) + " km w bok)";
                    LandingVerdict = verdict;
                    FlightLogger.Event("Przyziemienie " + verdict + ", " + (vessel.srfSpeed * 3.6).ToString("F0", Inv) + " km/h, opadanie " + vsTd.ToString("F1", Inv) + " m/s");
                    ScreenMessages.PostScreenMessage("Przyziemienie " + verdict, 8f, ScreenMessageStyle.UPPER_CENTER, onRwy ? Color.green : Color.red);
                    approachPhase = "dobieg";
                }
                HookSteer();
                bool wb = vessel.srfSpeed < vp.wheelBrakeV;
                if (wb != brakesOut) { brakesOut = wb; vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, wb); }
                // Spadochrony hamujące dopiero poniżej ~250 km/h (lot 18:57: spadochron na ogonie, nad środkiem masy,
                // przy 330 km/h zadarł nos i Buran znów wzleciał na ~30 m – „kangur”). W Buranie: po opuszczeniu przedniej goleni.
                if (wb && !chuteDone)
                {
                    chuteDone = true;
                    foreach (Part p in vessel.parts)
                        foreach (ModuleParachute c in p.FindModulesImplementing<ModuleParachute>())
                            if (c.deploymentState == ModuleParachute.deploymentStates.STOWED) c.Deploy();
                }
                steerHdg = CenterlineHeading(pos, up);
                SetF(ap, "HeadingTarget", steerHdg);
                if (vessel.srfSpeed < 3) { steerHdg = double.NaN; vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, true); StopApproach(); approachPhase = "stop"; }
                return;
            }
            if (landedDone)
            {
                // 1.67.1: odbicie po przyziemieniu („kangur”, Tu-95 24.12 03:28: po odbiciu podejście wróciło do ścieżki
                // i automat ciągu dał pełną moc – wzleciał na 340 m i rozbił się przy kolejnych przyziemieniach).
                // Teraz: silnik na jałowy, skrzydła poziomo, kurs osi pasa, łagodne opadanie aż koła znów dotkną.
                if (vp.powered) { if (GetB(ap, "SpeedHoldEnabled")) Call(ap, "DisableSpeedHold"); FlightInputHandler.state.mainThrottle = 0f; }
                if (!GetB(ap, "VertSpeedHoldEnabled")) Call(ap, "EnableVertSpeedHold");
                SetF(ap, "VertSpeedTarget", hr > 10 ? -2.0 : -0.8);
                SetF(ap, "RollLimit", 5.0);
                steerHdg = CenterlineHeading(pos, up);
                SetF(ap, "HeadingTarget", steerHdg);
                if (approachPhase != "odbicie – siadam") FlightLogger.Event("Odbicie po przyziemieniu – silnik na jałowy, łagodne opadanie, h " + hr.ToString("F0", Inv) + " m");
                approachPhase = "odbicie – siadam";
                return;
            }

            Vector3d relH = rel - up * Vector3d.Dot(rel, up);
            double dThr = relH.magnitude;                                         // do progu po ziemi (prosto)
            Vector3d north = Vector3d.Exclude(up, b.transform.up).normalized;
            Vector3d east = Vector3d.Cross(up, north).normalized;
            double vs, hdg;
            // „za blisko / za progiem” tylko wysoko – lot 2026-11-20 16:19: Buran był idealnie na osi 3,6 km przed progiem
            // na 950 m, a przy d < 3 km warunek „d < 3000” przełączył go na dolot do punktu 12 km przed pasem – odbił w bok
            // i usiadł 4 km od pasa. Nisko na krótkiej prostej zostajemy na ścieżce.
            if (!hacFinal && hr < flH) { hacFinal = true; FlightLogger.Event("Podejście (HAC): poniżej 450 m nad terenem – końcówka"); }
            double easH = Math.Sqrt(2 * vessel.dynamicPressurekPa * 1000 / 1.225);
            double hacRoll = 45; bool hacBrake = false;
            bool farAway = !hacFinal;
            if (!hacFinal && HacStep(pos, h, easH, y, out hdg, out vs, out hacRoll, out hacBrake))
            {
                // HAC prowadzi: kurs, opadanie, przechylenie i hamulec z HacStep
            }
            else
            {
                // kurs: punkt na osi pasa przed nami (marchewka)
                double L = Math.Max(1500, Math.Min(8000, Math.Max(d, 0) * 0.4));
                Vector3d carrot = thrPos + rwyDir * (L - d);     // L przed Buranem na osi (także za progiem – lot 17:54: punkt stał 1,5 km za progiem i po jego minięciu kurs uciekł o 20°)
                Vector3d to = carrot - pos;
                to -= up * Vector3d.Dot(to, up);
                hdg = (Math.Atan2(Vector3d.Dot(to, east), Vector3d.Dot(to, north)) * 180 / Math.PI + 360) % 360;

                // Końcówka jak w Buranie/Shuttle: stroma ścieżka 19° celuje ~2,5 km przed progiem, na ~450 m wyrównanie
                // wstępne na łagodną ścieżkę 1,5° z przyziemieniem ~600 m za progiem, poniżej 30 m końcowe wyrównanie.
                // Lot 17:54: ścieżka celowała 900 m przed progiem, wyrównanie od 550 m nie zdążyło zejść – próg na 130 m
                // przy 545 km/h, przyziemienie 2,5 km za progiem przy 427 km/h.
                if (hr < flF && Math.Abs(y) < 1500 && d < 2000) { vs = -Math.Max(vp.tdVs, hr * 0.1); approachPhase = "wyrównanie końcowe"; }   // 0,8 m/s dawało ~1,8 km „pływania” nad pasem
                else if (hr < Math.Min(20, flF)) { vs = -Math.Min(1.0, vp.tdVs); approachPhase = "przyziemienie"; }
                else if (h < flH && d < 8000 && d > -3000 && Math.Abs(y) < 1500)
                {
                    double tf = Math.Tan(vp.flareDeg * Math.PI / 180);
                    double ht = (d + vp.flareTd) * tf;
                    vs = -vh * tf + 0.15 * (ht - h);
                    vs = Math.Max(vs, -30); approachPhase = "wyrównanie (" + vp.flareDeg.ToString("0.#", Inv) + "°)";
                }
                else
                {
                    // stroma ścieżka jak w Buranie: 17–22° (tu 19°), punkt kluczowy ~12,5 km przed pasem na ~4 km
                    double ht = SteepPathHeight(d);
                    vs = -vh * Math.Tan(SteepPathDeg * Math.PI / 180) + 0.08 * (ht - h);
                    approachPhase = vp.powered ? "ścieżka " + SteepPathDeg.ToString("0.#", Inv) + "°" : "stroma ścieżka 19°";
                    double vsMin = -vh * Math.Tan(vp.belowPathDeg * Math.PI / 180);
                    lowEnergy = false;
                    if (vs > vsMin) { vs = vsMin; approachPhase = "PONIŻEJ ścieżki – najlepszy lot ślizgowy"; lowEnergy = true; }
                }
            }
            // Wyrównanie nad terenem zawsze poniżej ~550 m nad gruntem – także gdy Buran nie jest nad samym pasem
            // (lot 12:29: usiadł 6 km przed progiem bez wyrównania, 385 km/h i 8 m/s opadania – wyrównanie było tylko „przy pasie”).
            if (hr >= Math.Min(20, flF) && hr < flH && !approachPhase.StartsWith("wyrównanie"))
            {
                vs = Math.Max(-25, -Math.Max(1.5, hr * 0.08));
                approachPhase = "wyrównanie nad terenem";
            }
            SetF(ap, "HeadingTarget", hdg);

            // Utrzymanie prędkości (prędkość równoważna EAS – to ona decyduje o nośności, nie prędkość prawdziwa):
            // wysoko w rzadkim powietrzu Buran musi lecieć dużo szybciej i stromiej. Lot 2026-11-19 17:32: na 20 km
            // autopilot trzymał łagodne schodzenie 5°, prędkość spadła z 350 do 30 m/s i Buran wpadł w płaski korkociąg.
            // Cel: EAS ~150 m/s w dolocie, ~110 m/s na ścieżce, przy przyziemieniu zostawiamy wyrównanie.
            double easNow, vSt, aoaNow;
            StallLevel = StallCheck(out easNow, out vSt, out aoaNow);
            if (hr >= Math.Min(20, flF) && approachPhase != "przyziemienie")
            {
                bool flare = approachPhase.StartsWith("wyrównanie");
                // Buran: szybowanie przed lądowaniem 450–540 km/h (≈125–150 m/s), przyziemienie 300–320 km/h (≈86 m/s)
                // przy braku energii – prędkość najlepszego szybowania (~1,4× przeciągnięcia), nie nurkowanie po 140 m/s EAS
                // (lot 12:29: trzymanie 140 m/s dawało opadanie 25–30 m/s i Buran zjadł zapas wysokości)
                double easT = flare ? vp.flareEasK * vSt : lowEnergy && !vp.powered ? 1.4 * vSt : farAway ? Math.Max(150, 1.8 * vSt) : Math.Max(vp.appEas, vp.appEasK * vSt);
                if (farAway) easT = 1.25 * vSt;   // HAC ma własne sterowanie prędkością – tu tylko ochrona przed przeciągnięciem
                if (vp.powered)
                {
                    // MiG-105: automat ciągu trzyma prędkość na ścieżce (EAS → prędkość prawdziwa dla MechJeba); w wyrównaniu
                    // końcowym silnik na jałowy bieg, żeby samolot usiadł, a nie „pływał” nad pasem
                    double rhoA = Math.Max(0.05, vessel.atmDensity);
                    bool idle = approachPhase == "wyrównanie końcowe";
                    if (idle) { if (GetB(ap, "SpeedHoldEnabled")) Call(ap, "DisableSpeedHold"); FlightInputHandler.state.mainThrottle = 0f; }
                    else
                    {
                        SetF(ap, "SpeedTarget", easT * Math.Sqrt(1.225 / rhoA));
                        if (!GetB(ap, "SpeedHoldEnabled")) Call(ap, "EnableSpeedHold");
                    }
                }
                if (vp.powered && !flare && easNow > 1.1 * easT)
                {
                    // za szybko mimo jałowego biegu (samolot o dużej doskonałości na stromej ścieżce): płycej, prędkość
                    // ważniejsza niż ścieżka – ścieżka i tak dogoni, gdy zwolni
                    double k = Math.Max(0.3, 1 - 3 * (easNow / easT - 1.1));
                    vs = Math.Max(vs, vs * k);
                    approachPhase += " (EAS " + easNow.ToString("F0", Inv) + "/" + easT.ToString("F0", Inv) + " m/s – za szybko, płycej)";
                }
                if (easNow < easT - (vp.powered ? 8 : 0))
                {
                    vs = Math.Min(vs, -vh * Math.Tan(4 * Math.PI / 180) - 1.5 * (easT - easNow));
                    approachPhase += " (EAS " + easNow.ToString("F0", Inv) + " m/s – za wolno, nos w dół)";
                }
                // Przechylenie zabiera nośność – przy małej prędkości ostrożne zakręty (lot 18:25: zakręt 45° na 17 km
                // przy EAS ~85 m/s skończył się korkociągiem).
                double rollLim = easNow < 1.3 * vSt ? 10 : easNow < 1.6 * vSt ? 20 : easNow < 2.0 * vSt ? 30 : 45;
                if (farAway) rollLim = hacRoll;
                // Wspomaganie silnikami (OK-GLI ma AL-31): za mało energii albo blisko przeciągnięcia wysoko nad ziemią –
                // pełny ciąg; po odzyskaniu prędkości i powrocie na ścieżkę – znów szybowanie jak Buran.
                if (jetsAvail && !flare && !vp.powered)
                {
                    bool need = hr > 150 && (lowEnergy || easNow < 1.3 * vSt || StallLevel >= 1);
                    if (need && !jetAssist) { jetAssist = true; JetsOn(); FlightLogger.Event("Podejście: wspomaganie silnikami – " + (lowEnergy ? "poniżej ścieżki" : "mała prędkość") + ", EAS " + easNow.ToString("F0", Inv) + " m/s, h " + h.ToString("F0", Inv) + " m"); }
                    else if (jetAssist && !lowEnergy && easNow > 1.55 * vSt && StallLevel == 0) { jetAssist = false; JetsOff(); FlightLogger.Event("Podejście: silniki wyłączone – z powrotem na ścieżce, EAS " + easNow.ToString("F0", Inv) + " m/s"); }
                    if (jetAssist) { FlightInputHandler.state.mainThrottle = 1f; approachPhase += " + silniki"; }
                }
                else if (jetAssist) { jetAssist = false; JetsOff(); FlightLogger.Event("Podejście: silniki wyłączone przed wyrównaniem"); }
                if (SpinRecovery(ap, easNow, vSt, aoaNow, hr, d, h)) return;
                if (StallLevel == 2)
                {
                    // przeciągnięcie / korkociąg: skrzydła poziomo, kurs bieżący, nos w dół – aż odzyska prędkość
                    vs = Math.Min(vs, -vh * Math.Tan(25 * Math.PI / 180) - 30);
                    rollLim = 0;
                    SetF(ap, "HeadingTarget", vessel.srf_velocity.magnitude > 1 ? HeadingOf(vessel.srf_velocity, up, north, east) : hdg);
                    approachPhase = "PRZECIĄGNIĘCIE – wyprowadzam (skrzydła poziomo, nos w dół)";
                }
                SetF(ap, "RollLimit", rollLim);
                // hamulec aerodynamiczny przy nadmiarze prędkości
                // hamulec (rozchylony ster kierunku w Buranie) trzyma prędkość na stromej ścieżce
                bool wantBrakes = farAway ? hacBrake : easNow > vp.brakeEas || (flare && easNow > 1.25 * vSt && hr > 15) || (vp.powered && hasAirbrakes && !flare && easNow > 1.15 * easT);   // 1.68.1: bez hamulców aerodynamicznych grupa Brakes przełączała klapy Tu-95
                if (wantBrakes != brakesOut) { brakesOut = wantBrakes; vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, wantBrakes); }
            }
            vs = Math.Max(-250, Math.Min(0, vs));
            // statek z silnikami (OK-GLI) wchodzi na ścieżkę z lotu poziomego: zadana prędkość pionowa zmienia się
            // płynnie (≤ 4 m/s na sekundę), żeby autopilot nie pchał gwałtownie nosa w dół. Orbitalny Buran – bez zmian.
            if (jetsAvail)
            {
                double dtA = Math.Max(0.005, TimeWarp.fixedDeltaTime);
                if (double.IsNaN(vsCmdPrev)) vsCmdPrev = vessel.verticalSpeed;
                vs = Math.Max(vs, vsCmdPrev - 4.0 * dtA);
                vsCmdPrev = vs;
            }
            SetF(ap, "VertSpeedTarget", vs);

            if (!gearDone && hr < vp.gearH)
            {
                // 1.71.3: poza grupą Gear wypuszczam też bezpośrednio każde schowane koło (MiG-105: podwozie w grupie Custom07),
                // „wypuszczone” dopiero, gdy wszystkie są w stanie Deployed
                gearDone = true; gearWaitUT = Planetarium.GetUniversalTime();
                vessel.ActionGroups.SetGroup(KSPActionGroup.Gear, true);
                int n = 0;
                foreach (Part p in vessel.parts)
                    foreach (ModuleWheels.ModuleWheelDeployment w in p.FindModulesImplementing<ModuleWheels.ModuleWheelDeployment>())
                        if (w.fsm != null && w.fsm.currentStateName == "Retracted") { w.ActionToggle(KSPActionType.Activate); n++; }
                FlightLogger.Event("Podwozie: wypuszczanie (h " + hr.ToString("F0", Inv) + " m" + (n > 0 ? ", kół wypuszczanych bezpośrednio: " + n : "") + ")");
                gearReported = false;
            }
            if (gearDone && !gearReported)
            {
                int down = 0, all = 0;
                foreach (Part p in vessel.parts)
                    foreach (ModuleWheels.ModuleWheelDeployment w in p.FindModulesImplementing<ModuleWheels.ModuleWheelDeployment>())
                    { all++; if (w.fsm != null && w.fsm.currentStateName == "Deployed") down++; }
                if (all == 0 || down == all) { gearReported = true; FlightLogger.Event("Podwozie wypuszczone" + (all > 0 ? " (" + all + " kół)" : "")); }
                else if (Planetarium.GetUniversalTime() - gearWaitUT > 20) { gearReported = true; FlightLogger.Event("UWAGA: podwozie nie wypuszczone – " + down + "/" + all + " kół po 20 s"); ScreenMessages.PostScreenMessage("PODWOZIE NIE WYPUSZCZONE: " + down + "/" + all, 10f, ScreenMessageStyle.UPPER_CENTER, Color.red); }
            }
            if (Planetarium.GetUniversalTime() > nextALog) { nextALog = Planetarium.GetUniversalTime() + 10; FlightLogger.Event("Podejście: " + approachPhase + " d=" + (d / 1000).ToString("F1", Inv) + " km h=" + h.ToString("F0", Inv) + " m v=" + vessel.srfSpeed.ToString("F0", Inv)); }
            approachPhase += "  do progu " + (dThr / 1000).ToString("F1", Inv) + " km, d=" + (d / 1000).ToString("F1", Inv) + " km  h=" + h.ToString("F0", Inv) + " m  boczna=" + y.ToString("F0", Inv) + " m";
        }
    }
}
