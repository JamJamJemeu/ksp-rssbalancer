using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.72: klocki lotu na Księżyc (N1-L3) – manewry MechJeba (Maneuver Planner + Node Executor) i lądowanie (Landing Autopilot):
    ///   mjNode = transfer Moon            impuls odlotu (Hohmann „tylko przechwycenie” do ciała – Blok G)
    ///   mjNode = correction Moon 100      korekta toru: perygeum przy ciele [km]
    ///   mjNode = circularize Moon         hamowanie w perycentrum przy ciele (wejście na orbitę kołową)
    ///   mjNode = moonreturn 50            powrót z orbity Księżyca: perygeum przy Ziemi [km]
    ///     stageLimit = 9                  w trakcie impulsu: stopień bez ciągu → stage (np. Blok G pusty → odrzut, zapłon Bloku D), nie niżej
    ///   mjLand = any | szer dług          lądowanie (MechJeb „gdziekolwiek” albo w punkcie)
    ///     dropAgl = 3000, dropSpeed = 80  poniżej dropAgl [m] nad gruntem i prędkości dropSpeed [m/s] (najpóźniej na dropMinAgl = 1000 m):
    ///                                     silniki pracujące wyłączone, odłączenie dropPart (regex części, np. Blok D)
    ///     dropPart = …, dropIgnite = …    i zapłon silników dropIgnite (regex – np. RD-858 lądownika LK). Bez numerów stage'ów: po rozdzieleniu
    ///                                     statków KSP numeruje stage'e nowego statku po swojemu.
    ///     touchdown = 1.5                 prędkość przyziemienia [m/s]
    /// Koniec klocka – „when = done”. Akcje: switchTo = regex części (przełącza na oddzielony statek i program leci dalej na nim),
    /// rename = nazwa (nazwa aktywnego statku), undock = regex części (rozłącza port dokujący), ignite = regex (zapłon silników
    /// bez stage'a, przepustnica 0), chute = regex (otwarcie spadochronów).
    /// Zmienne: agl [m], athome (1 – przy planecie startu), atmoon (1 – przy jej księżycu).
    /// </summary>
    public partial class FlightProgramRunner
    {
        object mjExec, mjLandMod;
        int mjStageLimit = -1;
        string mjDropPart = "", mjDropIgnite = "";
        double mjDropSpeed = 80, mjDropMinAgl = 1000;
        double mjLwAscent, mjLwDownrange, mjLwPark, mjLwUT1; Vector3d mjLwR1;
        double mjExecSince = double.NaN, mjStageNextUT = double.NaN, mjDropAgl = double.NaN, mjDropUT = double.NaN, mjTouch = 1.5;
        bool mjLandAny, mjLandLit, mjLandPick, mjLandPicked, mjLandAsked; double mjLandLat, mjLandLon, mjLitMin = 5, mjLitMax = 20;
        CelestialBody mjBody;
        string[] mjArgs = new string[0];
        ConfigNode blkNode;

        /// <summary>
        /// 1.72.3: numer stage'a – liczba albo „part:regex” = stage, w którym zapala się / odpala część o tej nazwie (największy
        /// inverseStage pasujących części). KSP przy wczytaniu statku potrafi przenumerować stage'e (N1 z wieżą: wszystko o 1 niżej),
        /// więc programy wskazują stopnie po częściach, nie po numerach.
        /// </summary>
        int StageSpec(string v, int def)
        {
            if (v == null) return def;
            v = v.Split(new[] { "//" }, StringSplitOptions.None)[0].Trim();
            if (!v.StartsWith("part:", StringComparison.OrdinalIgnoreCase)) return (int)Num(v, def);
            System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(v.Substring(5).Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int best = int.MinValue;
            if (vessel != null)
                foreach (Part p in vessel.parts)
                    if (p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name) && p.inverseStage > best) best = p.inverseStage;
            if (best == int.MinValue) { FlightLogger.Event("Program lotu: brak części „" + v.Substring(5).Trim() + "” – stage " + def); return def; }
            return best;
        }

        static CelestialBody FindBody(string n)
        {
            if (string.IsNullOrEmpty(n)) return null;
            string s = n.Trim().ToLowerInvariant();
            CelestialBody home = FlightGlobals.GetHomeBody();
            if (s == "earth" || s == "ziemia" || s == "home" || s == "kerbin") return home;
            if (s == "cel" || s == "wybrane" || s == "goal") return Instance != null ? Instance.goalBody : null;   // 1.77: ciało wybrane w askBody
            foreach (CelestialBody b in FlightGlobals.Bodies) if (b.bodyName.ToLowerInvariant() == s) return b;
            if (s == "moon" || s == "księżyc" || s == "ksiezyc" || s == "mun")
                foreach (CelestialBody b in FlightGlobals.Bodies) if (b.referenceBody == home && b != home) return b;
            return null;
        }

        /// <summary>MechJeb sterujący statkiem (główny rdzeń – inne rdzenie na statku nic nie robią).</summary>
        object MjMaster()
        {
            object any = Core();
            if (any == null) return null;
            try
            {
                Type ext = any.GetType().Assembly.GetType("MuMech.VesselExtensions");
                MethodInfo m = ext != null ? ext.GetMethod("GetMasterMechJeb", BindingFlags.Public | BindingFlags.Static) : null;
                object master = m != null ? m.Invoke(null, new object[] { vessel }) : null;
                if (master != null) return master;
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] GetMasterMechJeb: " + e.Message); }
            return any;
        }

        static object MjGet(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Flags | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
                PropertyInfo p = t.GetProperty(name, Flags | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(o, null);
            }
            return null;
        }

        static object MjCall(object o, string name, params object[] args)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
                foreach (MethodInfo m in t.GetMethods(Flags | BindingFlags.DeclaredOnly))
                    if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(o, args);
            throw new MissingMethodException(o.GetType().Name, name);
        }

        static bool MjEnabled(object module)
        {
            object e = module != null ? MjGet(module, "Enabled") : null;
            return e is bool && (bool)e;
        }

        double Agl()
        {
            if (vessel == null) return double.NaN;
            double h = vessel.heightFromTerrain;
            if (h < 0 || vessel.mainBody.ocean && vessel.altitude < h) h = vessel.altitude;
            return h < 0 ? vessel.altitude : h;
        }

        bool MoonBlock(string k, string val, ConfigNode n)
        {
            if (k == "mjnode")
            {
                mjArgs = val.Trim().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                string kind = mjArgs.Length > 0 ? mjArgs[0].ToLowerInvariant() : "";
                BlkStart("mjnode", "MechJeb: " + val.Trim());
                mjStageLimit = n.HasValue("stageLimit") ? StageSpec(n.GetValue("stageLimit"), -1) : -1; mjStageNextUT = double.NaN; blkNode = n;
                goalAnswer = 0; goalNodes = null; circFix = false; circWaitSoi = false; circAligned = false;
                mjBody = null;
                if (kind == "transfer" || kind == "correction" || kind == "circularize")
                {
                    mjBody = FindBody(mjArgs.Length > 1 ? mjArgs[1] : "moon");
                    if (mjBody == null) { BlkFail("mjNode: nie ma ciała „" + (mjArgs.Length > 1 ? mjArgs[1] : "") + "”"); return true; }
                    if (kind != "circularize") FlightGlobals.fetch.SetVesselTarget(mjBody, true);
                }
                else if (kind == "periapsis") { }
                else if (kind == "moonreturn") { if (vessel.mainBody.referenceBody == null || vessel.mainBody == Planetarium.fetch.Sun) { BlkFail("mjNode = moonreturn: statek nie jest przy księżycu"); return true; } }
                else { BlkFail("mjNode: nieznany manewr „" + kind + "” (transfer, correction, circularize, periapsis, moonreturn)"); return true; }
                RdvLog(blk.name + ": przygotowanie");
                return true;
            }
            if (k == "askbody") { AskBodyStart(val, n); return true; }      // 1.77: FlightProgramRunner.Goal.cs
            if (k == "mjlaunchwait")
            {
                if (!BlkNeedTarget()) return true;
                string[] w = val.Trim().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                BlkStart("lwait", "okno startu pod spotkanie z „" + rdvTarget.vesselName + "”");
                mjLwAscent = w.Length > 0 ? Num(w[0], 240) : 240; mjLwDownrange = w.Length > 1 ? Num(w[1], 6) : 6; mjLwPark = w.Length > 2 ? Num(w[2], 60) : 60;
                mjLwR1 = rdvTarget.CoMD - vessel.mainBody.position; mjLwUT1 = Planetarium.GetUniversalTime();
                return true;
            }
            if (k == "mjland")
            {
                string[] w = val.Trim().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                BlkStart("mjland", "lądowanie MechJeb (" + val.Trim() + ")");
                // 1.77: „pick” – okienko z wyborem miejsca (znaczniki/waypointy, statki i bazy na powierzchni, miejsce w świetle, pod torem)
                mjLandPick = w.Length > 0 && (w[0].ToLowerInvariant() == "pick" || w[0].ToLowerInvariant() == "wybierz");
                mjLandPicked = false; mjLandAsked = false;
                if (mjLandPick) { mjLitMin = w.Length > 1 ? Num(w[1], 5) : 5; mjLitMax = w.Length > 2 ? Num(w[2], 20) : 20; }
                mjLandLit = w.Length > 0 && w[0].ToLowerInvariant() == "lit";
                if (mjLandLit) { mjLitMin = w.Length > 1 ? Num(w[1], 5) : 5; mjLitMax = w.Length > 2 ? Num(w[2], 20) : 20; }
                mjLandAny = !mjLandLit && !mjLandPick && w.Length < 2;
                if (!mjLandAny && !mjLandLit && !mjLandPick)
                {
                    mjLandLat = Num(w[0], double.NaN); mjLandLon = Num(w[1], double.NaN);
                    if (double.IsNaN(mjLandLat) || double.IsNaN(mjLandLon)) { BlkFail("mjLand: podaj „any” albo szerokość i długość"); return true; }
                }
                mjDropAgl = StepNum(n, "dropAgl", double.NaN); mjDropUT = double.NaN; mjCapLogged = false; mjFeasLogUT = double.NaN;
                mjDropSpeed = StepNum(n, "dropSpeed", 80); mjDropMinAgl = StepNum(n, "dropMinAgl", 1000);
                mjDropPart = (n.GetValue("dropPart") ?? "").Trim(); mjDropIgnite = (n.GetValue("dropIgnite") ?? "").Trim();
                if (mjDropPart.Length == 0) mjDropAgl = double.NaN;
                mjTouch = StepNum(n, "touchdown", 1.5);
                return true;
            }
            return false;
        }

        void MjNodeTick(double now)
        {
            object core = MjMaster();
            if (core == null) { BlkFail("brak MechJeba na statku"); return; }
            if (blk.st == 0)
            {
                if (now < blk.t0 + 1.0) return;            // MechJeb przejmuje nowy cel w następnej klatce
                if (goalNodes != null)                      // 1.77: czeka na odpowiedź w okienku (lot / teleport)
                {
                    if (goalAnswer == 0) { RendezvousInfo = blk.name + " – czeka na wybór w okienku"; return; }
                    var gn = goalNodes; goalNodes = null;
                    if (goalAnswer == 3) { GoalTeleport(); return; }
                    if (goalAnswer == 4) { BlkFail("odlot anulowany"); return; }
                    MjExecNodes(core, gn, now, goalAutoWarp); return;
                }
                string kind = mjArgs[0].ToLowerInvariant();
                Assembly asm = core.GetType().Assembly;
                object target = MjGet(core, "Target");
                List<KeyValuePair<Vector3d, double>> nodes = new List<KeyValuePair<Vector3d, double>>();
                string err;
                try
                {
                    if (kind == "periapsis")
                    {
                        // 1.72.2: zmiana perycentrum przy ciele, przy którym statek JEST (korekta przed wejściem w atmosferę Ziemi)
                        double km = mjArgs.Length > 1 ? Num(mjArgs[1], 50) : 50, ut = now + 60;
                        Type omc = asm.GetType("MuMech.OrbitalManeuverCalculator");
                        Vector3d dv = (Vector3d)omc.GetMethod("DeltaVToChangePeriapsis", new[] { typeof(Orbit), typeof(double), typeof(double) }).Invoke(null, new object[] { vessel.orbit, ut, vessel.mainBody.Radius + km * 1000 });
                        double tol = StepNum(blkNode, "tolKm", 5);
                        if (Math.Abs(vessel.orbit.PeA / 1000 - km) <= tol) { BlkDone(blk.name + ": perycentrum " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + " km – w tolerancji, bez korekty"); return; }
                        nodes.Add(new KeyValuePair<Vector3d, double>(dv, ut));
                        RdvLog(blk.name + ": perycentrum " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + " → " + km.ToString("F0", Inv) + " km, Δv " + dv.magnitude.ToString("F1", Inv) + " m/s");
                    }
                    else if (kind == "circularize")
                    {
                        Orbit p = vessel.orbit;
                        while (p != null && p.referenceBody != mjBody) p = p.nextPatch;
                        if (p == null) { BlkFail("mjNode = circularize: tor nie dochodzi do " + mjBody.bodyName + " (najpierw transfer / correction)"); return; }
                        // 1.77: perycentrum pod bezpieczną wysokością – najpierw poprawka perycentrum w strefie wpływu celu.
                        // Lot N1 29.12: korekta 4 doby przed Księżycem dała perycentrum −70 km (mały błąd impulsu × długi lot),
                        // program zaplanował hamowanie „w perycentrum −70 km” i LOK+LK uderzył w Księżyc.
                        double peKm = (p.PeR - mjBody.Radius) / 1000, safeKm = StepNum(blkNode, "minPe", 20), wantKm = StepNum(blkNode, "pe", 100);
                        bool align = StepNum(blkNode, "alignSite", 0) > 0 && RssbLandingScenario.HasSite(mjBody) && !circAligned && p.eccentricity >= 1;   // tylko na hiperboli (przed hamowaniem)
                        if (peKm < safeKm || align)
                        {
                            if (vessel.mainBody != mjBody)
                            {
                                if (!circWaitSoi)
                                {
                                    circWaitSoi = true;
                                    RdvLog(blk.name + ": perycentrum przy " + mjBody.bodyName + " " + peKm.ToString("F0", Inv) + " km" + (align ? ", płaszczyzna pod miejsce lądowania „" + RssbLandingScenario.Name + "”" : " (< " + safeKm.ToString("F0", Inv) + ")") + " – czekam na wejście w strefę wpływu, tam poprawka do " + wantKm.ToString("F0", Inv) + " km");
                                    if (p.StartUT > now + 120) ProgWarpTo(p.StartUT + 60);
                                }
                                RendezvousInfo = blk.name + ": do strefy wpływu " + mjBody.bodyName + " " + KSPUtil.PrintTimeCompact(Math.Max(0, p.StartUT - now), false) + " (potem poprawka perycentrum)";
                                blk.t0 = now; return;
                            }
                            circWaitSoi = false;
                            Type omc0 = asm.GetType("MuMech.OrbitalManeuverCalculator");
                            double uFix = now + 60;
                            Vector3d dvFix;
                            if (align && vessel.orbit.eccentricity >= 1)
                            {
                                dvFix = AlignDv(vessel.orbit, mjBody, uFix, mjBody.Radius + wantKm * 1000, RssbLandingScenario.Lat, RssbLandingScenario.Lon);
                                circAligned = true;
                                RdvLog(blk.name + ": płaszczyzna orbity przez miejsce lądowania „" + RssbLandingScenario.Name + "” + perycentrum " + wantKm.ToString("F0", Inv) + " km jednym impulsem");
                            }
                            else
                            {
                            if (align) circAligned = true;
                            dvFix = (Vector3d)omc0.GetMethod("DeltaVToChangePeriapsis", new[] { typeof(Orbit), typeof(double), typeof(double) }).Invoke(null, new object[] { vessel.orbit, uFix, mjBody.Radius + wantKm * 1000 });
                            }
                            nodes.Add(new KeyValuePair<Vector3d, double>(dvFix, uFix));
                            circFix = true;
                            RdvLog(blk.name + ": POPRAWKA perycentrum " + peKm.ToString("F0", Inv) + " → " + wantKm.ToString("F0", Inv) + " km, Δv " + dvFix.magnitude.ToString("F0", Inv) + " m/s (potem hamowanie)");
                        }
                        else
                        {
                        double u0 = Math.Max(now, p.StartUT) + 1;
                        double obt = p.getObtAtUT(u0);
                        double tPe = p.eccentricity >= 1 ? u0 - obt : u0 + (obt <= 0 ? -obt : p.period - obt);
                        if (tPe < now + 30) { BlkFail("mjNode = circularize: perycentrum za mniej niż 30 s"); return; }
                        Type omc = asm.GetType("MuMech.OrbitalManeuverCalculator");
                        Vector3d dv = (Vector3d)omc.GetMethod("DeltaVToCircularize", new[] { typeof(Orbit), typeof(double) }).Invoke(null, new object[] { p, tPe });
                        nodes.Add(new KeyValuePair<Vector3d, double>(dv, tPe));
                        RdvLog(blk.name + ": perycentrum " + ((p.PeR - mjBody.Radius) / 1000).ToString("F0", Inv) + " km za " + KSPUtil.PrintTimeCompact(tPe - now, false) + ", Δv " + dv.magnitude.ToString("F0", Inv) + " m/s");
                        }
                    }
                    else
                    {
                        // 1.77: cel krąży wokół Słońca (planeta, my przy Ziemi) – odlot międzyplanetarny MechJeba w najbliższym oknie (kąt fazowy)
                        bool interp = kind == "transfer" && mjBody.referenceBody != vessel.mainBody;
                        string tn = interp ? "MuMech.OperationInterplanetaryTransfer" : kind == "transfer" ? "MuMech.OperationGeneric" : kind == "correction" ? "MuMech.OperationCourseCorrection" : "MuMech.OperationMoonReturn";
                        object op = Activator.CreateInstance(asm.GetType(tn));
                        if (interp) MechJebPresets.SetMember(op, "WaitForPhaseAngle", "True", out err);
                        else if (kind == "transfer")
                        {
                            MechJebPresets.SetMember(op, "Capture", "False", out err); MechJebPresets.SetMember(op, "PlanCapture", "False", out err);
                            // 1.72.2: Rendezvous = True – przechwycenie Księżyca (False = „Transfer”: tylko apogeum na wysokości jego orbity,
                            // bez fazy – statek minąłby Księżyc). LagTime 0 = przylot w środek, perycentrum ustawia potem „correction”.
                            MechJebPresets.SetMember(op, "Rendezvous", "True", out err); MechJebPresets.SetMember(op, "Coplanar", "False", out err);
                            MechJebPresets.SetMember(op, "LagTime", "0", out err);
                        }
                        else if (kind == "correction")
                        {
                            double km = mjArgs.Length > 2 ? (mjArgs[2].ToLowerInvariant() == "auto" ? GoalKm(mjBody) : Num(mjArgs[2], 100)) : 100;
                            if (!MechJebPresets.SetMember(op, "CourseCorrectFinalPeA", (km * 1000).ToString("F0", Inv), out err)) RdvLog("correction: " + err);
                        }
                        else
                        {
                            double km = mjArgs.Length > 1 ? Num(mjArgs[1], 50) : 50;
                            if (!MechJebPresets.SetMember(op, "MoonReturnAltitude", (km * 1000).ToString("F0", Inv), out err)) RdvLog("moonreturn: " + err);
                        }
                        IEnumerable list = MjCall(op, "MakeNodes", vessel.orbit, now, target) as IEnumerable;
                        string msg = MjCall(op, "GetErrorMessage") as string;
                        if (list == null) { BlkFail(blk.name + ": MechJeb nie policzył manewru" + (string.IsNullOrEmpty(msg) ? "" : " – " + msg)); return; }
                        if (!string.IsNullOrEmpty(msg)) RdvLog(blk.name + ": MechJeb – " + msg);
                        foreach (object mp in list) nodes.Add(new KeyValuePair<Vector3d, double>((Vector3d)MjGet(mp, "dV"), (double)MjGet(mp, "UT")));
                    }
                }
                catch (Exception e)
                {
                    Exception ie = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                    BlkFail(blk.name + ": " + ie.Message); Debug.LogException(ie); return;
                }
                if (nodes.Count == 0) { BlkFail(blk.name + ": brak manewru"); return; }
                // 1.77: „ask = true” – przed odlotem pytanie: lot z przyspieszaniem czasu / czas przyspieszam sam / teleport na orbitę celu
                if (blkNode != null && (blkNode.GetValue("ask") ?? "").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim().ToLowerInvariant() == "true" && goalAnswer == 0)
                {
                    goalNodes = nodes; AskGoalHow(now, nodes); return;
                }
                MjExecNodes(core, nodes, now, goalAutoWarp);
                return;
            }
            // st == 1: wykonywanie
            RendezvousInfo = blk.name + (now < blk.ut ? " – impuls za " + KSPUtil.PrintTimeCompact(blk.ut - now, false) : " – impuls");
            if (mjStageLimit >= 0 && vessel.currentStage > mjStageLimit && vessel.ctrlState.mainThrottle > 0.05f && TotalThrust(vessel) < 0.01 &&
                (double.IsNaN(mjStageNextUT) || now >= mjStageNextUT))
            {
                int from = vessel.currentStage;
                StageManager.ActivateNextStage(); mjStageNextUT = now + 1.5;
                RdvLog(blk.name + ": stopień bez ciągu w trakcie impulsu – stage " + (from - 1));
                return;
            }
            if (MjEnabled(mjExec) || now < mjExecSince + 3) return;     // MechJeb włącza moduł w następnej klatce
            vessel.RemoveAllManeuverNodesSafe();
            Orbit o = vessel.orbit; Orbit nx = o.nextPatch;
            string info = (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.eccentricity < 1 ? (o.ApA / 1000).ToString("F0", Inv) : "∞") + " km przy " + o.referenceBody.bodyName;
            while (nx != null && nx.referenceBody != o.referenceBody && nx.referenceBody != null)
            {
                info += "; dalej " + nx.referenceBody.bodyName + ", perycentrum " + ((nx.PeR - nx.referenceBody.Radius) / 1000).ToString("F0", Inv) + " km";
                break;
            }
            if (circFix)       // 1.77: po poprawce perycentrum – od nowa hamowanie w (już bezpiecznym) perycentrum
            {
                circFix = false; blk.st = 0; blk.t0 = now;
                RdvLog(blk.name + ": poprawka perycentrum gotowa – " + info + "; teraz hamowanie");
                return;
            }
            BlkDone(blk.name + " – gotowe: " + info);
        }
        bool circFix, circWaitSoi, circAligned;

        /// <summary>1.77: impuls na hiperboli przy wejściu w strefę wpływu: perycentrum = rpWant i płaszczyzna orbity zawiera kierunek
        /// miejsca lądowania w chwili przejścia przez perycentrum (obrót ciała uwzględniony). Energia (|v|) bez zmian.
        /// Sprawdzone offline (Księżyc, r = SOI, v∞ ~0,9 km/s): perycentrum dokładnie 100 km, miejsce w płaszczyźnie, Δv 50–90 m/s.</summary>
        static Vector3d AlignDv(Orbit o, CelestialBody b, double ut, double rpWant, double lat, double lon)
        {
            Vector3d r = o.getRelativePositionAtUT(ut).xzy, v = o.getOrbitalVelocityAtUT(ut).xzy;
            double rm = r.magnitude, vm = v.magnitude, mu = b.gravParameter;
            Vector3d rh = r / rm;
            double obt = o.getObtAtUT(ut), tPe = ut - obt;                    // hiperbola: ObT < 0 przed perycentrum
            double rotDeg = b.rotationPeriod > 0 ? (tPe - Planetarium.GetUniversalTime()) / b.rotationPeriod * 360 : 0;
            Vector3d s = (b.GetWorldSurfacePosition(lat, lon + rotDeg, 0) - b.position).normalized;
            Vector3d n = Vector3d.Cross(rh, s);
            if (n.magnitude < 1e-6) return Vector3d.zero;
            n = n.normalized;
            Vector3d ncur = Vector3d.Cross(r, v).normalized;
            if (Vector3d.Dot(n, ncur) < 0) n = -n;
            double E = vm * vm / 2 - mu / rm;
            double h = rpWant * Math.Sqrt(2 * (E + mu / rpWant));
            double vt = Math.Min(vm, h / rm), vr = -Math.Sqrt(Math.Max(0, vm * vm - vt * vt));
            Vector3d vNew = vr * rh + vt * Vector3d.Cross(n, rh);
            return vNew - v;
        }

        void ApplyLandingChoice()
        {
            string md = RssbLandingScenario.Mode;
            mjLandLit = md == "lit"; mjLandAny = md == "any";
            if (md == "site")
            {
                double la, lo, brg;
                LandingSites.Offset(vessel, vessel.mainBody, RssbLandingScenario.Lat, RssbLandingScenario.Lon, out la, out lo, out brg);
                mjLandLat = la; mjLandLon = lo;
                if (RssbLandingScenario.OffsetM > 0)
                    RdvLog(blk.name + ": lądowanie " + RssbLandingScenario.OffsetM.ToString("F0", Inv) + " m od „" + RssbLandingScenario.Name + "” (" + RssbLandingScenario.DirName(RssbLandingScenario.OffsetDir) +
                           ", azymut " + brg.ToString("F0", Inv) + "°) – " + la.ToString("F4", Inv) + ", " + lo.ToString("F4", Inv));
            }
            mjLandPicked = true;
            RdvLog(blk.name + ": " + LandingSites.Check(vessel).Replace("\n", " | "));
        }


        /// <summary>
        /// 1.72.2: start z powierzchni pod spotkanie (LK → LOK): czeka (z przyspieszeniem czasu), aż cel będzie w kącie fazowym, przy którym
        /// po wznoszeniu (ascentS s, downrangeDeg ° łuku) na orbitę parkKm Hohmann na orbitę celu trafia prosto w cel – bez godzin
        /// czekania na fazę na orbicie (LK ma baterie na kilka godzin). Kąt liczony z dwóch położeń celu (układ świata „teraz”).
        /// </summary>
        void MjLaunchWaitTick(double now)
        {
            CelestialBody b = vessel.mainBody;
            if (blk.st == 0)
            {
                if (now < mjLwUT1 + 2) return;
                Vector3d r1 = mjLwR1, r2 = rdvTarget.CoMD - b.position;
                double dt = now - mjLwUT1;
                Vector3d h = Vector3d.Cross(r1, r2).normalized;
                Vector3d sp = Vector3d.Exclude(h, (vessel.CoMD - b.position)).normalized;
                Vector3d rt = r2.normalized;
                double phi = Vector3d.Angle(sp, rt) * Math.Sign(Vector3d.Dot(Vector3d.Cross(sp, rt), h));   // >0 – cel przed miejscem startu
                double rate = Vector3d.Angle(r1, r2) / dt;                                                    // °/s (względem powierzchni, gdy układ się obraca)
                double plane = 90 - Vector3d.Angle(h, (vessel.CoMD - b.position).normalized);
                double rT = r2.magnitude, rP = b.Radius + mjLwPark * 1000, a = (rT + rP) / 2;
                double th = Math.PI * Math.Sqrt(a * a * a / b.gravParameter);
                double nT = Math.Sqrt(b.gravParameter / (rT * rT * rT)) * 180 / Math.PI;
                double phi0 = 180 - nT * th - nT * mjLwAscent + mjLwDownrange;
                double wait = ((phi0 - phi) % 360 + 360) % 360 / rate;
                if (wait < 30) wait += 360 / rate;
                blk.ut = now + wait; blk.st = 1;
                RdvLog(blk.name + ": cel " + phi.ToString("F1", Inv) + "° od miejsca startu (płaszczyzna celu " + Math.Abs(plane).ToString("F1", Inv) + "° od nas), potrzeba " + phi0.ToString("F1", Inv) +
                       "° – start za " + KSPUtil.PrintTimeCompact(wait, false) + " (Hohmann " + mjLwPark.ToString("F0", Inv) + " → " + ((rT - b.Radius) / 1000).ToString("F0", Inv) + " km, " + (th / 60).ToString("F0", Inv) + " min)");
                if (Math.Abs(plane) > 3) RdvLog(blk.name + ": UWAGA – miejsce startu " + Math.Abs(plane).ToString("F1", Inv) + "° od płaszczyzny celu: korekta płaszczyzny ≈" + (2 * 1630 * Math.Sin(Math.Abs(plane) * Math.PI / 360)).ToString("F0", Inv) + " m/s");
                if (wait > 90) ProgWarpTo(blk.ut - 30);
                return;
            }
            RendezvousInfo = blk.name + ": start za " + KSPUtil.PrintTimeCompact(Math.Max(0, blk.ut - now), false);
            if (now >= blk.ut) { if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true); BlkDone(blk.name + ": czas startu"); }
        }

        void MjLandTick(double now)
        {
            object core = MjMaster();
            if (core == null) { BlkFail("brak MechJeba na statku"); return; }
            if (blk.st == 0)
            {
                if (now < blk.t0 + 1.0) return;
                if (mjLandPick && !mjLandPicked)
                {
                    // 1.77: miejsce wybrane wcześniej (na starcie albo w trakcie lotu) – bez pytania; inaczej okienko
                    string md = RssbLandingScenario.Mode;
                    if (md != "" && RssbLandingScenario.Body == vessel.mainBody.name) { ApplyLandingChoice(); }
                    else
                    {
                        if (!mjLandAsked) { mjLandAsked = true; LandingSites.Ask(vessel.mainBody, vessel, chk => { if (RssbLandingScenario.Body == vessel.mainBody.name && RssbLandingScenario.Mode != "") ApplyLandingChoice(); else { mjLandLit = true; mjLandAny = false; mjLandPicked = true; } }); }
                        RendezvousInfo = blk.name + ": czeka na wybór miejsca lądowania w okienku";
                        blk.t0 = now - 1; return;
                    }
                }
                mjLandMod = Module(core, "MechJebModuleLandingAutopilot");
                if (mjLandMod == null) { BlkFail("brak modułu Landing MechJeba"); return; }
                string err;
                MechJebPresets.SetMember(mjLandMod, "TouchdownSpeed", mjTouch.ToString("F1", Inv), out err);
                MechJebPresets.SetMember(mjLandMod, "DeployGears", "True", out err);
                MechJebPresets.SetMember(mjLandMod, "RCSAdjustment", "True", out err);
                ReleaseAttitude(); holdAttitude = false;
                vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                if (mjLandLit)
                {
                    double la, lo, el; string why;
                    if (!FindLitSite(mjLitMin, mjLitMax, out la, out lo, out el, out why)) { BlkFail("lądowanie w świetle: " + why); return; }
                    mjLandLat = la; mjLandLon = lo;
                    RdvLog(blk.name + ": miejsce w świetle pod torem – " + la.ToString("F2", Inv) + ", " + lo.ToString("F2", Inv) + ", Słońce " + el.ToString("F1", Inv) + "° " + why);
                }
                try
                {
                    if (mjLandAny) MjCall(mjLandMod, "LandUntargeted", this);
                    else
                    {
                        MjCall(MjGet(core, "Target"), "SetPositionTarget", vessel.mainBody, mjLandLat, mjLandLon);
                        MjCall(mjLandMod, "LandAtPositionTarget", this);
                    }
                }
                catch (Exception e)
                {
                    Exception ie = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                    BlkFail("lądowanie: " + ie.Message); Debug.LogException(ie); return;
                }
                blk.st = 1; mjExecSince = now;
                RdvLog(blk.name + ": MechJeb ląduje" + (mjLandAny ? " (pod torem lotu)" : " w " + mjLandLat.ToString("F2", Inv) + ", " + mjLandLon.ToString("F2", Inv)) +
                       (!double.IsNaN(mjDropAgl) ? "; odrzut „" + mjDropPart + "” na " + mjDropAgl.ToString("F0", Inv) + " m nad gruntem" : ""));
                return;
            }
            double agl = Agl();
            RendezvousInfo = blk.name + ": " + agl.ToString("F0", Inv) + " m nad gruntem, " + vessel.srfSpeed.ToString("F0", Inv) + " m/s";
            // 1.78.1: MechJeb (LowDeorbitBurn) przyspiesza czas do punktu zejścia tylko przy prędkości kątowej < 0,001 rad/s,
            // a resztkowego obrotu wokół osi podłużnej sam nie wygasza (lot LK 29.12 04:08: 1,9°/s po wyjściu z warpu – MechJeb
            // czekał na ×1 do punktu zejścia, ~1 h). Krótki warp na szynach zeruje obrót, dalej MechJeb przyspiesza sam.
            if (vessel.ctrlState.mainThrottle < 0.01f && agl > 15000 && TimeWarp.CurrentRateIndex == 0 && vessel.angularVelocity.magnitude >= 0.001
                && now > mjSpinNudgeUT + 15 && now > mjExecSince + 10 && MjLandWaiting())
            {
                mjSpinNudgeUT = now;
                TimeWarp.fetch.Mode = TimeWarp.Modes.HIGH;
                TimeWarp.SetRate(1, true);
                RdvLog(blk.name + ": statek obraca się (" + (vessel.angularVelocity.magnitude * 180 / Math.PI).ToString("F1", Inv) + "°/s) – MechJeb nie przyspiesza czasu; krótki warp zeruje obrót");
            }
            // 1.77: odrzut tylko wtedy, gdy lądownik na własnym silniku zdąży wyhamować: v² ≤ 2·a·0,85·(wys − 300 m),
            // a = ciąg silników lądownika / jego masa − g. Wcześniej „< 80 m/s poniżej 3 km albo najpóźniej na 1 km” – offline (N1, LK
            // 5,6 t, RD-858 17–20 kN, netto ~1,4–2 m/s²): MechJeb schodzi profilem liczonym z dużego ciągu Bloku D, przy 1 km ma ~90 m/s,
            // a LK potrzebuje do wyhamowania ~2,3 km – rozbicie. Dlatego ciąg stopnia hamującego jest ograniczony tak, żeby jego
            // przyspieszenie netto = 0,75 przyspieszenia LK: profil MechJeba jest wtedy taki, że LK zawsze go dokończy
            // (symulacja 1D: odrzut na 3 km przy 65–89 m/s, przyziemienie 1,5 m/s dla 15/17/20 kN).
            // Albo gdy stopniowi hamującemu skończy się paliwo (przepustnica jest, ciągu nie ma) – N1M: Blok Sr na styk.
            bool dry = BrakeStageDry(now);
            bool feasible = false;
            if (!double.IsNaN(mjDropAgl) && double.IsNaN(mjDropUT))
            {
                double fL, mL, fD; List<ModuleEngines> dEng;
                if (DropSides(out fL, out mL, out fD, out dEng))
                {
                    double gS = vessel.mainBody.gravParameter / (vessel.mainBody.Radius * vessel.mainBody.Radius);
                    double aL = fL / mL - gS, m = vessel.GetTotalMass();
                    if (aL > 0.2 && fD > 0)
                    {
                        float pct = (float)Math.Max(5, Math.Min(100, (aL * 0.75 + gS) * m / fD * 100));
                        foreach (ModuleEngines e in dEng) e.thrustPercentage = pct;
                        if (!mjCapLogged) { mjCapLogged = true; RdvLog(blk.name + ": stopień hamujący ograniczony do " + pct.ToString("F0", Inv) + " % ciągu – lądownik po odrzucie: " + (fL).ToString("F1", Inv) + " kN / " + mL.ToString("F2", Inv) + " t, netto " + aL.ToString("F2", Inv) + " m/s²"); }
                        double v = vessel.srfSpeed;
                        feasible = agl < mjDropAgl && v * v <= 2 * aL * 0.85 * (agl - 300);
                        if (agl < mjDropAgl && !feasible && (double.IsNaN(mjFeasLogUT) || now > mjFeasLogUT + 10))
                        { mjFeasLogUT = now; RdvLog(blk.name + ": " + agl.ToString("F0", Inv) + " m, " + v.ToString("F0", Inv) + " m/s – za szybko na odrzut (LK wyhamuje do " + Math.Sqrt(Math.Max(0, 2 * aL * 0.85 * (agl - 300))).ToString("F0", Inv) + " m/s), Blok D hamuje dalej"); }
                    }
                    else feasible = agl < mjDropAgl && vessel.srfSpeed < mjDropSpeed;      // bez danych – stare kryterium
                }
                else feasible = agl < mjDropAgl && vessel.srfSpeed < mjDropSpeed;
            }
            if (!double.IsNaN(mjDropAgl) && !vessel.Landed && (feasible || dry || !double.IsNaN(mjDropUT)))
            {
                if (double.IsNaN(mjDropUT))
                {
                    // najpierw wyłączyć pracujące silniki (inaczej odrzucony, ciągnący stopień wjeżdża w statek – Sojuz 26.11)
                    int off = 0;
                    foreach (Part p in vessel.parts)
                        foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                            if (e.EngineIgnited && !e.flameout) { e.Shutdown(); off++; }
                    mjDropUT = now + 0.3;
                    RdvLog(blk.name + ": " + agl.ToString("F0", Inv) + " m – wyłączone silniki stopnia hamującego (" + off + "), odrzut za 0,3 s");
                    return;
                }
                if (now >= mjDropUT)
                {
                    int d = PartsAct(mjDropPart, "decouple"), ig = mjDropIgnite.Length > 0 ? PartsAct(mjDropIgnite, "ignite") : 0;
                    mjDropAgl = double.NaN; mjDropUT = double.NaN;
                    RdvLog(blk.name + ": odrzut „" + mjDropPart + "” (" + d + "), zapłon „" + mjDropIgnite + "” (" + ig + ") na " + agl.ToString("F0", Inv) + " m, " + vessel.srfSpeed.ToString("F0", Inv) + " m/s");
                }
                return;
            }
            if ((vessel.Landed || vessel.Splashed) && vessel.srfSpeed < 1.5)
            {
                try { if (MjEnabled(mjLandMod)) MjCall(mjLandMod, "StopLanding"); } catch { }
                FlightInputHandler.state.mainThrottle = 0f; vessel.ctrlState.mainThrottle = 0f;
                vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
                BlkDone(blk.name + " – wylądował: " + vessel.latitude.ToString("F3", Inv) + ", " + vessel.longitude.ToString("F3", Inv));
                return;
            }
            if (!MjEnabled(mjLandMod) && now > mjExecSince + 5 && !vessel.Landed) BlkFail("MechJeb przerwał lądowanie (statek w locie)");
        }

        /// <summary>Zatrzymanie programu: MechJeb przestaje wykonywać węzeł / lądować (inaczej sterowałby dalej i blokował SAS).</summary>
        void StopMoon()
        {
            try { if (mjExec != null && MjEnabled(mjExec)) { MjCall(mjExec, "Abort"); FlightLogger.Event("Program lotu: MechJeb Node Executor przerwany"); } } catch { }
            try { if (mjLandMod != null && MjEnabled(mjLandMod)) { MjCall(mjLandMod, "StopLanding"); FlightLogger.Event("Program lotu: lądowanie MechJeba przerwane"); } } catch { }
            mjExec = null; mjLandMod = null; mjDropUT = double.NaN;
        }

        /// <summary>Czynność na częściach pasujących do regex: decouple (odłączacze), ignite (zapłon silników), chute (spadochrony).</summary>
        bool mjCapLogged; double mjFeasLogUT = double.NaN;
        double mjSpinNudgeUT = double.NegativeInfinity;

        /// <summary>Δv [m/s] statku bez części pasujących do regex: Isp·g0·ln(m0 / (m0 − paliwo)); paliwo = zasoby, które spalają
        /// silniki z pozostałych części (bez RCS i stałego paliwa), Isp próżniowe ważone ciągiem.</summary>
        double DvWithout(string regex)
        {
            var rx = new System.Text.RegularExpressions.Regex(regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            double m0 = 0, fuel = 0, thr = 0, thrIsp = 0;
            var props = new HashSet<int>();
            foreach (Part p in vessel.parts)
            {
                if (p == null || p.partInfo == null || rx.IsMatch(p.partInfo.name)) continue;
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                {
                    if (e.propellants == null || e.propellants.Exists(pr => pr.name == "SolidFuel")) continue;
                    double isp = e.atmosphereCurve != null ? e.atmosphereCurve.Evaluate(0f) : 0;
                    if (isp <= 0 || e.maxThrust <= 0) continue;
                    thr += e.maxThrust; thrIsp += e.maxThrust / isp;
                    foreach (Propellant pr in e.propellants) if (!pr.ignoreForIsp) props.Add(pr.id);
                }
            }
            foreach (Part p in vessel.parts)
            {
                if (p == null || p.partInfo == null || rx.IsMatch(p.partInfo.name)) continue;
                m0 += p.mass + p.GetResourceMass();
                foreach (PartResource r in p.Resources) if (props.Contains(r.info.id)) fuel += r.amount * r.info.density;
            }
            if (thr <= 0 || m0 <= fuel || fuel <= 0) return 0;
            double ispAvg = thr / thrIsp;
            return ispAvg * 9.80665 * Math.Log(m0 / (m0 - fuel));
        }
        double mjDrySince = double.NaN;

        /// <summary>1.78.2: stopień hamujący naprawdę bez paliwa – WSZYSTKIE jego silniki zgasły (flameout) albo nie mają już
        /// paliwa, nieprzerwanie ≥ 1 s. Wcześniej „przepustnica > 0,1, ciąg 0” – lot LK 29.12 04:17: na starcie hamowania
        /// (MechJeb DecelerationBurn) silniki Bloku D przez ułamek sekundy nie dawały ciągu i Blok D z ~6 t paliwa
        /// odpadł na 88 km. Bez danych o stopniu – stary warunek, ale przez ≥ 3 s.</summary>
        bool BrakeStageDry(double now)
        {
            double fL, mL, fD; List<ModuleEngines> dEng;
            bool cond; double need;
            if (DropSides(out fL, out mL, out fD, out dEng) && dEng.Count > 0)
            {
                need = 1;
                cond = vessel.ctrlState.mainThrottle > 0.1f && dEng.All(e => e.flameout || EngineOutOfFuel(e));
            }
            else
            {
                need = 3;
                cond = vessel.ctrlState.mainThrottle > 0.1f && TotalThrust(vessel) < 0.01 && now > mjExecSince + 5;
            }
            if (!cond) { mjDrySince = double.NaN; return false; }
            if (double.IsNaN(mjDrySince)) mjDrySince = now;
            return now - mjDrySince >= need;
        }

        static bool EngineOutOfFuel(ModuleEngines e)
        {
            if (e.propellants == null || e.propellants.Count == 0) return false;
            foreach (Propellant pr in e.propellants)
            {
                if (pr.ignoreForIsp || pr.resourceDef == null) continue;
                double amt, max; e.part.GetConnectedResourceTotals(pr.id, pr.GetFlowMode(), out amt, out max, true);
                if (amt <= 1e-4) return true;
            }
            return false;
        }

        /// <summary>MechJeb Landing czeka na punkt zejścia (krok DeorbitBurn/LowDeorbitBurn, impuls jeszcze nie wyzwolony).</summary>
        bool MjLandWaiting()
        {
            try
            {
                if (mjLandMod == null) return false;
                object step = null;
                for (Type t = mjLandMod.GetType(); t != null && step == null; t = t.BaseType)
                    foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        Type ft = f.FieldType; bool isStep = false;
                        for (Type q = ft; q != null; q = q.BaseType) if (q.Name == "AutopilotStep") { isStep = true; break; }
                        if (isStep) { step = f.GetValue(mjLandMod); if (step != null) break; }
                    }
                if (step == null || !step.GetType().Name.EndsWith("DeorbitBurn")) return false;
                FieldInfo trg = step.GetType().GetField("_deorbitBurnTriggered", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                return trg != null && !(bool)trg.GetValue(step);
            }
            catch { return false; }
        }

        /// <summary>1.77: podział statku na odłączniku mjDropPart: strona z silnikami mjDropIgnite (lądownik) – ich ciąg [kN] i masa [t];
        /// druga strona (stopień hamujący) – ciąg jej silników i lista tych silników.</summary>
        bool DropSides(out double fL, out double mL, out double fD, out List<ModuleEngines> dEng)
        {
            fL = 0; mL = 0; fD = 0; dEng = new List<ModuleEngines>();
            if (string.IsNullOrEmpty(mjDropPart)) return false;
            var rxD = new System.Text.RegularExpressions.Regex(mjDropPart, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string ig = mjDropIgnite; int at = ig.IndexOf(" @", StringComparison.Ordinal); if (at >= 0) ig = ig.Substring(0, at);
            var rxI = ig.Length > 0 ? new System.Text.RegularExpressions.Regex(ig.Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase) : null;
            Part dp = vessel.parts.FirstOrDefault(p => p != null && p.partInfo != null && rxD.IsMatch(p.partInfo.name));
            if (dp == null || rxI == null) return false;
            var sub = new HashSet<Part>(); var st = new Stack<Part>(); st.Push(dp);
            while (st.Count > 0) { Part q = st.Pop(); if (!sub.Add(q)) continue; foreach (Part c in q.children) st.Push(c); }
            bool landerInSub = sub.Any(p => p.partInfo != null && rxI.IsMatch(p.partInfo.name) && p != dp);
            foreach (Part p in vessel.parts)
            {
                if (p == null || p == dp) continue;
                bool lander = sub.Contains(p) == landerInSub;
                if (lander) mL += p.mass + p.GetResourceMass();
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                {
                    if (e.propellants != null && e.propellants.Exists(pr => pr.name == "SolidFuel")) continue;
                    if (lander) { if (rxI.IsMatch(p.partInfo.name)) fL += e.maxThrust; }
                    else { fD += e.maxThrust; dEng.Add(e); }
                }
            }
            return mL > 0 && fL > 0;
        }

        int PartsAct(string regex, string what)
        {
            // 1.72.4: „regex @Id1,Id2” – tylko silniki o tych engineID (np. LEK_PS: główny i sterujące, bez dociskowych)
            HashSet<string> ids = null;
            int at = regex.IndexOf(" @", StringComparison.Ordinal);
            if (at >= 0)
            {
                ids = new HashSet<string>(regex.Substring(at + 2).Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
                regex = regex.Substring(0, at).Trim();
            }
            System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int cnt = 0;
            foreach (Part p in vessel.parts.ToArray())
            {
                if (p == null || p.partInfo == null || !rx.IsMatch(p.partInfo.name)) continue;
                if (what == "decouple" && (p.FindModuleImplementing<ModuleDecouple>() != null || p.FindModuleImplementing<ModuleAnchoredDecoupler>() != null)) { EngineGroups.Decouple(p); cnt++; }
                if (what == "ignite") foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>()) if (!e.EngineIgnited && (ids == null || ids.Contains(e.engineID ?? ""))) { e.Activate(); cnt++; }
                if (what == "chute") foreach (ModuleParachute c in p.FindModulesImplementing<ModuleParachute>()) if (c.deploymentState == ModuleParachute.deploymentStates.STOWED) { c.Deploy(); cnt++; }
            }
            return cnt;
        }


        // ------------------------------------------------------------------ 1.72.1: okno startowe na Księżyc
        // Orbita parkingowa ma nachylenie i (51,6° z Bajkonuru) i przechodzi przez wyrzutnię w chwili startu (lot na północny wschód).
        // Odlot do Księżyca jest tani tylko wtedy, gdy Księżyc W CHWILI PRZYLOTU leży w płaszczyźnie tej orbity – inaczej
        // MechJeb musi skręcać płaszczyznę (dziesiątki stopni, km/s), a Blok G ma Δv tylko na odlot w płaszczyźnie.
        // Płaszczyzna obraca się z Ziemią, więc warunek spełniają dwie chwile startu na dobę. Model: Ziemia obraca się pod
        // migawką „teraz” (ten sam sposób co okno pod lądowanie w dzień), Księżyc z jego orbity (KSP), przelot Hohmanna,
        // postój na orbicie parkingowej moonCoast [s] przed impulsem.
        Vector3d MoonDirAt(CelestialBody earth, CelestialBody moon, double ut)
        {
            // kierunek do Księżyca w układzie świata „teraz”: wektor z orbity (zup) przeniesiony przez dwie pary wektorów
            // (oś obrotu Ziemi i obecny kierunek do Księżyca), żeby nie zależeć od obrotu układu świata w KSP
            double now = Planetarium.GetUniversalTime();
            Vector3d mz0 = moon.orbit.getRelativePositionAtUT(now), mz = moon.orbit.getRelativePositionAtUT(ut);
            Vector3d az1 = new Vector3d(0, 0, 1), az2 = Vector3d.Exclude(az1, mz0).normalized, az3 = Vector3d.Cross(az1, az2);
            Vector3d bw1 = earth.RotationAxis.normalized, mw0 = moon.position - earth.position;
            Vector3d bw2 = Vector3d.Exclude(bw1, mw0).normalized, bw3 = Vector3d.Cross(bw1, bw2) * moonHand;
            return (Vector3d.Dot(mz, az1) * bw1 + Vector3d.Dot(mz, az2) * bw2 + Vector3d.Dot(mz, az3) * bw3).normalized;
        }
        double moonHand = 1;

        /// <summary>Normalna płaszczyzny orbity parkingowej, gdy start nastąpi w chwili ut (lot na północny wschód, nachylenie inc).</summary>
        Vector3d ParkNormalAt(CelestialBody b, double lat, double lon, double inc, double ut)
        {
            double dLon = b.rotates && b.rotationPeriod > 0 ? 360.0 * (ut - Planetarium.GetUniversalTime()) / b.rotationPeriod : 0;
            Vector3d p0 = b.GetWorldSurfacePosition(lat, lon + dLon, 0);
            Vector3d up = (p0 - b.position).normalized;
            Vector3d east = (b.GetWorldSurfacePosition(lat, lon + dLon + 0.01, 0) - p0).normalized;
            Vector3d north = (b.GetWorldSurfacePosition(lat + 0.01, lon + dLon, 0) - p0).normalized;
            double sb = Math.Min(1, Math.Cos(inc * Math.PI / 180) / Math.Cos(lat * Math.PI / 180));
            Vector3d dir = Math.Sqrt(1 - sb * sb) * north + sb * east;      // azymut z północy: sin β = cos i / cos φ
            return Vector3d.Cross(up, dir).normalized;
        }

        /// <summary>Najbliższe okno startowe na Księżyc w ciągu 2 dób: chwila startu, kąt Księżyca od płaszczyzny w chwili przylotu.</summary>
        bool FindMoonWindow(CelestialBody b, CelestialBody moon, double inc, double parkKm, double coast, out double L, out double tTr)
        {
            List<double> all = FindMoonWindows(b, moon, inc, parkKm, coast, 2, out tTr);
            L = all.Count > 0 ? all[0] : double.NaN;
            return all.Count > 0;
        }

        /// <summary>1.74: wszystkie okna startowe na Księżyc w ciągu „days” dób (dwa na dobę).</summary>
        List<double> FindMoonWindows(CelestialBody b, CelestialBody moon, double inc, double parkKm, double coast, double days, out double tTr)
        {
            List<double> res = new List<double>();
            double now = Planetarium.GetUniversalTime(), lat = vessel.latitude, lon = vessel.longitude;
            double r1 = b.Radius + parkKm * 1000, a = (r1 + moon.orbit.semiMajorAxis) / 2;
            tTr = Math.PI * Math.Sqrt(a * a * a / b.gravParameter);
            double tt = tTr;
            // kierunek ruchu Księżyca w układzie świata: na wschód (prograde) – sprawdzenie skrętności przeniesienia wektorów
            moonHand = 1;
            Vector3d m0 = MoonDirAt(b, moon, now), m1 = MoonDirAt(b, moon, now + 3600);
            double mLat = b.GetLatitude(moon.position), mLon = b.GetLongitude(moon.position);
            Vector3d eM = (b.GetWorldSurfacePosition(mLat, mLon + 0.01, 0) - b.GetWorldSurfacePosition(mLat, mLon, 0)).normalized;
            if (Vector3d.Dot(m1 - m0, eM) < 0) moonHand = -1;
            Func<double, double> f = t => Vector3d.Dot(ParkNormalAt(b, lat, lon, inc, t), MoonDirAt(b, moon, t + coast + tt));
            double step = 120, t0 = now + 600, f0 = f(t0);
            for (double t1 = t0 + step; t1 < now + days * 86400; t1 += step)
            {
                double f1 = f(t1);
                if (Math.Sign(f1) == Math.Sign(f0)) { t0 = t1; f0 = f1; continue; }
                double lo = t0, hi = t1, flo = f0;
                for (int k = 0; k < 30; k++) { double m = (lo + hi) / 2, fm = f(m); if (Math.Sign(fm) == Math.Sign(flo)) { lo = m; flo = fm; } else hi = m; }
                res.Add((lo + hi) / 2);
                t0 = t1; f0 = f1;
            }
            return res;
        }

        void AskMoonWindow(ConfigNode pn)
        {
            CelestialBody b = vessel.mainBody, moon = FindBody(pn.GetValue("moonWindow").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim());
            if (moon == null || moon.orbit == null || moon.referenceBody != b) { FlightLogger.Event("Okno na Księżyc: nie ma takiego księżyca – start bez okna"); return; }
            double inc = Num(pn.GetValue("moonWindowInc"), 51.6), park = Num(pn.GetValue("moonWindowPark"), 220), coast = Num(pn.GetValue("moonCoast"), 3600);
            double L, tTr;
            double now = Planetarium.GetUniversalTime();
            // 1.74: moonWindowNight = true – woli okno w nocy nad wyrzutnią (jak 2. i 3. N1). 1.76: moonWindowTime = dzien | noc | dowolnie
            // (domyślne w okienku), a w okienku osobne przyciski: najbliższe okno, najbliższe w dzień, najbliższe w nocy. Szuka do 4 dób.
            string pref = ((pn.GetValue("moonWindowTime") ?? "").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim().ToLowerInvariant());
            if (pref.Length == 0 && (pn.GetValue("moonWindowNight") ?? "").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim().ToLowerInvariant() == "true") pref = "noc";
            bool night = pref.StartsWith("noc") || pref == "night", day = pref.StartsWith("dz") || pref == "day";
            // 1.77: szuka do 30 dób – okna przesuwają się o ~50 min na dobę (Księżyc), więc w 4 dobach często wszystkie wypadały w nocy
            List<double> wins = FindMoonWindows(b, moon, inc, park, coast, 30, out tTr);
            L = wins.Count > 0 ? wins[0] : double.NaN;
            double wDay = double.NaN, wNight = double.NaN;
            string dn = "";
            if (wins.Count > 0)
            {
                List<string> lst = new List<string>();
                foreach (double w in wins)
                {
                    double e = SunElevationAt(b, vessel.latitude, vessel.longitude, w);
                    if (lst.Count < 8) lst.Add(KSPUtil.PrintTimeCompact(w - now, false) + (e < -6 ? " (noc)" : e < 0 ? " (zmierzch)" : " (dzień)"));
                    if (double.IsNaN(wDay) && e > 10) wDay = w;           // dzień: Bajkonur w pełnym słońcu – Słońce co najmniej 10° nad horyzontem
                    if (double.IsNaN(wNight) && e < -6) wNight = w;       // noc: za zmierzchem cywilnym
                }
                if (night && !double.IsNaN(wNight)) L = wNight;
                if (day && !double.IsNaN(wDay)) L = wDay;
                double eL = SunElevationAt(b, vessel.latitude, vessel.longitude, L);
                dn = "\nNad wyrzutnią będzie wtedy " + (eL < -6 ? "noc" : eL < 0 ? "zmierzch" : "dzień") + " (Słońce " + eL.ToString("F0", Inv) + "°)." +
                     (night ? " Program woli okno w nocy." : day ? " Program woli okno w dzień." : "") + "\nOkna: " + string.Join(", ", lst.ToArray());
            }
            if (wins.Count == 0)
            {
                FlightLogger.Event("Okno na Księżyc: nie znaleziono w 30 dobach – start bez okna");
                PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), "RSSBalancerMoonWindow", "Okno na Księżyc",
                    "Nie znalazłem okna startowego w 30 dobach. Start teraz – odlot może wymagać dużej zmiany płaszczyzny.", "OK", false, HighLogic.UISkin);
                return;
            }
            double offNow = Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(ParkNormalAt(b, vessel.latitude, vessel.longitude, inc, now), MoonDirAt(b, moon, now + coast + tTr))))) * 180 / Math.PI;
            string msg = "Okno startowe na " + moon.bodyName + ": start za " + KSPUtil.PrintTimeCompact(L - now, false) +
                         " – wtedy orbita " + park.ToString("F0", Inv) + " km / " + inc.ToString("F1", Inv) + "° będzie w płaszczyźnie Księżyca w chwili przylotu (przelot ok. " +
                         (tTr / 86400).ToString("F1", Inv) + " doby)." + dn + "\nStart teraz: Księżyc " + Math.Abs(offNow).ToString("F0", Inv) + "° od płaszczyzny orbity – odlot byłby dużo droższy.\n\nPrzyspieszyć czas do okna?";
            FlightLogger.Event("Okno na Księżyc: start za " + KSPUtil.PrintTimeCompact(L - now, false) + ", przelot " + (tTr / 3600).ToString("F0", Inv) + " h, teraz " + offNow.ToString("F1", Inv) + "° od płaszczyzny (skrętność " + moonHand + ")");
            launchHoldUT = double.PositiveInfinity;
            double Lc = L;
            Action<double, string> go = (w, what) =>
            {
                launchHoldUT = w;
                FlightLogger.Event("Okno na Księżyc: wybrano " + what + " – start za " + KSPUtil.PrintTimeCompact(w - Planetarium.GetUniversalTime(), false));
                if (w - Planetarium.GetUniversalTime() > 60) ProgWarpTo(w - 15);
            };
            var btns = new List<DialogGUIBase>();
            // 1.77: zawsze trzy wyraźne wybory z porą dnia nad wyrzutnią (wcześniej, gdy najbliższe okno było już w dzień,
            // przycisku „w dzień” nie było i wyglądało, jakby program nie pytał)
            Func<double, string> pora = w => { double e = SunElevationAt(b, vessel.latitude, vessel.longitude, w); return e < -6 ? "noc" : e < 0 ? "zmierzch" : "dzień"; };
            btns.Add(new DialogGUIButton("Najbliższe okno – za " + KSPUtil.PrintTimeCompact(Lc - now, false) + " (" + pora(Lc) + ")", () => go(Lc, "najbliższe okno")));
            if (!double.IsNaN(wDay)) { double w = wDay; btns.Add(new DialogGUIButton("Start w dzień – za " + KSPUtil.PrintTimeCompact(w - now, false) + " (Słońce " + SunElevationAt(b, vessel.latitude, vessel.longitude, w).ToString("F0", Inv) + "°)", () => go(w, "okno w dzień"))); }
            if (!double.IsNaN(wNight)) { double w = wNight; btns.Add(new DialogGUIButton("Start w nocy – za " + KSPUtil.PrintTimeCompact(w - now, false), () => go(w, "okno w nocy"))); }
            if (double.IsNaN(wDay)) msg += "\n(W 30 dobach nie ma okna w dzień.)";
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerMoonWindow", msg, "Okno na Księżyc – kiedy startować?", HighLogic.UISkin,
                    btns.Concat(new DialogGUIBase[] {
                    new DialogGUIButton("Nie – start teraz", () =>
                    {
                        launchHoldUT = double.NaN;
                        lastActivation = Planetarium.GetUniversalTime();
                        FlightLogger.Event("Okno na Księżyc: pominięte – start teraz");
                    }) }).ToArray()),
                false, HighLogic.UISkin);
        }

        /// <summary>
        /// 1.74: miejsce lądowania pod torem lotu, w którym w chwili przelotu Słońce stoi minSun…maxSun° nad horyzontem, najlepiej
        /// rano (Słońce wschodzi – długie cienie, teren widać, jeszcze nie gorąco; jak w planach LK i Apollo). Szuka od 0,3 do 1,3
        /// okrążenia naprzód (MechJeb potrzebuje chwili na zejście z orbity). Układ inercjalny orbity (zup): oś obrotu ciała = Z;
        /// długość geograficzna z kąta względem statku teraz, poprawiona o obrót ciała do chwili przelotu.
        /// </summary>
        bool FindLitSite(double minSun, double maxSun, out double lat, out double lon, out double elev, out string why)
        {
            lat = lon = elev = double.NaN; why = "";
            CelestialBody b = vessel.mainBody;
            Orbit o = vessel.orbit;
            if (o.eccentricity >= 1 || b == Planetarium.fetch.Sun) { why = "statek nie jest na orbicie ciała"; return false; }
            double now = Planetarium.GetUniversalTime(), P = o.period;
            Vector3d r0 = o.getRelativePositionAtUT(now), v0 = o.getOrbitalVelocityAtUT(now);
            // kierunek: czy długość rośnie z kątem w zup (ruch na wschód) – po prędkości statku nad powierzchnią
            Vector3d eW = (b.GetWorldSurfacePosition(vessel.latitude, vessel.longitude + 0.01, 0) - b.GetWorldSurfacePosition(vessel.latitude, vessel.longitude, 0)).normalized;
            double eastSpeed = Vector3d.Dot(vessel.obt_velocity, eW);
            double azRate = r0.x * v0.y - r0.y * v0.x;
            double sgn = Math.Sign(eastSpeed) == Math.Sign(azRate) || Math.Abs(eastSpeed) < 1 ? 1 : -1;
            double latChk = Math.Asin(r0.z / r0.magnitude) * 180 / Math.PI;
            if (Math.Abs(latChk - vessel.latitude) > 1) why += "(oś obrotu: szer. " + latChk.ToString("F1", Inv) + " ≠ " + vessel.latitude.ToString("F1", Inv) + ") ";
            double a0 = Math.Atan2(r0.y, r0.x);
            Func<double, Vector3d> sunAt = t =>
            {
                CelestialBody sun = Planetarium.fetch.Sun;
                Vector3d rs = Vector3d.zero; CelestialBody c = b;
                while (c != null && c != sun && c.orbit != null) { rs += c.orbit.getRelativePositionAtUT(t); c = c.referenceBody; }
                return (-rs).normalized;                                   // od ciała do Słońca (zup)
            };
            double rotRate = b.rotates && b.rotationPeriod > 0 ? 360.0 / b.rotationPeriod : 0;
            double bestScore = double.MaxValue, mid = (minSun + maxSun) / 2;
            bool found = false; string note = why, best = "";
            for (double t = now + 0.3 * P; t < now + 1.3 * P; t += 30)
            {
                Vector3d r = o.getRelativePositionAtUT(t);
                double e = 90 - Vector3d.Angle(r, sunAt(t));
                if (e < minSun || e > maxSun) continue;
                double la = Math.Asin(r.z / r.magnitude) * 180 / Math.PI, a = Math.Atan2(r.y, r.x);
                double lo = 0, eChk = double.NaN;
                // długość: kierunek kąta sprawdzony niezależnie – wysokość Słońca liczona po współrzędnych (jak okno pod lądowanie w dzień)
                foreach (double sg in new[] { sgn, -sgn })
                {
                    lo = ((vessel.longitude + sg * (a - a0) * 180 / Math.PI - rotRate * (t - now) + 540) % 360) - 180;
                    eChk = SunElevationAt(b, la, lo, t);
                    if (Math.Abs(eChk - e) < 3) break;
                }
                if (Math.Abs(eChk - e) >= 3) { if (!note.Contains("niezgodność")) note += "(niezgodność wysokości Słońca " + e.ToString("F0", Inv) + "/" + eChk.ToString("F0", Inv) + "°) "; continue; }
                bool morning = SunElevationAt(b, la, lo, t + 1800) > eChk;       // Słońce wschodzi = rano
                double score = Math.Abs(e - mid) + (morning ? 0 : 30);
                if (score < bestScore)
                {
                    bestScore = score; found = true; elev = e; lat = la; lon = lo;
                    best = (morning ? "(rano)" : "(wieczorem – rano nie wypada na tym okrążeniu)") + ", przelot za " + KSPUtil.PrintTimeCompact(t - now, false);
                }
            }
            why = best + " " + note;
            if (!found) why = "na najbliższym okrążeniu nie ma miejsca ze Słońcem " + minSun.ToString("F0", Inv) + "–" + maxSun.ToString("F0", Inv) + "° (orbita prawie wzdłuż terminatora?) " + why;
            return found;
        }

        // ---- akcje
        bool MoonAction(string key, string val)
        {
            if (key == "noStage" || key == "jettison")
            {
                // 1.76: noStage = regex – odłączacze tych części nie odpalą się w stage'u (osłona LK i górna osłona Bloku D w N1-L3
                // były w jednym stage'u z odrzutem Bloku G i odpadały po odlocie, a mają odpaść dopiero na orbicie Księżyca);
                // jettison = regex – odłączenie tych części teraz + zapłon ich silniczków odrzutu na paliwo stałe
                System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(val.Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int c = 0, kick = 0;
                foreach (Part p in vessel.parts.ToArray())
                {
                    if (p == null || p.partInfo == null || !rx.IsMatch(p.partInfo.name)) continue;
                    List<ModuleDecouplerBase> ds = p.FindModulesImplementing<ModuleDecouplerBase>();
                    if (ds.Count == 0) continue;
                    if (key == "noStage")
                    {
                        foreach (ModuleDecouplerBase d in ds) d.staged = false;
                        // 1.77: silniczki odrzutu tych części są w tym samym stage'u – zapalały się przy odrzucie Bloku G i wypalały
                        // na rakiecie (lot 29.12: 3× „N1 Block D Shroud Top” w T+7173 s). Paliwo stałe wyjęte, wraca przy jettison.
                        foreach (PartResource r in p.Resources) if (r.resourceName == "SolidFuel" && r.amount > 0) { r.amount = 0; r.flowState = false; }
                        c++; continue;
                    }
                    EngineGroups.Decouple(p); c++;
                    foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                        if (e.propellants != null && e.propellants.Exists(pr => pr.name == "SolidFuel"))
                        {
                            // 1.77: zgaszony / wypalony (stage) – zatankowanie i ponowny zapłon dopiero po odłączeniu
                            if (e.EngineIgnited) e.Shutdown();
                            e.flameout = false;
                            foreach (PartResource r in p.Resources) if (r.resourceName == "SolidFuel") { r.flowState = true; r.amount = r.maxAmount; }
                            e.Activate(); kick++;
                        }
                }
                FlightLogger.Event("Program lotu: " + (key == "noStage" ? "bez odrzutu w stage'u" : "odrzut") + " „" + val + "” – " + c + " części" + (kick > 0 ? ", silniczki odrzutu: " + kick : ""));
                if (c == 0) LastMessage += "\n" + key + ": brak części „" + val + "”.";
                return true;
            }
            if (key == "askLanding")
            {
                // 1.77: wybór miejsca lądowania już na starcie (okienko nie wstrzymuje programu; zostaje w zapisie gry)
                CelestialBody lb = FindBody(val.Split(new[] { "//" }, StringSplitOptions.None)[0].Trim());
                if (lb == null) { FlightLogger.Event("Program lotu: askLanding – nie ma ciała „" + val.Trim() + "”"); return true; }
                LandingSites.Ask(lb, vessel, null);
                return true;
            }
            if (key == "needCrew")
            {
                // 1.77: needCrew = regex – w tej części musi siedzieć kosmonauta (N1-L3 etap 2b: przejście LOK → LK spacerem,
                // jak w prawdziwej misji, robisz sam między etapami 2a i 2b). Pusta – program się zatrzymuje z komunikatem.
                System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(val.Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int found = 0, crew = 0;
                foreach (Part p in vessel.parts) if (p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name)) { found++; crew += p.protoModuleCrew.Count; }
                if (crew > 0) { FlightLogger.Event("Program lotu: załoga w „" + val.Trim() + "”: " + crew); return true; }
                string m = found == 0 ? "Nie ma części „" + val.Trim() + "” w tym statku." : "W „" + val.Trim() + "” nie ma kosmonauty – najpierw przejdź do niego (EVA), potem uruchom program jeszcze raz.";
                FlightLogger.Event("Program lotu: " + m);
                ScreenMessages.PostScreenMessage(m, 10f, ScreenMessageStyle.UPPER_CENTER, Color.yellow);
                LastMessage = m;
                blkStopPending = true;
                return true;
            }
            if (key == "minDv")
            {
                // 1.78.4: „minDv = <m/s>” – przed nieodwracalnym krokiem (odrzut nóg LK) sprawdź Δv statku (stock, próżnia).
                // Lot LK 29.12 04:29: po lądowaniu z ~1070 m/s program odrzucił nogi i włączył MechJeba – PVG „Target unreachable”,
                // LK został na Księżycu bez nóg. Za mało – stop z komunikatem, nic nie zostaje odrzucone.
                // „minDv = 1800 ^regex” – Δv liczone bez części pasujących do regex (zostają przy odrzucie, np. nogi LK z resztką paliwa):
                // masa bez nich, paliwo silników tylko z pozostałych części, Isp ważone ciągiem (1.78.5 – lot 29.12 05:10: nogi zabrały 1,3 t).
                string[] mw = val.Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
                double needDv = Num(mw.Length > 0 ? mw[0] : val, 0), have;
                if (mw.Length > 1) have = DvWithout(mw[1].Trim()); else StockDeltaV.TotalVacFrom(0, out have);
                if (have <= 0 || have >= needDv) { FlightLogger.Event("Program lotu: Δv " + have.ToString("F0", Inv) + " m/s (potrzeba " + needDv.ToString("F0", Inv) + ") – OK"); return true; }
                string m = "Za mało Δv na ten etap: statek ma " + have.ToString("F0", Inv) + " m/s, potrzeba ok. " + needDv.ToString("F0", Inv) + " m/s – program zatrzymany, nic nie odrzucam.";
                FlightLogger.Event("Program lotu: " + m);
                ScreenMessages.PostScreenMessage(m, 12f, ScreenMessageStyle.UPPER_CENTER, Color.yellow);
                LastMessage = m;
                blkStopPending = true;
                return true;
            }
            if (key == "hibernate")
            {
                // 1.72.2: rdzeń sondy w hibernacji (LK ma tylko baterie, RC-XS1 bierze 0,03 EC/s) – tylko z załogą na pokładzie
                if (vessel.GetCrewCount() == 0) { FlightLogger.Event("Program lotu: hibernate – brak załogi, rdzeń sondy zostaje włączony (steruje statkiem)"); return true; }
                System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(val.Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int c = 0;
                foreach (Part p in vessel.parts)
                    if (p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name))
                        foreach (ModuleCommand m in p.FindModulesImplementing<ModuleCommand>()) if (m.minimumCrew == 0 && !m.hibernation) { m.hibernation = true; c++; }
                FlightLogger.Event("Program lotu: hibernacja rdzeni sondy „" + val + "” – " + c);
                return true;
            }
            if (key == "warpto" && val.Trim().ToLowerInvariant().StartsWith("soi"))
            {
                // 1.72.2: warpto = soi <s przed> – do zmiany strefy wpływu (np. z Księżyca do Ziemi)
                string[] w = val.Trim().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                double lead = w.Length > 1 ? Num(w[1], 60) : 60;
                Orbit o = vessel.orbit;
                if (o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE || o.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER)
                {
                    double t = o.EndUT - Planetarium.GetUniversalTime();
                    if (t > lead + 5) { ProgWarpTo(o.EndUT - lead); FlightLogger.Event("Program lotu: przyspieszam czas do zmiany strefy wpływu (za " + KSPUtil.PrintTimeCompact(t, false) + ")"); }
                }
                else FlightLogger.Event("Program lotu: warpto soi – tor nie wychodzi ze strefy " + o.referenceBody.bodyName);
                return true;
            }
            if (key == "crewTo")
            {
                // 1.72.4: crewTo = regex – cała załoga przechodzi do pasujących części (np. LEK: z bloku mieszkalnego do kapsuły przed wejściem)
                System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(val.Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                List<Part> dst = vessel.parts.FindAll(p => p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name) && p.CrewCapacity > 0);
                int moved = 0, left = 0;
                foreach (Part src in vessel.parts.ToArray())
                {
                    if (src == null || dst.Contains(src) || src.protoModuleCrew.Count == 0) continue;
                    foreach (ProtoCrewMember c in src.protoModuleCrew.ToArray())
                    {
                        Part to = dst.Find(p => p.protoModuleCrew.Count < p.CrewCapacity);
                        if (to == null) { left++; continue; }
                        src.RemoveCrewmember(c); to.AddCrewmember(c); moved++;
                    }
                }
                if (moved > 0) { vessel.CrewListSetDirty(); Vessel.CrewWasModified(vessel); vessel.SpawnCrew(); GameEvents.onVesselCrewWasModified.Fire(vessel); }
                FlightLogger.Event("Program lotu: załoga do „" + val + "” – przeniesiono " + moved + (left > 0 ? ", bez miejsca " + left : ""));
                if (left > 0) LastMessage += "\ncrewTo: " + left + " kosmonautów nie zmieściło się w „" + val + "”.";
                return true;
            }
            if (key == "actionGroup")
            {
                // 1.72.4: actionGroup = 1…10 – grupa akcji (np. LEK: 5 = silniczki dociskowe po przyziemieniu)
                int g = (int)Num(val, 0);
                KSPActionGroup[] cg = { KSPActionGroup.Custom01, KSPActionGroup.Custom02, KSPActionGroup.Custom03, KSPActionGroup.Custom04, KSPActionGroup.Custom05,
                                        KSPActionGroup.Custom06, KSPActionGroup.Custom07, KSPActionGroup.Custom08, KSPActionGroup.Custom09, KSPActionGroup.Custom10 };
                if (g >= 1 && g <= 10) { vessel.ActionGroups.ToggleGroup(cg[g - 1]); FlightLogger.Event("Program lotu: grupa akcji " + g); }
                else LastMessage += "\nactionGroup: podaj 1–10.";
                return true;
            }
            if (key == "ignite" || key == "chute")
            {
                if (key == "ignite") FlightInputHandler.state.mainThrottle = 0f;
                int c = PartsAct(val.Trim(), key);
                FlightLogger.Event("Program lotu: " + (key == "ignite" ? "zapłon" : "spadochrony") + " „" + val + "” – " + c);
                if (c == 0) LastMessage += "\n" + key + ": brak części „" + val + "”.";
                return true;
            }
            if (key == "switchTo")
            {
                System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(val.Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (vessel.parts.Exists(p => p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name))) { FlightLogger.Event("Program lotu: switchTo „" + val + "” – już na tym statku"); return true; }
                Vessel to = null;
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                {
                    if (v == null || v == vessel || !HasCommand(v)) continue;
                    if (v.parts.Exists(p => p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name))) { to = v; break; }
                }
                if (to == null) { LastMessage += "\nswitchTo: nie ma obok statku z częścią „" + val + "”."; FlightLogger.Event("Program lotu: switchTo „" + val + "” – nie znaleziono"); return true; }
                FlightLogger.Event("Program lotu: przełączam na „" + to.vesselName + "” (" + to.parts.Count + " części), program leci dalej na nim");
                FlightLogger.Follow(to);
                adoptTo = to; adoptUntil = Time.realtimeSinceStartup + 5f;
                try { FlightGlobals.ForceSetActiveVessel(to); } catch (Exception e) { FlightLogger.Event("Przełączenie nieudane: " + e.Message); }
                return true;
            }
            if (key == "rename")
            {
                string old = vessel.vesselName;
                vessel.vesselName = val.Trim();
                GameEvents.onVesselRename.Fire(new GameEvents.HostedFromToAction<Vessel, string>(vessel, old, vessel.vesselName));
                FlightLogger.Event("Program lotu: statek „" + old + "” → „" + vessel.vesselName + "”");
                return true;
            }
            if (key == "undock")
            {
                System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(val.Trim(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int cnt = 0;
                foreach (Part p in vessel.parts.ToArray())
                    if (p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name))
                        foreach (ModuleDockingNode d in p.FindModulesImplementing<ModuleDockingNode>())
                            if (d.otherNode != null || d.vesselInfo != null) { try { d.Undock(); cnt++; } catch (Exception e) { FlightLogger.Event("undock: " + e.Message); } break; }
                FlightLogger.Event("Program lotu: rozłączenie portu „" + val + "” – " + cnt);
                if (cnt == 0) LastMessage += "\nundock: brak połączonego portu „" + val + "”.";
                return true;
            }
            return false;
        }

        double MoonVar(string name)
        {
            switch (name)
            {
                case "agl": return Agl();
                case "athome": return vessel.mainBody == FlightGlobals.GetHomeBody() ? 1 : 0;
                case "atgoal": return goalBody != null && vessel.mainBody == goalBody ? 1 : 0;      // 1.77: przy ciele z askBody
                case "atmoon": return vessel.mainBody.referenceBody == FlightGlobals.GetHomeBody() && vessel.mainBody != FlightGlobals.GetHomeBody() ? 1 : 0;
            }
            return double.NaN;
        }
    }

    static class VesselNodeExt
    {
        public static void RemoveAllManeuverNodesSafe(this Vessel v)
        {
            if (v == null || v.patchedConicSolver == null) return;
            while (v.patchedConicSolver.maneuverNodes.Count > 0) v.patchedConicSolver.maneuverNodes[v.patchedConicSolver.maneuverNodes.Count - 1].RemoveSelf();
        }
    }
}
