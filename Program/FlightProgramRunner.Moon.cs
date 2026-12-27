using System;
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
        double mjExecSince = double.NaN, mjStageNextUT = double.NaN, mjDropAgl = double.NaN, mjDropUT = double.NaN, mjTouch = 1.5;
        bool mjLandAny; double mjLandLat, mjLandLon;
        CelestialBody mjBody;
        string[] mjArgs = new string[0];

        static CelestialBody FindBody(string n)
        {
            if (string.IsNullOrEmpty(n)) return null;
            string s = n.Trim().ToLowerInvariant();
            CelestialBody home = FlightGlobals.GetHomeBody();
            if (s == "earth" || s == "ziemia" || s == "home" || s == "kerbin") return home;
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
                mjStageLimit = (int)StepNum(n, "stageLimit", -1); mjStageNextUT = double.NaN;
                mjBody = null;
                if (kind == "transfer" || kind == "correction" || kind == "circularize")
                {
                    mjBody = FindBody(mjArgs.Length > 1 ? mjArgs[1] : "moon");
                    if (mjBody == null) { BlkFail("mjNode: nie ma ciała „" + (mjArgs.Length > 1 ? mjArgs[1] : "") + "”"); return true; }
                    if (kind != "circularize") FlightGlobals.fetch.SetVesselTarget(mjBody, true);
                }
                else if (kind == "moonreturn") { if (vessel.mainBody.referenceBody == null || vessel.mainBody == Planetarium.fetch.Sun) { BlkFail("mjNode = moonreturn: statek nie jest przy księżycu"); return true; } }
                else { BlkFail("mjNode: nieznany manewr „" + kind + "” (transfer, correction, circularize, moonreturn)"); return true; }
                RdvLog(blk.name + ": przygotowanie");
                return true;
            }
            if (k == "mjland")
            {
                string[] w = val.Trim().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                BlkStart("mjland", "lądowanie MechJeb (" + val.Trim() + ")");
                mjLandAny = w.Length < 2;
                if (!mjLandAny)
                {
                    mjLandLat = Num(w[0], double.NaN); mjLandLon = Num(w[1], double.NaN);
                    if (double.IsNaN(mjLandLat) || double.IsNaN(mjLandLon)) { BlkFail("mjLand: podaj „any” albo szerokość i długość"); return true; }
                }
                mjDropAgl = StepNum(n, "dropAgl", double.NaN); mjDropUT = double.NaN;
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
                string kind = mjArgs[0].ToLowerInvariant();
                Assembly asm = core.GetType().Assembly;
                object target = MjGet(core, "Target");
                List<KeyValuePair<Vector3d, double>> nodes = new List<KeyValuePair<Vector3d, double>>();
                string err;
                try
                {
                    if (kind == "circularize")
                    {
                        Orbit p = vessel.orbit;
                        while (p != null && p.referenceBody != mjBody) p = p.nextPatch;
                        if (p == null) { BlkFail("mjNode = circularize: tor nie dochodzi do " + mjBody.bodyName + " (najpierw transfer / correction)"); return; }
                        double u0 = Math.Max(now, p.StartUT) + 1;
                        double obt = p.getObtAtUT(u0);
                        double tPe = p.eccentricity >= 1 ? u0 - obt : u0 + (obt <= 0 ? -obt : p.period - obt);
                        if (tPe < now + 30) { BlkFail("mjNode = circularize: perycentrum za mniej niż 30 s"); return; }
                        Type omc = asm.GetType("MuMech.OrbitalManeuverCalculator");
                        Vector3d dv = (Vector3d)omc.GetMethod("DeltaVToCircularize", new[] { typeof(Orbit), typeof(double) }).Invoke(null, new object[] { p, tPe });
                        nodes.Add(new KeyValuePair<Vector3d, double>(dv, tPe));
                        RdvLog(blk.name + ": perycentrum " + ((p.PeR - mjBody.Radius) / 1000).ToString("F0", Inv) + " km za " + KSPUtil.PrintTimeCompact(tPe - now, false) + ", Δv " + dv.magnitude.ToString("F0", Inv) + " m/s");
                    }
                    else
                    {
                        string tn = kind == "transfer" ? "MuMech.OperationGeneric" : kind == "correction" ? "MuMech.OperationCourseCorrection" : "MuMech.OperationMoonReturn";
                        object op = Activator.CreateInstance(asm.GetType(tn));
                        if (kind == "transfer")
                        {
                            MechJebPresets.SetMember(op, "Capture", "False", out err); MechJebPresets.SetMember(op, "PlanCapture", "False", out err);
                            MechJebPresets.SetMember(op, "Rendezvous", "False", out err); MechJebPresets.SetMember(op, "Coplanar", "False", out err);
                        }
                        else if (kind == "correction")
                        {
                            double km = mjArgs.Length > 2 ? Num(mjArgs[2], 100) : 100;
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
                vessel.RemoveAllManeuverNodesSafe();
                MethodInfo place = core.GetType().Assembly.GetType("MuMech.VesselExtensions").GetMethod("PlaceManeuverNode", BindingFlags.Public | BindingFlags.Static);
                double dvSum = 0;
                foreach (var nd in nodes) { place.Invoke(null, new object[] { vessel, vessel.orbit, nd.Key, nd.Value }); dvSum += nd.Key.magnitude; }
                mjExec = Module(core, "MechJebModuleNodeExecutor");
                if (mjExec == null) { BlkFail("brak modułu Node Executor MechJeba"); return; }
                MechJebPresets.SetMember(mjExec, "Autowarp", "True", out err);
                ReleaseAttitude(); holdAttitude = false;
                vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                MjCall(mjExec, nodes.Count > 1 ? "ExecuteAllNodes" : "ExecuteOneNode", this);
                blk.st = 1; blk.ut = nodes[0].Value; mjExecSince = now;
                RdvLog(blk.name + ": węzeł za " + KSPUtil.PrintTimeCompact(Math.Max(0, nodes[0].Value - now), false) + ", Δv " + dvSum.ToString("F0", Inv) + " m/s – wykonuje MechJeb (z przyspieszaniem czasu)");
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
            BlkDone(blk.name + " – gotowe: " + info);
        }

        void MjLandTick(double now)
        {
            object core = MjMaster();
            if (core == null) { BlkFail("brak MechJeba na statku"); return; }
            if (blk.st == 0)
            {
                if (now < blk.t0 + 1.0) return;
                mjLandMod = Module(core, "MechJebModuleLandingAutopilot");
                if (mjLandMod == null) { BlkFail("brak modułu Landing MechJeba"); return; }
                string err;
                MechJebPresets.SetMember(mjLandMod, "TouchdownSpeed", mjTouch.ToString("F1", Inv), out err);
                MechJebPresets.SetMember(mjLandMod, "DeployGears", "True", out err);
                MechJebPresets.SetMember(mjLandMod, "RCSAdjustment", "True", out err);
                ReleaseAttitude(); holdAttitude = false;
                vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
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
            // odrzut: poniżej dropAgl, gdy stopień wyhamował do dropSpeed – albo najpóźniej na dropMinAgl (LK z RD-858 hamuje ~4 m/s²)
            if (!double.IsNaN(mjDropAgl) && !vessel.Landed && (agl < mjDropAgl && vessel.srfSpeed < mjDropSpeed || agl < mjDropMinAgl || !double.IsNaN(mjDropUT)))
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
        int PartsAct(string regex, string what)
        {
            System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int cnt = 0;
            foreach (Part p in vessel.parts.ToArray())
            {
                if (p == null || p.partInfo == null || !rx.IsMatch(p.partInfo.name)) continue;
                if (what == "decouple" && (p.FindModuleImplementing<ModuleDecouple>() != null || p.FindModuleImplementing<ModuleAnchoredDecoupler>() != null)) { EngineGroups.Decouple(p); cnt++; }
                if (what == "ignite") foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>()) if (!e.EngineIgnited) { e.Activate(); cnt++; }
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
            L = double.NaN;
            double step = 120, t0 = now + 600, f0 = f(t0);
            for (double t1 = t0 + step; t1 < now + 2 * 86400; t1 += step)
            {
                double f1 = f(t1);
                if (Math.Sign(f1) == Math.Sign(f0)) { t0 = t1; f0 = f1; continue; }
                double lo = t0, hi = t1, flo = f0;
                for (int k = 0; k < 30; k++) { double m = (lo + hi) / 2, fm = f(m); if (Math.Sign(fm) == Math.Sign(flo)) { lo = m; flo = fm; } else hi = m; }
                L = (lo + hi) / 2;
                return true;
            }
            return false;
        }

        void AskMoonWindow(ConfigNode pn)
        {
            CelestialBody b = vessel.mainBody, moon = FindBody(pn.GetValue("moonWindow").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim());
            if (moon == null || moon.orbit == null || moon.referenceBody != b) { FlightLogger.Event("Okno na Księżyc: nie ma takiego księżyca – start bez okna"); return; }
            double inc = Num(pn.GetValue("moonWindowInc"), 51.6), park = Num(pn.GetValue("moonWindowPark"), 220), coast = Num(pn.GetValue("moonCoast"), 3600);
            double L, tTr;
            double now = Planetarium.GetUniversalTime();
            if (!FindMoonWindow(b, moon, inc, park, coast, out L, out tTr))
            {
                FlightLogger.Event("Okno na Księżyc: nie znaleziono w 2 dobach – start bez okna");
                PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), "RSSBalancerMoonWindow", "Okno na Księżyc",
                    "Nie znalazłem okna startowego w 2 dobach. Start teraz – odlot może wymagać dużej zmiany płaszczyzny.", "OK", false, HighLogic.UISkin);
                return;
            }
            double offNow = Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(ParkNormalAt(b, vessel.latitude, vessel.longitude, inc, now), MoonDirAt(b, moon, now + coast + tTr))))) * 180 / Math.PI;
            string msg = "Okno startowe na " + moon.bodyName + ": start za " + KSPUtil.PrintTimeCompact(L - now, false) +
                         " – wtedy orbita " + park.ToString("F0", Inv) + " km / " + inc.ToString("F1", Inv) + "° będzie w płaszczyźnie Księżyca w chwili przylotu (przelot ok. " +
                         (tTr / 86400).ToString("F1", Inv) + " doby).\nStart teraz: Księżyc " + Math.Abs(offNow).ToString("F0", Inv) + "° od płaszczyzny orbity – odlot byłby dużo droższy.\n\nPrzyspieszyć czas do okna?";
            FlightLogger.Event("Okno na Księżyc: start za " + KSPUtil.PrintTimeCompact(L - now, false) + ", przelot " + (tTr / 3600).ToString("F0", Inv) + " h, teraz " + offNow.ToString("F1", Inv) + "° od płaszczyzny (skrętność " + moonHand + ")");
            launchHoldUT = double.PositiveInfinity;
            double Lc = L;
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerMoonWindow", msg, "Okno na Księżyc", HighLogic.UISkin,
                    new DialogGUIButton("Tak – przyspiesz do okna", () =>
                    {
                        launchHoldUT = Lc;
                        FlightLogger.Event("Okno na Księżyc: wybrano – czekam do startu");
                        if (Lc - Planetarium.GetUniversalTime() > 60) ProgWarpTo(Lc - 15);
                    }),
                    new DialogGUIButton("Nie – start teraz", () =>
                    {
                        launchHoldUT = double.NaN;
                        lastActivation = Planetarium.GetUniversalTime();
                        FlightLogger.Event("Okno na Księżyc: pominięte – start teraz");
                    })),
                false, HighLogic.UISkin);
        }

        // ---- akcje
        bool MoonAction(string key, string val)
        {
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
