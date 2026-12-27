using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: podejście samolotowe, lot po kręgu, koło przednie, korkociąg, przeciągnięcie.</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ podejście i lądowanie

        private Vector3d Surf(double lat, double lon, double alt)
        {
            CelestialBody b = vessel.mainBody;
            return b.GetWorldSurfacePosition(lat, lon, alt) - b.position;
        }

        /// <summary>Odległość [m] do progu pasa wzdłuż osi pasa (dodatnia przed progiem).</summary>
        private double RunwayDistance()
        {
            if (!rwySet) return double.NaN;
            if (!approachOn) ChooseRunwayEnd();
            Vector3d rel = (vessel.CoMD - vessel.mainBody.position) - thrPos;
            return -Vector3d.Dot(rel, rwyDir);
        }

        private void ChooseRunwayEnd()
        {
            Vector3d a = Surf(rwyLatA, rwyLonA, rwyAlt), b = Surf(rwyLatB, rwyLonB, rwyAlt);
            Vector3d ab = (b - a).normalized;
            Vector3d v = vessel.srf_velocity;
            Vector3d up = a.normalized;
            Vector3d vh = (v - up * Vector3d.Dot(v, up)).normalized;
            // lądujemy w kierunku bliższym obecnemu kursowi
            if (Vector3d.Dot(vh, ab) >= 0) { thrPos = a; rwyDir = ab; } else { thrPos = b; rwyDir = -ab; }
            Vector3d north = Vector3d.Exclude(up, vessel.mainBody.transform.up).normalized;
            Vector3d east = Vector3d.Cross(up, north).normalized;
            rwyHeading = (Math.Atan2(Vector3d.Dot(rwyDir, east), Vector3d.Dot(rwyDir, north)) * 180 / Math.PI + 360) % 360;
        }

        private object Airplane()
        {
            object core = Core();
            return core != null ? Module(core, "MechJebModuleAirplaneAutopilot") : null;
        }

        internal static void SetF(object o, string name, object value)
        {
            FieldInfo f = o.GetType().GetField(name, Flags);
            if (f == null) return;
            if (f.FieldType.Name.StartsWith("Editable"))
            {
                object e = f.GetValue(o);
                PropertyInfo val = e.GetType().GetProperty("Val", Flags);
                if (val != null) val.SetValue(e, Convert.ChangeType(value, val.PropertyType, Inv), null);
            }
            else f.SetValue(o, Convert.ChangeType(value, f.FieldType, Inv));
        }

        internal static bool GetB(object o, string name)
        {
            FieldInfo f = o.GetType().GetField(name, Flags);
            return f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(o);
        }

        internal static double GetD(object o, string name)
        {
            FieldInfo f = o.GetType().GetField(name, Flags);
            if (f == null) return double.NaN;
            object v = f.GetValue(o);
            if (f.FieldType.Name.StartsWith("Editable")) { PropertyInfo val = v.GetType().GetProperty("Val", Flags); v = val != null ? val.GetValue(v, null) : null; }
            try { return Convert.ToDouble(v, Inv); } catch { return double.NaN; }
        }

        internal static void Call(object o, string name)
        {
            MethodInfo m = o.GetType().GetMethod(name, Type.EmptyTypes);
            if (m != null) m.Invoke(o, null);
        }

        private void StartApproach()
        {
            if (!rwySet) { LastMessage += "\nBrak „runway” w programie."; return; }
            object ap = Airplane();
            if (ap == null) { LastMessage += "\nMechJeb: brak Aircraft Autopilot."; return; }
            ReleaseAttitude();
            ChooseRunwayEnd();
            HacInit();
            {
                // już na prostej (OK-GLI po kręgu, albo Buran na osi pasa): od razu końcówka; inaczej tor przez HAC
                Vector3d pos0 = vessel.CoMD - vessel.mainBody.position, rel0 = pos0 - thrPos;
                double d0 = -Vector3d.Dot(rel0, rwyDir), y0 = Vector3d.Dot(rel0, Vector3d.Cross(pos0.normalized, rwyDir).normalized * -1);
                Vector3d vel0 = vessel.srf_velocity; double psi0 = Mod(Math.Atan2(Vector3d.Dot(vel0, hacE), Vector3d.Dot(vel0, hacN)) * 180 / Math.PI, 360);
                hacFinal = d0 > 0 && d0 < 25000 && Math.Abs(y0) < 1500 && Math.Abs(W180(psi0 - rwyHeading)) < 30;
                if (s1k1 && Math.Abs(W180(rwyHeading - s1k1Course)) > 90) hacFinal = false;   // 1K1: kurs lądowania z programu
                if (VehicleProfile.Current.powered)
                {
                    // 1.71.3: samolot z silnikiem poza prostą – krąg z dołączeniem w locie (prowadzi na lotnisko). Było: zawsze „na
                    // prostej” – MiG-105 27.12 15:10 po wejściu 120 km od pasa leciał stałym kursem 341° obok lotniska.
                    if (!hacFinal)
                    {
                        FlightLogger.Event("Podejście: samolot z silnikiem poza prostą (wzdłuż osi " + (d0 / 1000).ToString("F0", Inv) + " km, w bok " + (y0 / 1000).ToString("F0", Inv) + " km) – dołączam do kręgu");
                        StartPattern("join");
                        return;
                    }
                    hacFinal = true;   // bez HAC (to zarządzanie energią szybowca)
                }
                if (!hacFinal)
                {
                    double h0 = vessel.altitude - rwyAlt;
                    HacOpt o = HacPick(HacP(pos0), psi0, vessel.srfSpeed, h0);
                    HacApply(o);
                    FlightLogger.Event("Podejście (HAC): pas kurs " + rwyHeading.ToString("F0", Inv) + "°, okrąg " + (hacSide > 0 ? "w prawo" : "w lewo") + ", wyjście " + (hacXa / 1000).ToString("F0", Inv) + " km przed progiem, tor " + (o.L / 1000).ToString("F0", Inv) + " km, zapas energii " + o.exc.ToString("F0", Inv) + " m");
                }
            }
            // 1.71.3: podejście z silnikiem (poweredApproach = true) – silniki odrzutowe włączane jak w StartPattern (MiG-105 po powrocie
            // z orbity: RD-36-35K wyłączony, a JetsOn działa tylko dla profili bez silnika)
            if (VehicleProfile.Current.powered) JetsActivate("podejście z silnikiem");
            jetsAvail = HasJets(); jetAssist = false; vsCmdPrev = double.NaN;
            hasAirbrakes = false;
            foreach (Part p in vessel.parts) if (p.FindModuleImplementing<ModuleAeroSurface>() != null) { hasAirbrakes = true; break; }
            object pool = Users(ap);
            if (pool != null) PoolCall(pool, "Add");
            SetF(ap, "PitchDownLimit", 35.0);
            SetF(ap, "PitchUpLimit", 25.0);
            SetF(ap, "RollLimit", 45.0);
            SetF(ap, "BankAngle", 35.0);
            SetF(ap, "HeadingTarget", rwyHeading);
            SetF(ap, "VertSpeedTarget", vessel.verticalSpeed);
            Call(ap, "DisableAltitudeHold");    // po „takeoff”/АП-105 mogło zostać trzymanie wysokości
            Call(ap, "EnableHeadingHold");
            Call(ap, "EnableVertSpeedHold");
            approachOn = true; gearDone = false; landedDone = false; LandingVerdict = ""; rolloutNoseDown = false; chuteDone = false;
            FlightLogger.Event("Podejście: pas kurs " + rwyHeading.ToString("F0", Inv) + "°, odległość " + (RunwayDistance() / 1000).ToString("F1", Inv) + " km");
        }


        // ------------------------------------------------------------------ lot próbny po kręgu (jak OK-GLI)
        // Analog Burana OK-GLI (BTS-002) z silnikami odrzutowymi latał w latach 1985–88 próby automatycznego podejścia
        // i lądowania. Tu: start z pasa, wznoszenie na 4 km, krąg z czterema zakrętami (lewy), na prostej do lądowania
        // silniki na jałowy bieg i dalej zwykłe podejście Burana (stroma ścieżka 19°, wyrównanie, przyziemienie).
        private bool patternOn, patAirborne, patGearUp;
        private bool jetsAvail, jetAssist;
        private double vsCmdPrev = double.NaN;
        private string patternPhase = "";
        private readonly List<Vector2d> patWps = new List<Vector2d>();
        private int patWp;
        private static double PatBank { get { return Tun.D("pat.bank"); } }       // przechylenie w zakrętach kręgu
        private double patR, patDInt;            // promień zakrętu, odległość wejścia na ścieżkę 19° (od progu)
        public List<Vector2d> PatternCorners { get { return patWps; } }
        public int PatternLeg { get { return patWp; } }
        public bool PatternActive { get { return patternOn; } }
        public double GlideInterceptD { get { return patDInt > 0 ? patDInt : PatAlt / Math.Tan(SteepPathDeg * Math.PI / 180) + SteepPathAim; } }
        /// <summary>Próg i kierunek lądowania (wektory względem środka ciała) – dla planszetu ПА-3.</summary>
        public bool RunwayGeo(out Vector3d thr, out Vector3d dir, out double len)
        {
            thr = dir = Vector3d.zero; len = 0;
            if (!rwySet || vessel == null) return false;
            Vector3d a = Surf(rwyLatA, rwyLonA, rwyAlt), b = Surf(rwyLatB, rwyLonB, rwyAlt);
            len = (b - a).magnitude;
            if (patternOn || approachOn) { thr = thrPos; dir = rwyDir; return true; }
            Vector3d up = (vessel.CoMD - vessel.mainBody.position).normalized;
            Vector3d vh = Vector3d.Exclude(up, (Vector3d)vessel.srf_velocity);
            if (vh.magnitude < 1) vh = Vector3d.Exclude(up, (Vector3d)vessel.transform.up);
            Vector3d ab = (b - a).normalized;
            if (Vector3d.Dot(vh, ab) >= 0) { thr = a; dir = ab; } else { thr = b; dir = -ab; }
            return true;
        }
        private static double PatAlt { get { return Tun.D("pat.alt"); } }      // wysokość kręgu nad pasem (punkt kluczowy Burana: ~4 km, 12,5 km przed pasem)

        // 1.66: tryb kręgu – „on” start z pasa i pełny krąg (OK-GLI, MiG-105), „takeoff” tylko start i wznoszenie na wysokość
        // kręgu kursem pasa (potem trzyma wysokość, kurs i prędkość – przejmuje okno АП-105), „join” dołączenie do kręgu w locie
        private bool patTakeoffOnly, patJoin;
        public bool TakeoffDone;            // „takeoff”: wzniesiony na wysokość kręgu, autopilot trzyma kurs/wysokość/prędkość
        public bool PatternTakeoffOnly { get { return patternOn && patTakeoffOnly; } }

        private void StartPattern() { StartPattern("on"); }

        private void StartPattern(string mode)
        {
            if (!rwySet) { LastMessage += "\nBrak „runway” w programie."; return; }
            object ap = Airplane();
            if (ap == null) { LastMessage += "\nMechJeb: brak Aircraft Autopilot."; return; }
            ReleaseAttitude();
            patRelease = mode == "release"; relNext = patRelease && Running != null && Running.node != null ? NoComment(Running.node.GetValue("afterRelease")) : ""; relReady = false; relClimb = false; relLog = 0; relT = double.NaN; relSepUT = double.NaN; relParts = 0; relEnd = false;
            patTakeoffOnly = mode == "takeoff" || patRelease; patJoin = mode == "join" && !vessel.Landed; TakeoffDone = false;
            // kierunek startu = kierunek pasa najbliższy kursowi nosa; lądujemy w tym samym kierunku (próg „za plecami”).
            // W locie (dołączenie): kierunek pasa najbliższy kursowi lotu.
            Vector3d a = Surf(rwyLatA, rwyLonA, rwyAlt), b = Surf(rwyLatB, rwyLonB, rwyAlt);
            Vector3d ab = (b - a).normalized, up = a.normalized;
            Vector3d fwd = patJoin ? (Vector3d)vessel.srf_velocity : (Vector3d)vessel.ReferenceTransform.up; fwd -= up * Vector3d.Dot(fwd, up);
            if (Vector3d.Dot(fwd, ab) >= 0) { thrPos = a; rwyDir = ab; } else { thrPos = b; rwyDir = -ab; }
            Vector3d north = Vector3d.Exclude(up, vessel.mainBody.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            rwyHeading = (Math.Atan2(Vector3d.Dot(rwyDir, east), Vector3d.Dot(rwyDir, north)) * 180 / Math.PI + 360) % 360;
            double len = (b - a).magnitude;
            // Krąg prostokątny jak w lotnictwie: cztery zakręty po 90° (lewe), układ pasa: x wzdłuż kierunku lądowania od
            // progu, y w PRAWO (ta sama oś co w RunwayFrame i na planszecie ПА-3). Promień zakrętu z prędkości kręgu na
            // wysokości kręgu i przechylenia 30°; zakręt zaczyna się R przed narożnikiem, więc kończy się na nowym boku.
            // Lot 2026-11-22 02:18: stare punkty „po skosie” (1→2 i 3→4) dawały zakręty ~45° i ścinanie narożników,
            // a wyjście na prostą wypadało w złym miejscu. Teraz: 4. zakręt kończy się na osi pasa ~3 km przed miejscem
            // wejścia na stromą ścieżkę 19° (to samo miejsce co dla orbitalnego Burana), bok z wiatrem jest odpowiednio długi.
            double vStP = StallEas, rhoP = 1.225 * Math.Exp(-PatAlt / 8500.0);
            double tasP = VehicleProfile.Current.patSpeedK * vStP * Math.Sqrt(1.225 / rhoP);
            patR = tasP * tasP / (9.81 * Math.Tan(PatBank * Math.PI / 180));
            patDInt = PatAlt / Math.Tan(SteepPathDeg * Math.PI / 180) + SteepPathAim;
            VehicleProfile vp = VehicleProfile.Current;
            double W = 2 * patR + vp.patWidthPad, U = patR + vp.patUpwind, Xb = patDInt + vp.patBasePad + patR;
            patWps.Clear();
            patWps.Add(new Vector2d(len + U, 0));        // koniec prostej startowej – 1. zakręt
            patWps.Add(new Vector2d(len + U, -W));       // koniec odcinka przecinającego – 2. zakręt
            patWps.Add(new Vector2d(-Xb, -W));           // koniec boku z wiatrem – 3. zakręt
            patWps.Add(new Vector2d(-Xb, 0));            // koniec bazy – 4. zakręt (wyjście na oś pasa)
            patWps.Add(new Vector2d(0, 0));              // prosta do progu
            abOn = false; Afterburner(true, patJoin ? "dołączenie do kręgu" : "start i wznoszenie");
            UnfoldWings();
            FlightLogger.Event("Krąg: promień zakrętu " + (patR / 1000).ToString("F1", Inv) + " km (przechylenie " + PatBank.ToString("F0", Inv) + "°, TAS ~" + tasP.ToString("F0", Inv) +
                " m/s), szerokość " + (W / 1000).ToString("F1", Inv) + " km, 4. zakręt kończy się " + ((Xb - patR) / 1000).ToString("F1", Inv) + " km przed progiem, ścieżka " + SteepPathDeg.ToString("0.#", Inv) + "° od " + (patDInt / 1000).ToString("F1", Inv) + " km");
            patWp = 0; climbThrustDone = false; lastThr = -1; patAirborne = false; patGearUp = false; patFinal = false; airUT = -1; rotTarget = double.NaN; lastPitch = double.NaN; groundPitch = double.NaN;
            if (patJoin)
            {
                // w powietrzu: najbliższy bok kręgu (bez prostej startowej), podwozie już schowane
                patAirborne = true; patGearUp = true;
                Vector3d posJ = vessel.CoMD - vessel.mainBody.position, relJ = posJ - thrPos;
                Vector3d rightJ = Vector3d.Cross(posJ.normalized, rwyDir).normalized;
                Vector2d P = new Vector2d(Vector3d.Dot(relJ, rwyDir), Vector3d.Dot(relJ, rightJ));
                double best = double.MaxValue;
                for (int k = 1; k < patWps.Count; k++)
                {
                    Vector2d A0 = patWps[k - 1], B0 = patWps[k], u0 = B0 - A0;
                    double t = Math.Max(0, Math.Min(1, Vector2d.Dot(P - A0, u0) / Math.Max(1, u0.sqrMagnitude)));
                    double dd = (A0 + u0 * t - P).magnitude;
                    if (dd < best) { best = dd; patWp = k; }
                }
                FlightLogger.Event("Krąg: dołączenie w locie – najbliższy bok nr " + patWp + " (" + (best / 1000).ToString("F1", Inv) + " km)");
            }
            JetsActivate("start");
            vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, false);
            vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
            object pool = Users(ap);
            if (pool != null) PoolCall(pool, "Add");
            SetF(ap, "PitchDownLimit", 15.0); SetF(ap, "PitchUpLimit", 20.0);
            SetF(ap, "RollLimit", PatBank + 5); SetF(ap, "BankAngle", PatBank);
            SetF(ap, "HeadingTarget", rwyHeading); SetF(ap, "VertSpeedTarget", 0.0);
            Call(ap, "EnableHeadingHold"); Call(ap, "EnableVertSpeedHold");
            SetF(ap, "SpeedTarget", patJoin ? Math.Max(50, vessel.srfSpeed) : 200.0); Call(ap, "EnableSpeedHold");
            patternOn = true; patternPhase = patJoin ? "dołączenie do kręgu" : "rozbieg";
            FlightLogger.Event("Krąg: start z pasa kurs " + rwyHeading.ToString("F0", Inv) + "°, krąg lewy na " + PatAlt.ToString("F0", Inv) + " m");
        }

        private void StopPattern()
        {
            if (!patternOn) return;
            patternOn = false;
            object ap = Airplane();
            if (ap == null) return;
            Call(ap, "DisableSpeedHold");
            if (!approachOn) { Call(ap, "DisableVertSpeedHold"); Call(ap, "DisableHeadingHold"); object pool = Users(ap); if (pool != null) PoolCall(pool, "Remove"); }
        }

        /// <summary>„takeoff”: po oderwaniu wznoszenie kursem pasa (z nadmiaru prędkości) na wysokość kręgu; potem trzymanie
        /// wysokości, kursu i prędkości kręgu przez autopilot samolotowy MechJeba (dalej steruje okno АП-105).</summary>
        private void TakeoffClimb(object ap, Vector3d pos, Vector3d up, double h, double easNow, double vSt)
        {
            VehicleProfile vp = VehicleProfile.Current;
            if (patRelease && (relClimb || patGearUp)) { ReleaseClimb(ap, h, easNow, vSt); return; }
            double vs = Math.Max(-vp.climbMax, Math.Min(vp.climbMax, 0.05 * (PatAlt - h)));
            if (vs > 0) vs = Math.Min(vs, Math.Max(1.0, (easNow - vp.climbK * vSt) * 0.8));
            vs += SpeedLimiter.VsBoost(vessel);                     // 1.70: ogranicznik prędkości – najpierw wznoszenie
            if (StallLevel >= 1) vs = Math.Min(vs, 0.0);
            if (h < 100) vs = Math.Max(vs, 0.0);
            SetF(ap, "HeadingTarget", rwyHeading);
            SetF(ap, "VertSpeedTarget", vs);
            SetF(ap, "RollLimit", 15.0);
            patternPhase = "start: wznoszenie kursem pasa " + rwyHeading.ToString("F0", Inv) + "°, h " + h.ToString("F0", Inv) + " / " + PatAlt.ToString("F0", Inv) + " m, EAS " + easNow.ToString("F0", Inv) + " m/s";
            if (Planetarium.GetUniversalTime() > nextALog) { nextALog = Planetarium.GetUniversalTime() + 10; FlightLogger.Event("Krąg: " + patternPhase); }
            if (h < PatAlt - 30) return;
            // na wysokości: trzymanie wysokości (MechJeb: AltitudeTarget ASL, VertSpeedTarget = najwyższa prędkość pionowa)
            SetF(ap, "AltitudeTarget", rwyAlt + PatAlt);
            SetF(ap, "VertSpeedTarget", 10.0);
            SetF(ap, "RollLimit", PatBank);
            Call(ap, "EnableAltitudeHold");
            patternOn = false; TakeoffDone = true; patternPhase = "";
            if (abOn) Afterburner(false, "koniec wznoszenia");
            FlightLogger.Event("Start: wysokość " + h.ToString("F0", Inv) + " m – autopilot trzyma kurs " + rwyHeading.ToString("F0", Inv) + "°, wysokość " + PatAlt.ToString("F0", Inv) + " m, prędkość");
        }

        // ------------------------------------------------------------------ 1.69.3: nosiciel – wznoszenie do zrzutu
        public bool ReleaseReady { get { return relReady; } }
        /// <summary>1.70: program sam dodaje do prędkości pionowej dodatek ogranicznika (start/rozpędzanie) – ogranicznik nie pisze wtedy do MechJeba.</summary>
        public bool ClimbsWithLimiter { get { return patternOn && patTakeoffOnly && patAirborne && !relEnd; } }
        private bool patRelease, relReady, relClimb; private double relLog;

        /// <summary>Kurs [°] na orbitę o nachyleniu inc [°] z szerokości lat [°], z poprawką na obrót planety (prędkość orbitalna
        /// na 200 km). Bajkonur 45,9° N, 51,6° → ~62°. north = false: gałąź południowa (kurs 180° − kurs).</summary>
        public static double InclinationHeading(CelestialBody b, double lat, double inc, bool north)
        {
            double cl = Math.Cos(lat * Math.PI / 180), ci = Math.Cos(inc * Math.PI / 180);
            double sinA = Math.Max(-1, Math.Min(1, ci / Math.Max(1e-6, cl)));       // nachylenie < szerokości: najbliżej – na wschód
            double azI = Math.Asin(sinA);
            double vOrb = Math.Sqrt(b.gravParameter / (b.Radius + 200000)), vRot = 2 * Math.PI * b.Radius * cl / Math.Max(1, b.rotationPeriod);
            double az = Math.Atan2(vOrb * Math.Sin(azI) - vRot, vOrb * Math.Cos(azI)) * 180 / Math.PI;
            if (!north) az = 180 - az;
            return (az + 360) % 360;
        }

        /// <summary>„pattern = release”: rozpędzanie nosiciela do zwolnienia (GSR Spirali: Mach 6, ~28 km). Po schowaniu podwozia od razu
        /// wznoszenie (bez poziomego lotu), wysokość prowadzona z ciśnienia dynamicznego: zadane q rośnie z Machem od rel.q0 (do rel.qMach0)
        /// do rel.q1 (od rel.qMach1), cel = wysokość, na której przy obecnej prędkości q byłoby zadane; prędkość pionowa = przyrost tej
        /// wysokości + rel.kH × uchyb, zmiany łagodne (przy Mach 5 zmiana toru o 1° to ~26 m/s pionowo). Automat prędkości nie daje q
        /// ponad rel.qCapK × zadane. Kurs na orbitę rel.inc z bieżącej szerokości, zakręt nisko (przed rel.turnMach) z przechyleniem
        /// rel.bankLow, wyżej najwyżej rel.bankHigh. Koniec przy rel.mach albo rel.alt: tor rel.endGamma° w górę, „gotowy do zwolnienia”,
        /// zapis gry, bez przyspieszenia czasu. Lot 26.12 03:46 (stałe 50 m/s i 100 % gazu): 382 kPa na 11,8 km i utrata kontroli.
        /// Model offline (tools/gsr_model): M6 na 27,9 km po ~590–810 s, q najwyżej ~46 kPa, przeciążenie 1,2 g.</summary>
        private void ReleaseClimb(object ap, double h, double easNow, double vSt)
        {
            VehicleProfile vp = VehicleProfile.Current;
            double inc = Tun.D("rel.inc"), relAlt = Tun.D("rel.alt"), relMach = Tun.D("rel.mach");
            bool north = Tun.D("rel.south") < 0.5;
            double hdg = InclinationHeading(vessel.mainBody, vessel.latitude, inc, north);
            double V = Math.Max(50, vessel.srfSpeed), M = vessel.mach, hAsl = vessel.altitude, q = vessel.dynamicPressurekPa;
            double nowUT = Planetarium.GetUniversalTime(), dt = double.IsNaN(relT) ? 0.02 : Math.Max(0.005, nowUT - relT);
            relT = nowUT;
            // zadane q z Macha
            double q0 = Tun.D("rel.q0"), m0 = Tun.D("rel.qMach0"), q1 = Tun.D("rel.q1"), m1 = Tun.D("rel.qMach1");
            double qT = M <= m0 ? q0 : M >= m1 ? q1 : q0 + (q1 - q0) * (M - m0) / Math.Max(0.01, m1 - m0);
            if (!relClimb)
            {
                relClimb = true; relVs = vessel.verticalSpeed; relHt = double.NaN; relDht = 0; relEnd = false; relEndUT = 0; relParts = vessel.parts.Count; relGamMax = -90;
                FlightLogger.Event("Rozpędzanie: start wznoszenia (h " + h.ToString("F0", Inv) + " m) – kurs " + hdg.ToString("F1", Inv) + "° na orbitę " + inc.ToString("0.#", Inv) + "° z szerokości " +
                    vessel.latitude.ToString("F2", Inv) + "°, q " + q0.ToString("0", Inv) + "→" + q1.ToString("0", Inv) + " kPa (M " + m0.ToString("0.##", Inv) + "–" + m1.ToString("0.##", Inv) + "), koniec Mach " +
                    relMach.ToString("0.#", Inv) + " / " + (relAlt / 1000).ToString("F1", Inv) + " km");
            }
            SetF(ap, "HeadingTarget", hdg);
            SetF(ap, "RollLimit", M < Tun.D("rel.turnMach") ? Math.Min(PatBank, Tun.D("rel.bankLow")) : Tun.D("rel.bankHigh"));
            double rho = Math.Max(1e-7, vessel.atmDensity);
            // ciąg startowy do wysokości redukcji (jak w kręgu), potem automat prędkości nie daje q ponad rel.qCapK × zadane
            SetF(ap, "SpeedTarget", h < vp.thrustReduceH && !relEnd ? 1000.0 : Math.Sqrt(2 * Tun.D("rel.qCapK") * qT * 1000 / rho));
            double vsT;
            if (!relEnd && (M >= relMach || hAsl >= relAlt))
            {
                // 1.71: koniec rozpędzania → podciągnięcie ze stałym tempem rel.pullRate (°/s toru). Lot 26.12 18:41: tor „10°” zmieniał się
                // ograniczeniem 2 m/s² prędkości pionowej – przy zwolnieniu był 0,7°, a rakieta przy Mach 6 i 40 kPa z ograniczeniem kąta
                // natarcia (q·α) nie mogła się wznieść (model tools/gsr_model/air2.py: spada z 27,7 km przy każdym ograniczeniu).
                relEnd = true; relEndUT = nowUT; relGamMax = -90;
                FlightLogger.Event("Rozpędzanie: koniec (Mach " + M.ToString("F2", Inv) + ", " + (hAsl / 1000).ToString("F1", Inv) + " km) – podciąganie do " + Tun.D("rel.endGamma").ToString("0", Inv) + "° toru, " + Tun.D("rel.pullRate").ToString("0.##", Inv) + "°/s");
            }
            double gamNow = Math.Asin(Math.Max(-1, Math.Min(1, vessel.verticalSpeed / V))) * 180 / Math.PI;
            ConsumeResume(nowUT, gamNow);
            if (relEnd) relGamMax = Math.Max(relGamMax, gamNow);
            if (double.IsNaN(relSepUT) && Time.realtimeSinceStartup > relChkT) { relChkT = Time.realtimeSinceStartup + 1f; CheckReleaseControllable(); }
            // 1.71.1: „gotowy” przy rel.endGamma − 1°, albo gdy tor przestał rosnąć (lot 26.12 20:02: GSR doszedł do 8,5° na 31 km
            // i tor zaczął maleć – komunikat nie przyszedł wcale), albo po 45 s
            if (relEnd && !relReady && double.IsNaN(relSepUT) && (gamNow >= Tun.D("rel.endGamma") - 1 || (relGamMax > 3 && gamNow < relGamMax - 0.3) || nowUT - relEndUT > 45))
            {
                SkipDummyStage();
                relReady = true; relReadyUT = nowUT;
                string msg = "ZRZUT: gotowy do zwolnienia – Mach " + M.ToString("F2", Inv) + ", " + (hAsl / 1000).ToString("F1", Inv) + " km, q " + q.ToString("F0", Inv) + " kPa, tor " + gamNow.ToString("F0", Inv) + "° w górę, kurs " + hdg.ToString("F1", Inv) + "°";
                FlightLogger.Event(msg + " (orbita " + inc.ToString("0.#", Inv) + "°)" + (relNext.Length > 0 ? " – po zwolnieniu sam: ДОМОЙ nosiciela, przełączenie na rakietę i program „" + relNext + "”" : ""));
                ScreenMessages.PostScreenMessage(msg + (relNext.Length > 0 ? "\nSPACJA = zwolnienie (dalej samo)" : ""), 15f, ScreenMessageStyle.UPPER_CENTER);
                if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
                if (Tun.D("rel.save") > 0.5)
                    try { GamePersistence.SaveGame(HighLogic.CurrentGame.Updated(GameScenes.FLIGHT), "przed_zwolnieniem", HighLogic.SaveFolder, SaveMode.OVERWRITE); WriteResume(); FlightLogger.Event("Zapis gry: przed_zwolnieniem (wczytanie: Alt+F9)"); }
                    catch (Exception e) { FlightLogger.Event("Zapis gry nie wyszedł: " + e.Message); }
            }
            // 1.71.1: zwolnienie wykrywane w każdej chwili rozpędzania (lot 26.12 20:18: spacja przy Mach 6,00 o 0,2 s przed końcem
            // rozpędzania – nic się nie stało, bo czekałem dopiero od podciągania)
            if (relParts > 0 && vessel.parts.Count < relParts && double.IsNaN(relSepUT))
            {
                // 1.70.1: zwolnienie wykryte – rakieta leży na grzbiecie: nosiciel przy pełnym ciągu i torze w górę wjechałby w nią
                // (zaczep daje jej ~0,1 m/s). Gaz jałowy i lekkie zniżanie – rakieta (opór ~0,7 m/s²) zostaje z przodu i wyżej.
                relSepUT = nowUT; ReleaseBlock(false, null);
                if (!relReady)
                {
                    // 1.71.2: ostrzeżenie – zwolnienie przed „gotowy” (lot 26.12 20:18: M6 poziomo, q 43 kPa)
                    string w = "UWAGA: zwolnienie PRZED „gotowy do zwolnienia” – Mach " + M.ToString("F2", Inv) + ", " + (hAsl / 1000).ToString("F1", Inv) + " km, q " + q.ToString("F0", Inv) + " kPa, tor " + gamNow.ToString("F1", Inv) + "°";
                    FlightLogger.Event(w);
                    ScreenMessages.PostScreenMessage(w, 10f, ScreenMessageStyle.UPPER_CENTER, Color.yellow);
                }
                if (relNext.Length > 0 && AutoAfterRelease()) return;
                FlightLogger.Event("Zwolnienie wykryte (" + (relParts - vessel.parts.Count) + " części mniej) – nosiciel: gaz jałowy, zniżanie " + Tun.D("rel.sepVs").ToString("0", Inv) + " m/s przez " + Tun.D("rel.sepTime").ToString("0", Inv) + " s, odejście od rakiety");
                ScreenMessages.PostScreenMessage("Nosiciel odchodzi od rakiety (gaz jałowy, zniżanie)", 6f, ScreenMessageStyle.UPPER_CENTER);
            }
            if (!double.IsNaN(relSepUT))
            {
                SetF(ap, "SpeedTarget", 0.0);
                SetF(ap, "RollLimit", 10.0);
                double sv = Tun.D("rel.sepVs");
                relVs += Math.Max(-3 * dt, Math.Min(3 * dt, sv - relVs));
                SetF(ap, "VertSpeedTarget", relVs);
                patternPhase = "odejście od rakiety, " + (nowUT - relSepUT).ToString("F0", Inv) + " s, Mach " + M.ToString("F2", Inv) + ", " + (hAsl / 1000).ToString("F1", Inv) + " km";
                if (nowUT - relSepUT > Tun.D("rel.sepTime"))
                {
                    SetF(ap, "AltitudeTarget", hAsl); SetF(ap, "VertSpeedTarget", 20.0); SetF(ap, "SpeedTarget", Math.Sqrt(2 * q1 * 1000 / rho)); Call(ap, "EnableAltitudeHold");
                    patternOn = false; TakeoffDone = true; patternPhase = "";
                    FlightLogger.Event("Nosiciel po zwolnieniu: trzymanie wysokości " + (hAsl / 1000).ToString("F1", Inv) + " km, kurs, prędkość do q " + q1.ToString("0", Inv) + " kPa – dalej ДОМОЙ albo АП-105");
                }
                return;
            }
            if (relEnd)
            {
                // tor w górę; gdy q spadnie do 60 % zadanego (albo po 90 s) – trzymanie wysokości
                vsT = V * Math.Sin(Tun.D("rel.endGamma") * Math.PI / 180);
                if (relReady && nowUT - relReadyUT > Tun.D("rel.endTime"))
                {
                    SetF(ap, "AltitudeTarget", hAsl); SetF(ap, "VertSpeedTarget", 20.0); Call(ap, "EnableAltitudeHold");
                    patternOn = false; TakeoffDone = true; patternPhase = "";
                    FlightLogger.Event("Rozpędzanie: koniec toru w górę – trzymanie wysokości " + (hAsl / 1000).ToString("F1", Inv) + " km, Mach " + M.ToString("F2", Inv));
                    return;
                }
            }
            else
            {
                // wysokość, na której przy obecnej prędkości q = zadane; przyrost tej wysokości (filtr) + uchyb
                double ht = HeightForDensity(2 * qT * 1000 / (V * V));
                if (!double.IsNaN(relHt)) relDht += Math.Min(1, dt / 2.0) * ((ht - relHt) / dt - relDht);
                relHt = ht;
                vsT = relDht + Tun.D("rel.kH") * (ht - hAsl);
                vsT = Math.Max(Tun.D("rel.vsMin"), Math.Min(Tun.D("rel.vsMax"), vsT)) + SpeedLimiter.VsBoost(vessel);
                if (vsT > 0) vsT = Math.Min(vsT, Math.Max(1.0, (easNow - vp.climbK * vSt) * 0.8));   // nie na granicy przeciągnięcia
                if (StallLevel >= 1) vsT = Math.Min(vsT, 0.0);
            }
            // łagodne zmiany zadanej prędkości pionowej (zmiana toru najwyżej ~0,25°/s, 0,5–2 m/s²)
            double rate = Math.Max(0.5, Math.Min(2.0, V * 0.004));
            if (relEnd) rate = Math.Max(rate, V * Tun.D("rel.pullRate") * Math.PI / 180);   // 1.71: podciągnięcie – tempo toru, nie 2 m/s²
            relVs += Math.Max(-rate * dt, Math.Min(rate * dt, vsT - relVs));
            SetF(ap, "VertSpeedTarget", relVs);
            patternPhase = (relEnd ? "zwolnienie: tor w górę" : "rozpędzanie") + ", Mach " + M.ToString("F2", Inv) + ", " + (hAsl / 1000).ToString("F1", Inv) + " km, q " + q.ToString("F0", Inv) + "/" + qT.ToString("F0", Inv) +
                " kPa, pionowo " + relVs.ToString("F0", Inv) + " m/s, kurs " + hdg.ToString("F1", Inv) + "°";
            if (nowUT > relLog) { relLog = nowUT + 20; FlightLogger.Event(patternPhase); }
        }

        private double relT = double.NaN, relVs, relHt = double.NaN, relDht, relEndUT, relReadyUT, relSepUT = double.NaN; private bool relEnd; private int relParts;
        private string relNext = ""; private double relGamMax = -90; private float relChkT, relBlockMsgT; private bool relBlocked;
        private const string RelLockId = "RSSB_zwolnienie_blokada";

        /// <summary>1.71.2: statek odłączany najbliższym stage'em z rozdzielaczem musi mieć sterowalną kabinę albo sondę (lot 26.12
        /// 20:02: MiG bez pilota przy minimumCrew = 1 – rakieta niesterowalna, KSP zerował gaz, ciąg 0 kN). Jeśli nie – ostrzeżenie
        /// i blokada stage'owania (rel.blockUncontrolled = 0 wyłącza blokadę, zostaje ostrzeżenie).</summary>
        private void CheckReleaseControllable()
        {
            string why = ReleasedUncontrollable(vessel);
            if (why == null) { ReleaseBlock(false, null); return; }
            bool block = Tun.D("rel.blockUncontrolled") > 0.5;
            if (block) ReleaseBlock(true, why);
            else if (relBlocked) ReleaseBlock(false, null);
            if (Time.realtimeSinceStartup > relBlockMsgT)
            {
                relBlockMsgT = Time.realtimeSinceStartup + 15f;
                string m = (block ? "ZWOLNIENIE ZABLOKOWANE" : "UWAGA") + ": odłączony statek nie będzie sterowalny – " + why +
                    (block ? ". Posadź pilota albo ustaw rel.blockUncontrolled = 0" : "");
                ScreenMessages.PostScreenMessage(m, 12f, ScreenMessageStyle.UPPER_CENTER, Color.red);
                FlightLogger.Event(m);
            }
        }

        private void ReleaseBlock(bool on, string why)
        {
            if (on == relBlocked) return;
            relBlocked = on;
            if (on) InputLockManager.SetControlLock(ControlTypes.STAGING, RelLockId);
            else { InputLockManager.RemoveControlLock(RelLockId); if (why == null && relChkT > 0) FlightLogger.Event("Zwolnienie: blokada stage'owania zdjęta"); }
        }

        /// <summary>null gdy części odłączane najbliższym stage'em z rozdzielaczem mają sterowalną kabinę/sondę (albo nic się nie
        /// odłącza), inaczej opis braku.</summary>
        internal static string ReleasedUncontrollable(Vessel v)
        {
            if (v == null || v.rootPart == null) return null;
            for (int s = v.currentStage - 1; s >= 0; s--)
            {
                var cut = new HashSet<Part>();
                foreach (Part p in v.parts)
                    if (p.inverseStage == s)
                        foreach (PartModule m in p.Modules)
                            if ((m is ModuleDecouple || m is ModuleAnchoredDecoupler || m is ModuleDockingNode) && m.isEnabled) { cut.Add(p); break; }
                if (cut.Count == 0) continue;
                var seen = new HashSet<Part>(); var st = new Stack<Part>();
                if (!cut.Contains(v.rootPart)) { st.Push(v.rootPart); seen.Add(v.rootPart); }
                while (st.Count > 0)
                {
                    Part p = st.Pop();
                    var nb = new List<Part>(p.children); if (p.parent != null) nb.Add(p.parent);
                    foreach (Part n in nb) if (n != null && !cut.Contains(n) && seen.Add(n)) st.Push(n);
                }
                int released = 0; string firstBad = null;
                foreach (Part p in v.parts)
                {
                    if (seen.Contains(p) || cut.Contains(p)) continue;
                    released++;
                    int crew = p.protoModuleCrew != null ? p.protoModuleCrew.Count : 0;
                    foreach (PartModule m in p.Modules)
                    {
                        ModuleCommand c = m as ModuleCommand;
                        if (c == null) continue;
                        if (crew >= c.minimumCrew) return null;
                        if (firstBad == null) firstBad = p.partInfo.title + ": załoga " + crew + "/" + c.minimumCrew;
                    }
                }
                if (released == 0) return null;
                return firstBad ?? ("w " + released + " odłączanych częściach nie ma kabiny ani sondy (stage " + s + ")");
            }
            return null;
        }

        /// <summary>1.71.1: następny stage nosiciela bez rozdzielaczy, w którym są tylko już pracujące silniki (GSR 4: stage 6 –
        /// silniki włączone przez autopilot przy starcie), odpalany od razu – żeby pierwsza spacja zwalniała rakietę. W lotach 26.12
        /// pierwsza spacja dawała tylko „STAGE 6”, zwolnienie dopiero druga.</summary>
        private void SkipDummyStage()
        {
            int next = vessel.currentStage - 1;
            if (next < 0) return;
            bool any = false;
            foreach (Part p in vessel.parts)
            {
                if (p.inverseStage != next) continue;
                any = true;
                foreach (PartModule m in p.Modules)
                {
                    if (m is ModuleEngines) { if (!((ModuleEngines)m).EngineIgnited) return; }
                    else if (m is IStageSeparator || m is ModuleDecouple || m is ModuleAnchoredDecoupler || m is ModuleParachute || m is ModuleDockingNode) return;
                }
            }
            if (!any) return;
            StageManager.ActivateNextStage();
            FlightLogger.Event("Zwolnienie: stage " + next + " (same pracujące silniki) odpalony od razu – teraz jedna SPACJA = zwolnienie");
        }   // 1.71: program rakiety po zwolnieniu (klucz programu nosiciela „afterRelease”)

        /// <summary>1.71: po wykryciu zwolnienia – nosiciel sam ДОМОЙ (zniżanie, gaz do prędkości powrotu: odchodzi od rakiety), okno
        /// przełącza na odczepiony statek i od razu uruchamia na nim program relNext. Lot 26.12 18:41: od zwolnienia do startu programu
        /// rakiety minęło ~18 s – bez sterowania i ciągu rakieta przy Mach 6 obróciła się tyłem (kąt natarcia 140°).</summary>
        private static string NoComment(string v) { if (v == null) return ""; int c = v.IndexOf("//"); return (c >= 0 ? v.Substring(0, c) : v).Trim(); }

        private bool AutoAfterRelease()
        {
            HomeReturn hr = HomeReturn.Instance;
            if (hr == null || Airports.Selected == null) { FlightLogger.Event("Po zwolnieniu: brak lotniska/ДОМОЙ – nosiciel odchodzi sam, program rakiety uruchom ręcznie"); return false; }
            Vessel carrier = vessel;
            // 1.71.2: bez TakeoffDone – flaga zostawała po przełączeniu i panel АП-105 brał ją za koniec „ВЗЛЁТ”, zatrzymując
            // program rakiety (lot 27.12 01:49: program rakiety zatrzymany w T+151,5 s, II stopień nie odpalony)
            patternOn = false; TakeoffDone = false; patternPhase = "";
            string e = hr.Begin(carrier, Airports.Selected);
            if (e.Length > 0) { patternOn = true; FlightLogger.Event("Po zwolnieniu: ДОМОЙ nie ruszył (" + e + ")"); return false; }
            string diag;
            Vessel other = HomeReturn.NearestOther(carrier, 25000, out diag);
            FlightLogger.Event("Po zwolnieniu: ДОМОЙ nosiciela; kandydaci: " + diag);
            if (other == null) { ScreenMessages.PostScreenMessage("Po zwolnieniu: nie znalazłem rakiety – przełącz [ ] i uruchom program sam", 8f, ScreenMessageStyle.UPPER_CENTER, Color.yellow); return true; }
            hr.AfterSwitchProgram = relNext;
            hr.RequestSwitch(other);
            ScreenMessages.PostScreenMessage("Nosiciel wraca – przełączam na " + other.vesselName + " i uruchamiam „" + relNext + "”", 6f, ScreenMessageStyle.UPPER_CENTER, Color.green);
            return true;
        }

        /// <summary>Wysokość [m n.p.m.], na której gęstość powietrza (bieżąca planeta, standardowa temperatura) wynosi rhoT; bisekcja 0–80 km.</summary>
        private double HeightForDensity(double rhoT)
        {
            CelestialBody b = vessel.mainBody;
            double lo = -2000, hi = Math.Min(80000, b.atmosphereDepth);
            for (int i = 0; i < 30; i++)
            {
                double mid = 0.5 * (lo + hi);
                double r = b.GetDensity(b.GetPressure(Math.Max(0, mid)), b.GetTemperature(Math.Max(0, mid)));
                if (r > rhoT) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        private double HeadingOf(Vector3d v)
        {
            Vector3d up = (vessel.CoMD - vessel.mainBody.position).normalized;
            Vector3d north = Vector3d.Exclude(up, vessel.mainBody.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            return (Math.Atan2(Vector3d.Dot(v, east), Vector3d.Dot(v, north)) * 180 / Math.PI + 360) % 360;
        }

        /// <summary>1.70.1: skrzydła z profilu (foldAnim) złożone (czas animacji 1) albo rozłożone (0) – akcja programu „wings”.</summary>
        private void FoldWings(bool fold)
        {
            string an = VehicleProfile.Current.foldAnim;
            if (string.IsNullOrEmpty(an) || vessel == null) { FlightLogger.Event("Skrzydła: profil „" + VehicleProfile.Current.name + "” nie ma foldAnim"); return; }
            int n = 0;
            foreach (Part p in vessel.parts)
                foreach (ModuleAnimateGeneric m in p.FindModulesImplementing<ModuleAnimateGeneric>())
                    if (m.animationName == an && (fold ? m.animTime < 0.5f : m.animTime > 0.5f)) { m.Toggle(); n++; }
            FlightLogger.Event("Skrzydła " + (fold ? "składane" : "rozkładane") + " (" + n + " szt." + (n == 0 ? " – już były" : "") + ")");
        }

        /// <summary>Składane skrzydła (MiG-105) przed lotem rozłożone: animacja z profilu na czasie 0.</summary>
        private void UnfoldWings()
        {
            string an = VehicleProfile.Current.foldAnim;
            if (string.IsNullOrEmpty(an) || vessel == null) return;
            int n = 0;
            foreach (Part p in vessel.parts)
                foreach (ModuleAnimateGeneric m in p.FindModulesImplementing<ModuleAnimateGeneric>())
                    if (m.animationName == an && m.animTime > 0.5f) { m.Toggle(); n++; }
            if (n > 0) FlightLogger.Event("Skrzydła rozłożone do lotu (" + n + " szt.)");
        }

        private void Pattern()
        {
            object ap = Airplane();
            if (ap == null) { patternOn = false; return; }
            CelestialBody b = vessel.mainBody;
            Vector3d pos = vessel.CoMD - b.position, up = pos.normalized;
            Vector3d right = Vector3d.Cross(up, rwyDir).normalized * -1;
            Vector3d rel = pos - thrPos;
            double x = Vector3d.Dot(rel, rwyDir), y = Vector3d.Dot(rel, right);
            double h = vessel.altitude - rwyAlt;
            Vector3d north = Vector3d.Exclude(up, b.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            double easNow, vSt, aoaNow;
            StallLevel = StallCheck(out easNow, out vSt, out aoaNow);
            // prędkość jak Buran w kręgu: ~1,9× przeciągnięcia (EAS), przeliczona na prędkość prawdziwą
            double rho = Math.Max(0.05, vessel.atmDensity);
            VehicleProfile vp = VehicleProfile.Current;
            double easT = vp.patSpeedK * vSt;
            // 1.69.2: do oddania sterowania autopilotowi kręgu pełny ciąg – automat prędkości ścinał przepustnicę do 22–40 % już
            // przy oderwaniu, gdy EAS przekroczyła prędkość kręgu (GSR 4 26.12, też GSR 1, Tu-95KM, MiG-105)
            // i dalej do wysokości redukcji ciągu (jak w prawdziwym samolocie: ciąg startowy do ~300 m, potem łagodnie)
            bool takeoffThrust = !patAirborne || (!patFinal && h < vp.thrustReduceH && !climbThrustDone);
            if (patAirborne && h >= vp.thrustReduceH && !climbThrustDone) { climbThrustDone = true; FlightLogger.Event("Krąg: wysokość redukcji ciągu " + h.ToString("F0", Inv) + " m – przepustnica łagodnie do prędkości kręgu (" + (vp.throttleDownRate * 100).ToString("F0", Inv) + " %/s)"); }
            SetF(ap, "SpeedTarget", takeoffThrust ? 1000.0 : easT * Math.Sqrt(1.225 / rho));

            if (!patAirborne)
            {
                // Lot 2026-11-21 20:06: OK-GLI (93 t, 4× AL-31) sam unosi się z pasa przy ~80 m/s EAS przy nosie na 0,5°.
                // Przy oderwaniu 1,45× (113 m/s) trzymanie nosa „w dół” dociskało go do pasa → podskoki, uderzenie nosem,
                // przewrotka. Teraz obrót od ~0,95× przeciągnięcia (wg wzoru), łagodnie do 7°, a po pierwszym oderwaniu
                // nasz FBW trzyma kąt (z tłumieniem) aż do 30 m – bez pchania nosa w dół przy ziemi.
                double vr = vp.vrK * vSt;
                HookSteer();
                steerHdg = CenterlineHeading(pos, up);
                SetF(ap, "HeadingTarget", steerHdg);
                double nowUT = Planetarium.GetUniversalTime();
                if (!vessel.Landed && airUT < 0) { airUT = nowUT; FlightLogger.Event("Krąg: koła w powietrzu, EAS " + easNow.ToString("F0", Inv) + " m/s, h " + h.ToString("F0", Inv) + " m"); }
                // Lot MiG-105 2026-12-23 15:43: podskok na pasie przy 26 m/s (koła na chwilę „w powietrzu”) uznany za
                // oderwanie – FBW zadał 7° przy 0,4× prędkości obrotu, płozy uderzyły w pas i samolot się rozbił.
                // Podskok przed prędkością obrotu to nie oderwanie: z powrotem na kołach = dalej rozbieg.
                if (vessel.Landed && airUT >= 0 && easNow < 0.9 * vr) { airUT = -1; rotTarget = double.NaN; lastPitch = double.NaN; FlightLogger.Event("Krąg: podskok na pasie przy EAS " + easNow.ToString("F0", Inv) + " m/s – dalej rozbieg"); }
                takeoffRoll = true; takeoffRotate = easNow > vr || (airUT >= 0 && easNow > 0.9 * vr);   // podskok przy małej prędkości nie obraca
                SetF(ap, "VertSpeedTarget", takeoffRotate ? 2.0 : 0.0);
                patternPhase = (airUT >= 0 ? "oderwanie – trzymam 7°, h " + h.ToString("F0", Inv) + " m" : "rozbieg") + "  EAS " + easNow.ToString("F0", Inv) + " / obrót " + vr.ToString("F0", Inv) + " m/s";
                // Oddanie sterowania autopilotowi kręgu dopiero gdy Buran naprawdę leci: ≥ 40 m, nos uspokojony, prędkość
                // ≥ 1,2× przeciągnięcia (albo awaryjnie > 120 m). Lot 2026-11-23 16:10: podskoki na pasie, oddanie na 10 m
                // przy nosie 12° i +10 m/s – autopilot pchnął nos do −18° i Buran uderzył w ziemię. Lot 2026-11-21 20:48
                // (udany) oddawał przy 98 m/s, nos 4°, spokojnie.
                bool calm = Math.Abs(fbwPitchRate) < 3.0 && easNow > 1.2 * vSt;
                if (!vessel.Landed && ((h > vp.handoverH && calm) || h > vp.handoverHMax))
                { patAirborne = true; steerHdg = double.NaN; takeoffRoll = false; FlightLogger.Event("Krąg: oderwanie, EAS " + easNow.ToString("F0", Inv) + " m/s, h " + h.ToString("F0", Inv) + " m"); }
                return;
            }
            if (!patGearUp && h > vp.gearUpH) { patGearUp = true; vessel.ActionGroups.SetGroup(KSPActionGroup.Gear, false); FlightLogger.Event("Krąg: podwozie schowane"); }
            // jak w OK-GLI: dopalacz do startu i wznoszenia, na wysokości kręgu tryb maksymalny bez dopalacza
            if (abOn && h > PatAlt - 150 && !patRelease) Afterburner(false, "wysokość kręgu " + h.ToString("F0", Inv) + " m");
            if (patFinal) { PatternFinal(ap, pos, up, x, h, easNow, vSt); return; }
            if (patTakeoffOnly) { TakeoffClimb(ap, pos, up, h, easNow, vSt); return; }

            // prowadzenie po bokach kręgu: kurs boku + poprawka na odchylenie boczne, zakręt R przed narożnikiem
            Vector3d rightT = Vector3d.Cross(up, rwyDir).normalized;      // prawdziwe „w prawo” (jak RunwayFrame)
            Vector2d P = new Vector2d(x, Vector3d.Dot(rel, rightT));
            Vector2d A = patWp == 0 ? new Vector2d(0, 0) : patWps[patWp - 1], B = patWps[patWp];
            Vector2d u = (B - A).normalized, nR = new Vector2d(-u.y, u.x);
            double remain = Vector2d.Dot(B - P, u), e = Vector2d.Dot(P - A, nR);
            double legHdg = rwyHeading + Math.Atan2(u.y, u.x) * 180 / Math.PI;
            double hdg = (legHdg - Math.Atan2(e, 2500) * 180 / Math.PI + 720) % 360;
            double dist = Math.Max(0, remain);
            double vs = Math.Max(-vp.climbMax, Math.Min(vp.climbMax, 0.05 * (PatAlt - h)));
            // Wznoszenie tylko z nadmiaru prędkości: Buran z dwoma AL-31 ma ciąg/ciężar ~0,3 – lot 2026-11-21 15:49 wznosił
            // się 25–30 m/s zaraz po oderwaniu, zgubił prędkość, ochrona przed przeciągnięciem kazała schodzić −10 m/s
            // i Buran uderzył w ziemię. Teraz: poniżej 1,6× przeciągnięcia prawie płasko (rozpędzanie), wyżej stopniowo.
            if (vs > 0) vs = Math.Min(vs, Math.Max(1.0, (easNow - vp.climbK * vSt) * 0.8));
            if (StallLevel >= 1)
            {
                // nisko nie wolno nurkować: lot poziomy i rozpędzanie; wysoko jak dotąd – w dół po prędkość
                vs = h < 400 ? Math.Min(vs, 0.0) : Math.Min(vs, -10);
                hdg = HeadingOf(vessel.srf_velocity, up, north, east);
            }
            if (h < 100) vs = Math.Max(vs, 0.0);   // nisko po starcie nigdy nie każ schodzić
            SetF(ap, "HeadingTarget", hdg);
            SetF(ap, "VertSpeedTarget", vs);
            SetF(ap, "RollLimit", StallLevel >= 1 ? 5.0 : easNow < 1.6 * vSt ? 15.0 : PatBank + 5);
            string[] names = { "prosta startowa (wznoszenie)", "odcinek przecinający (po 1. zakręcie)", "z wiatrem (po 2. zakręcie)", "baza (po 3. zakręcie)", "prosta do lądowania (po 4. zakręcie)" };
            patternPhase = "krąg: " + names[Math.Min(patWp, names.Length - 1)] + ", do zakrętu " + (dist / 1000).ToString("F1", Inv) + " km, z boku " + (e / 1000).ToString("F1", Inv) +
                           " km, h " + h.ToString("F0", Inv) + " m, EAS " + easNow.ToString("F0", Inv) + " m/s";
            if (Planetarium.GetUniversalTime() > nextALog) { nextALog = Planetarium.GetUniversalTime() + 10; FlightLogger.Event("Krąg: " + patternPhase); }
            double v = Math.Max(50, vessel.srfSpeed);
            double lead = v * v / (9.81 * Math.Tan(PatBank * Math.PI / 180));   // promień przy obecnej prędkości
            if (patWp < patWps.Count - 1 && remain <= lead)
            {
                patWp++;
                FlightLogger.Event("Krąg: " + patWp + ". zakręt w lewo o 90° → " + names[patWp] + " (promień " + (lead / 1000).ToString("F1", Inv) + " km, h " + h.ToString("F0", Inv) + " m)");
            }
            else if (patWp == patWps.Count - 1 && Math.Abs(e) < 500)
            {
                double trk = HeadingOf(vessel.srf_velocity, up, north, east);
                if (Math.Abs(((trk - rwyHeading) + 540) % 360 - 180) < 12)
                { patFinal = true; FlightLogger.Event("Krąg: na prostej do lądowania " + (-x / 1000).ToString("F1", Inv) + " km przed progiem, z boku " + e.ToString("F0", Inv) + " m – lot poziomy z silnikami do ścieżki " + SteepPathDeg.ToString("0.#", Inv) + "°"); }
            }
        }

        // Prosta z napędem: lot poziomy na wysokości kręgu po osi pasa, aż Buran znajdzie się NA stromej ścieżce 19°
        // (cel 2,5 km przed progiem – ta sama ścieżka co w podejściu z orbity). Dopiero wtedy silniki wyłączone.
        // Lot 2026-11-21 20:48: silniki wyłączone 17,4 km przed pasem na 3,9 km – ścieżka była na 5,1 km, Buran „poniżej
        // ścieżki” szybował na najlepszej doskonałości, zgubił prędkość i trzy razy wpadał w przeciągnięcie.
        // Orbitalny Buran (lot 2026-11-20 23:23, udany) wchodził na ścieżkę ~10 km przed progiem na ~4,8 km – nad nią.
        private bool patFinal;

        // Stroma ścieżka Burana – JEDNA definicja dla podejścia z orbity i dla kręgu OK-GLI (19°, cel 2,5 km przed progiem).
        private static double SteepPathDeg { get { return VehicleProfile.Current.steepDeg; } }   // z profilu statku (Buran: 19°, 2,5 km)
        private static double SteepPathAim { get { return VehicleProfile.Current.steepAim; } }
        private static double SteepPathHeight(double d) { return (d - SteepPathAim) * Math.Tan(SteepPathDeg * Math.PI / 180); }
        private void PatternFinal(object ap, Vector3d pos, Vector3d up, double x, double h, double easNow, double vSt)
        {
            double d = -x;
            double ht = SteepPathHeight(d);
            steerHdg = double.NaN;
            SetF(ap, "HeadingTarget", CenterlineHeading(pos, up));
            SetF(ap, "VertSpeedTarget", Math.Max(-10, Math.Min(10, 0.05 * (PatAlt - h))));
            SetF(ap, "RollLimit", 20.0);
            patternPhase = "prosta z silnikami: d " + (d / 1000).ToString("F1", Inv) + " km, h " + h.ToString("F0", Inv) + " m, ścieżka " + SteepPathDeg.ToString("0.#", Inv) + "° na " + Math.Max(0, ht).ToString("F0", Inv) + " m, EAS " + easNow.ToString("F0", Inv) + " m/s";
            if (Planetarium.GetUniversalTime() > nextALog) { nextALog = Planetarium.GetUniversalTime() + 5; FlightLogger.Event("Krąg: " + patternPhase); }
            // pochylanie na ścieżkę zaczynamy ~350 m wcześniej – zejście z lotu poziomego do −19° trwa kilkanaście sekund
            // (lot 2026-11-22 02:18: skok zadanej prędkości pionowej z 0 na −52 m/s → gwałtowne pchnięcie, α 25°, korkociąg)
            if (h < ht - VehicleProfile.Current.patPathLead && d > 2500) return;
            patternOn = false; patFinal = false;
            if (VehicleProfile.Current.powered)
            {
                // samolot z silnikiem (MiG-105): ścieżka z automatem ciągu – silnik pracuje do przyziemienia
                FlightLogger.Event("Krąg: na ścieżce " + SteepPathDeg.ToString("F1", Inv) + "° (d " + (d / 1000).ToString("F1", Inv) + " km, h " + h.ToString("F0", Inv) + " m) – podejście z silnikiem");
                StartApproach();
                return;
            }
            // na ścieżce: silniki wyłączone – dalej jak Buran, bez napędu
            Call(ap, "DisableSpeedHold");
            JetsOff();
            FlightLogger.Event("Krąg: na ścieżce 19° (d " + (d / 1000).ToString("F1", Inv) + " km, h " + h.ToString("F0", Inv) + " m) – silniki wyłączone, podejście jak Buran");
            StartApproach();
        }

        private bool HasJets()
        {
            foreach (Part p in vessel.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.propellants.Exists(pr => pr.name == "IntakeAir")) return true;
            return false;
        }

        private void JetsOff()
        {
            FlightInputHandler.state.mainThrottle = 0f;
            foreach (Part p in vessel.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited && e.propellants.Exists(pr => pr.name == "IntakeAir")) e.Shutdown();
        }

        // Dopalacz AL-31F: w KSP ogranicznik ciągu mnoży przepustnicę, a krzywa ISP od przepustnicy (Patches/Buran_AL31.cfg)
        // daje tryb bez dopalacza do 24,4 % – więc ogranicznik 24,4 % = „dopalacz wyłączony”, 100 % = dostępny.
        private static float AbOffLimit { get { return (float)Tun.D("ab.offLimit"); } }
        private bool abOn = true;
        private void Afterburner(bool on, string why)
        {
            int n = 0;
            foreach (Part p in vessel.parts)
                if (p.partInfo != null && p.partInfo.name.Replace('.', '_').EndsWith("_AL31F"))   // KSP zamienia „_” w nazwie części na „.”
                    foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>()) { e.thrustPercentage = on ? 100f : AbOffLimit; n++; }
            if (n > 0 && on != abOn) FlightLogger.Event("Dopalacz AL-31F " + (on ? "dostępny" : "wyłączony (tryb maksymalny bez dopalacza)") + " – " + why);
            abOn = on;
        }

        /// <summary>1.70: silniki odrzutowe włączane przez autopilot – tylko z części profilu (engineParts). GSR 26.12: silnik MiG-a na
        /// grzbiecie odpalał się razem z nosicielem – zużywał paliwo na powrót, a wcześniej strumień przepalił złącze.</summary>
        private void JetsActivate(string why)
        {
            VehicleProfile vp = VehicleProfile.Current; int on = 0, skip = 0;
            foreach (Part p in vessel.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (!e.EngineIgnited && e.propellants.Exists(pr => pr.name == "IntakeAir"))
                    { if (vp.EngineOk(p)) { e.Activate(); on++; } else skip++; }
            if (skip > 0) FlightLogger.Event("Silniki (" + why + "): włączone " + on + ", pominięte " + skip + " – spoza engineParts profilu „" + vp.name + "”");
        }

        private void JetsOn()
        {
            JetsActivate("wspomaganie");
            Afterburner(true, "wspomaganie w podejściu");
            FlightInputHandler.state.mainThrottle = 1f;
        }


        // ------------------------------------------------------------------ sterowanie kołem przednim na ziemi
        // MechJeb (Aircraft Autopilot) steruje tylko lotkami/sterem kierunku – na rozbiegu i dobiegu przy małej
        // prędkości ster nic nie daje, a koła nie skręcają (lot próbny 19:22: Buran zjechał z pasa w lewo).
        private Vessel steerVessel;
        private double steerHdg = double.NaN;
        // Rozbieg: silniki OK-GLI są wysoko nad środkiem masy – ciąg dociska nos i odciąża koła główne (lot 2026-11-21
        // 16:42: pochylenie −2,5°, a MechJeb, trzymając prędkość pionową 0, dodawał jeszcze sterem „nos w dół”; koła
        // główne prawie bez nacisku nie trzymały kierunku i Buran zjechał w prawo z pasa). Na rozbiegu sami trzymamy
        // pochylenie: nos poziomo (+0,5°), od prędkości oderwania – podniesienie nosa do 8°.
        private bool takeoffRoll, takeoffRotate;
        private double airUT = -1, rotTarget = double.NaN, lastPitch = double.NaN, fbwPitchRate, groundPitch = double.NaN;

        private void HookSteer()
        {
            if (steerVessel == vessel) return;
            if (steerVessel != null) steerVessel.OnFlyByWire -= SteerFbw;
            if (vessel != null) vessel.OnFlyByWire += SteerFbw;
            steerVessel = vessel;
        }

        // Linia ciągu przez środek masy (przekłamanie): gondole AL-31 siedzą 2–4 m nad środkiem masy KSP, ~380 kN ciągu
        // daje ~0,75 MN·m momentu „nos w dół”, którego elewony przy 110 m/s nie równoważą (lot 2026-11-21 17:38: zaraz po
        // oderwaniu nos spadł z +10° do −22° w sekundę). W prawdziwym OK-GLI ciąg był wyważony konstrukcyjnie. Tu, gdy
        // pracują silniki odrzutowe, dodajemy moment przeciwny do momentu ciągu względem środka masy – jakby ciąg szedł
        // przez środek masy. Tylko w atmosferze i tylko silniki na IntakeAir.
        private void ThrustLineFix()
        {
            Vessel v = vessel;
            if (v == null || !v.mainBody.atmosphere || v.packed) return;
            Vector3d com = v.CoMD, m = Vector3d.zero;
            foreach (Part p in v.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                {
                    if (!e.EngineIgnited || e.finalThrust <= 0 || !e.propellants.Exists(pr => pr.name == "IntakeAir")) continue;
                    int n = e.thrustTransforms.Count; if (n == 0) continue;
                    for (int i = 0; i < n; i++)
                    {
                        Transform t = e.thrustTransforms[i];
                        float mult = e.thrustTransformMultipliers != null && e.thrustTransformMultipliers.Count == n ? e.thrustTransformMultipliers[i] : 1f / n;
                        Vector3d f = -t.forward * e.finalThrust * mult;
                        m += Vector3d.Cross((Vector3d)t.position - com, f);
                    }
                }
            if (m.sqrMagnitude < 1) return;
            Rigidbody rb = v.rootPart != null ? v.rootPart.Rigidbody : null;
            if (rb != null) rb.AddTorque(-(Vector3)m, ForceMode.Force);
        }

        private void SteerFbw(FlightCtrlState s)
        {
            if ((patternOn || (approachOn && VehicleProfile.Current.powered)) && VehicleProfile.Current.thrustLineFix) ThrustLineFix();
            ThrottleSlew(s);
            // 1.69.2: GSR 4 (110 t) 26.12 02:24/02:29 – po pierwszym podskoku (koła w powietrzu na 1–2 m) sterowanie przechodziło
            // na MechJeba (kurs → przechylenie, pochylenie ~0,1), po dotknięciu z powrotem na nasz FBW: kangur 7–10 razy, przechył
            // do 21° i kile na końcach skrzydeł o pas. Teraz przy starcie FBW trzyma pochylenie i skrzydła poziomo aż do 15 m.
            bool lowTakeoff = takeoffRoll && patternOn && vessel != null && !double.IsNaN(steerHdg) && (vessel.Landed || vessel.radarAltitude < 15);
            if (lowTakeoff && !vessel.Landed) { lastYawHdg = double.NaN; TakeoffAttitude(s, (Vector3d)vessel.ReferenceTransform.up, (vessel.CoMD - vessel.mainBody.position).normalized); return; }
            if (double.IsNaN(steerHdg) || vessel == null || !vessel.Landed) { lastYawHdg = double.NaN; rotLimit = VehicleProfile.Current.rotLimit; return; }
            Vector3d up = (vessel.CoMD - vessel.mainBody.position).normalized;
            Vector3d north = Vector3d.Exclude(up, vessel.mainBody.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            Vector3d fwd = (Vector3d)vessel.ReferenceTransform.up;
            double hdg = HeadingOf(fwd, up, north, east);
            double err = ((steerHdg - hdg + 540) % 360) - 180;
            double gain = Math.Min(1.0, 25.0 / Math.Max(1, vessel.srfSpeed));     // przy dużej prędkości mniejszy skręt kółka
            s.wheelSteer = Mathf.Clamp((float)(-err / 12.0 * gain), -1f, 1f);     // A (+1) = w lewo
            // 1.68.1: ster kierunku na pasie (profil rolloutRudder > 0): PD na kursie, tłumienie obrotu; lotki poziomo zamiast
            // „kurs → przechylenie” MechJeba (na kołach bez sensu). Tu-95 24.12 10:18: samo przednie koło nie utrzymało kursu.
            double rr = VehicleProfile.Current.rolloutRudder;
            if (rr > 0 && vessel.srfSpeed > 10)
            {
                double dtS = Math.Max(0.005, TimeWarp.fixedDeltaTime);
                double yawRate = double.IsNaN(lastYawHdg) ? 0 : (((hdg - lastYawHdg + 540) % 360) - 180) / dtS;   // °/s, + = w prawo
                double ky = Math.Min(1.0, 60.0 / Math.Max(20, vessel.srfSpeed));        // szybciej – ster skuteczniejszy
                s.yaw = Mathf.Clamp((float)(rr * ky * (err * 0.08 - yawRate * 0.25)), -1f, 1f);   // yaw + = nos w prawo
                s.roll = 0f;
            }
            lastYawHdg = hdg;
            // po przyziemieniu: elewony lekko w dół dopiero po opuszczeniu nosa (< ~290 km/h). Lot 23:23: −0,5 od razu przy
            // 400 km/h mocno docisnął przednie koło („taczka”) – przy 330 km/h Buranem zarzuciło o 95° w lewo.
            if (rolloutNoseDown && vessel.srfSpeed > 15 && vessel.srfSpeed < 80) s.pitch = -0.15f;
            if (takeoffRoll && patternOn) TakeoffAttitude(s, fwd, up);
        }

        private double rotLimit = 0.4, lastBank = double.NaN, lastThr = -1;
        private bool climbThrustDone;

        /// <summary>1.69.2: po starcie i w kręgu (bez prostej do lądowania i podejścia) przepustnica w dół najwyżej throttleDownRate/s –
        /// automat prędkości MechJeba ścinał ciąg ze 100 do 20–40 % w sekundę tuż nad pasem. W górę bez ograniczeń.</summary>
        private void ThrottleSlew(FlightCtrlState s)
        {
            if (!patternOn || patFinal || approachOn || vessel == null || vessel.Landed && !takeoffRoll) { lastThr = -1; return; }
            if (SpeedLimiter.Capping(vessel)) { lastThr = s.mainThrottle; return; }   // 1.70: ogranicznik prędkości ma pierwszeństwo
            double dt = Math.Max(0.005, TimeWarp.fixedDeltaTime);
            if (lastThr >= 0 && s.mainThrottle < lastThr) s.mainThrottle = (float)Math.Max(s.mainThrottle, lastThr - VehicleProfile.Current.throttleDownRate * dt);
            lastThr = s.mainThrottle;
        }

        /// <summary>Rozbieg i oderwanie (do 15 m): pochylenie (postawa / obrót do rotDeg) i od połowy prędkości obrotu skrzydła poziomo.</summary>
        private void TakeoffAttitude(FlightCtrlState s, Vector3d fwd, Vector3d up)
        {
            double pitchDeg = Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(fwd, up)))) * 180 / Math.PI;
            double dt = Math.Max(0.005, TimeWarp.fixedDeltaTime);
            double rate = double.IsNaN(lastPitch) ? 0 : (pitchDeg - lastPitch) / dt;   // °/s, + = nos w górę
            lastPitch = pitchDeg;
            fbwPitchRate = 0.8 * fbwPitchRate + 0.2 * rate;
            double easR = Math.Sqrt(2 * vessel.dynamicPressurekPa * 1000 / 1.225);
            double vrR = VehicleProfile.Current.vrK * VehicleProfile.Current.StallEas(vessel.totalMass);
            if (!takeoffRotate)
            {
                rotTarget = double.NaN; rotLimit = VehicleProfile.Current.rotLimit;
                // MiG-105 23.12 17:15: na pasie nos −21° (podwozie), FBW trzymał ster wysokości +0,5 od 0 m/s, a MechJeb
                // przechylał lotkami ±1 przy 5 m/s. Przy małej prędkości stery nic nie dają poza bujaniem – neutralnie,
                // trzymanie nosa dopiero od połowy prędkości obrotu.
                if (easR < 0.5 * vrR) { s.pitch = 0f; s.roll = 0f; lastBank = double.NaN; if (vessel.Landed && easR < 15) groundPitch = pitchDeg; return; }   // postawa na kołach
                // trzymanie postawy z postoju, nie 0,5°: MiG-105 stoi z nosem +6°, a dociskanie do 0,5° (ster −0,15 przy
                // 55 m/s) przeciążyło przednie koła – „taczka”, zarzucenie na kursie i przechył przy samoczynnym oderwaniu
                // (lot 23.12 18:55). OK-GLI stoi ~0° – dla niego cel zostaje 0,5°.
                double tgt = Math.Max(0.5, double.IsNaN(groundPitch) ? 0.5 : groundPitch);
                s.pitch = Mathf.Clamp((float)((tgt - pitchDeg) * 0.25 - rate * 0.05), -0.15f, 0.5f);
            }
            else
            {
                // cel rośnie od bieżącego kąta o 3°/s do rotDeg; PD z tłumieniem prędkości kątowej, przy ziemi nos najwyżej lekko w dół
                if (double.IsNaN(rotTarget)) rotTarget = Math.Max(0.5, pitchDeg);
                rotTarget = Math.Min(VehicleProfile.Current.rotDeg, rotTarget + 3.0 * dt);
                // 1.69.2: GSR 4 (110 t, z rakietą i MiG-iem) przy sterze 0,4 nie podniósł nosa ponad 2,5° – oderwał się płasko przy
                // 147 m/s. Gdy nos stoi (< 1°/s) mimo uchybu > 1,5°, granica rośnie 0,3/s do pełnego steru; Buran/MiG/Tu-95
                // obracają się szybciej niż 1°/s, więc u nich zostaje 0,4.
                double rl0 = VehicleProfile.Current.rotLimit;
                if (rotTarget - pitchDeg > 1.5 && rate < 1.0) rotLimit = Math.Min(1.0, rotLimit + 0.3 * dt);
                else if (pitchDeg > rotTarget - 0.5) rotLimit = Math.Max(rl0, rotLimit - 0.5 * dt);
                float lo = vessel.Landed || vessel.radarAltitude < 15 ? -0.08f : -0.25f;
                s.pitch = Mathf.Clamp((float)((rotTarget - pitchDeg) * VehicleProfile.Current.rotGain - rate * 0.10), lo, (float)rotLimit);
            }
            // skrzydła poziomo (zamiast „kurs → przechylenie” MechJeba): na kołach i tuż nad pasem przechył kładzie końcówki
            // skrzydeł na pas (GSR 4: kile na końcach skrzydeł zniszczone przy przechyle 5–21°). Kurs trzyma przednie koło i ster kierunku.
            Vector3d right = (Vector3d)vessel.ReferenceTransform.right;
            double bank = -Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(right, up)))) * 180 / Math.PI;   // + = prawe skrzydło w dół (jak FlapsControl.Bank)
            double bRate = double.IsNaN(lastBank) ? 0 : (bank - lastBank) / dt;
            lastBank = bank;
            s.roll = Mathf.Clamp((float)(-bank * 0.06 - bRate * 0.03), -0.6f, 0.6f);   // roll + = w prawo (prawe skrzydło w dół)
        }

        /// <summary>Kurs na punkt na osi pasa ~400 m przed nosem (koryguje też zjechanie w bok).</summary>
        private double CenterlineHeading(Vector3d pos, Vector3d up)
        {
            Vector3d rel = pos - thrPos;
            double along = Vector3d.Dot(rel, rwyDir);
            Vector3d aim = thrPos + rwyDir * (along + Math.Max(400, 8 * vessel.srfSpeed));   // szybko – dalszy punkt, łagodniej
            Vector3d to = aim - pos; to -= up * Vector3d.Dot(to, up);
            Vector3d north = Vector3d.Exclude(up, vessel.mainBody.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            return HeadingOf(to, up, north, east);
        }

        private void StopApproach()
        {
            if (!approachOn) return;
            approachOn = false; rolloutNoseDown = false;
            if (recovering) { recovering = false; ReleaseAttitude(); }
            object ap = Airplane();
            if (ap == null) return;
            Call(ap, "DisableVertSpeedHold");
            Call(ap, "DisableHeadingHold");
            object pool = Users(ap);
            if (pool != null) PoolCall(pool, "Remove");
        }

        /// <summary>
        /// Uproszczone podejście jak Buran/Shuttle: stroma ścieżka 18° (punkt celowania 2 km przed progiem),
        /// wyrównanie od 550 m na ścieżkę 1,5° (przyziemienie 600 m za progiem), przyziemienie z −1 m/s,
        /// podwozie poniżej 300 m, po przyziemieniu hamulce i spadochron.
        /// </summary>
        private double nextALog;
        private bool brakesOut, lowEnergy, rolloutNoseDown, chuteDone;
        private bool hasAirbrakes;            // 1.68.1: prawdziwe hamulce aerodynamiczne (ModuleAeroSurface) – tylko wtedy grupa Brakes w powietrzu dla samolotu z silnikami
        private double lastYawHdg = double.NaN;

        // ------------------------------------------------------------------ wyprowadzanie z korkociągu
        // Lot 2026-11-19 21:20: przy przeciągnięciu autopilot samolotowy MechJeba (kurs + prędkość pionowa) tylko
        // pogarszał sprawę – Buran wirował od 21 do 10 km. Teraz przy przeciągnięciu (α > 25° albo EAS < 1,05×
        // przeciągnięcia) odłączamy autopilot samolotowy, włączamy wszystkie osie RCS (w prawdziwym Buranie RCS
        // w atmosferze działał tylko do pewnej prędkości – tu przekłamanie dla bezpieczeństwa) i ustawiamy nos
        // na wektor prędkości (α 3°), skrzydła poziomo. Koniec, gdy przez 3 s: EAS > 1,35× przeciągnięcia i α < 12°.
        private bool recovering;
        private double recoverOk = -1, nextRLog;

        private static void SetRcsAxes(Vessel v, bool all)
        {
            foreach (Part pp in v.parts)
                foreach (ModuleRCS r in pp.FindModulesImplementing<ModuleRCS>())
                { r.enablePitch = all; r.enableRoll = all; r.enableYaw = true; r.enableX = all; r.enableY = all; r.enableZ = all; }
        }

        private bool SpinRecovery(object ap, double eas, double vSt, double aoa, double hr, double d, double h)
        {
            double now = Planetarium.GetUniversalTime();
            bool bad = aoa > 25 || eas < 1.05 * vSt;
            if (!recovering)
            {
                if (!bad || hr < 300) return false;
                recovering = true; recoverOk = -1; nextRLog = 0;
                Call(ap, "DisableVertSpeedHold");
                Call(ap, "DisableHeadingHold");
                SetRcsAxes(vessel, true);
                vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
                entryGuide = false; holdMode = Hold.SrfVel; holdAttitude = true;
                ScreenMessages.PostScreenMessage("KORKOCIĄG – wyprowadzam: nos na wektor prędkości, skrzydła poziomo", 4f, ScreenMessageStyle.UPPER_CENTER, Color.red);
                FlightLogger.Event("Wyprowadzanie z korkociągu: start – α " + aoa.ToString("F0", Inv) + "°, EAS " + eas.ToString("F0", Inv) + " m/s, h=" + h.ToString("F0", Inv) + " m");
            }
            holdRot = Quaternion.AngleAxis(-3f, Vector3.right);
            HoldAttitude();
            bool ok = eas > 1.35 * vSt && aoa < 12;
            if (!ok || hr < 150) recoverOk = -1;
            else if (recoverOk < 0) recoverOk = now;
            if ((ok && now - recoverOk > 3) || hr < 150)
            {
                recovering = false;
                ReleaseAttitude();
                SetRcsAxes(vessel, false);
                vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, false);
                SetF(ap, "VertSpeedTarget", vessel.verticalSpeed);
                SetF(ap, "HeadingTarget", HeadingOf(vessel.srf_velocity, (vessel.CoMD - vessel.mainBody.position).normalized,
                    Vector3d.Exclude((vessel.CoMD - vessel.mainBody.position).normalized, vessel.mainBody.transform.up).normalized,
                    Vector3d.Cross((vessel.CoMD - vessel.mainBody.position).normalized, Vector3d.Exclude((vessel.CoMD - vessel.mainBody.position).normalized, vessel.mainBody.transform.up).normalized).normalized));
                Call(ap, "EnableHeadingHold");
                Call(ap, "EnableVertSpeedHold");
                FlightLogger.Event("Wyprowadzanie z korkociągu: koniec – EAS " + eas.ToString("F0", Inv) + " m/s, α " + aoa.ToString("F0", Inv) + "°, h=" + h.ToString("F0", Inv) + " m");
                return false;
            }
            approachPhase = "KORKOCIĄG – wyprowadzam (RCS, nos na wektor prędkości, skrzydła poziomo), EAS " + eas.ToString("F0", Inv) + " m/s, α " + aoa.ToString("F0", Inv) + "°";
            if (now > nextRLog) { nextRLog = now + 5; FlightLogger.Event("Podejście: " + approachPhase + " d=" + (d / 1000).ToString("F1", Inv) + " km h=" + h.ToString("F0", Inv) + " m"); }
            return true;
        }

        // ------------------------------------------------------------------ czujnik przeciągnięcia
        // Jak w samolocie: ostrzega, gdy kąt natarcia zbliża się do krytycznego albo prędkość równoważna (EAS –
        // ta sama nośność na każdej wysokości) spada blisko prędkości przeciągnięcia. Prędkość przeciągnięcia Burana
        // ~70 m/s EAS przy masie 75 t (Buran przyziemia przy 300–320 km/h ≈ 1,2× prędkości przeciągnięcia), skalowana z pierwiastkiem z masy.
        public string StallInfo = "";
        public int StallLevel;      // 0 ok, 1 ostrzeżenie, 2 przeciągnięcie
        private float nextStallMsg;

        private static double HeadingOf(Vector3d v, Vector3d up, Vector3d north, Vector3d east)
        {
            Vector3d h = v - up * Vector3d.Dot(v, up);
            return (Math.Atan2(Vector3d.Dot(h, east), Vector3d.Dot(h, north)) * 180 / Math.PI + 360) % 360;
        }

        private int StallCheck(out double eas, out double vStall, out double aoa)
        {
            eas = Math.Sqrt(2 * vessel.dynamicPressurekPa * 1000 / 1.225);
            vStall = VehicleProfile.Current.StallEas(vessel.totalMass);
            Vector3d vel = vessel.srf_velocity;
            aoa = vel.magnitude > 1 ? Vector3d.Angle((Vector3d)vessel.ReferenceTransform.up, vel) : 0;
            if (vessel.mach > 2 || vessel.LandedOrSplashed || vessel.altitude > 60000) { StallInfo = ""; return 0; }
            // podskok na pasie przy małej prędkości (koła na chwilę „w powietrzu”) to nie przeciągnięcie
            if (vessel.radarAltitude < 15 && eas < 0.5 * vStall) { StallInfo = ""; return 0; }
            int lvl = aoa > 22 || eas < 1.05 * vStall ? 2 : aoa > 16 || eas < 1.25 * vStall ? 1 : 0;
            StallInfo = (lvl == 2 ? "PRZECIĄGNIĘCIE! " : lvl == 1 ? "Ostrzeżenie: blisko przeciągnięcia. " : "") +
                        "EAS " + eas.ToString("F0", Inv) + " m/s (przeciągnięcie ~" + vStall.ToString("F0", Inv) + "), kąt natarcia " + aoa.ToString("F0", Inv) + "°";
            if (lvl > 0 && Time.realtimeSinceStartup > nextStallMsg)
            {
                nextStallMsg = Time.realtimeSinceStartup + 4f;
                ScreenMessages.PostScreenMessage(lvl == 2 ? "PRZECIĄGNIĘCIE – oddaję nos w dół" : "Ostrzeżenie: blisko przeciągnięcia", 3f,
                    ScreenMessageStyle.UPPER_CENTER, lvl == 2 ? Color.red : Color.yellow);
                FlightLogger.Event("Czujnik przeciągnięcia: " + StallInfo);
            }
            return lvl;
        }
    }
}
