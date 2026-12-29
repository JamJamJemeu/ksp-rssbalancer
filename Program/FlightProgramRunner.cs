using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{

    /// <summary>Wykonuje uzbrojony program lotu dla aktywnego statku.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public partial class FlightProgramRunner : MonoBehaviour
    {
        public static FlightProgramRunner Instance;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public FlightPrograms.Program Running;
        public int Current = -1;
        public string LastMessage = "";
        private double holdShownSec = double.NaN;
        private string holdMsg;
        private Vessel vessel;
        public Vessel ProgramVessel { get { return vessel; } }
        private double lastActivation;
        private double qMax;
        private bool holdAttitude;
        private double holdHeading, holdPitch;
        private enum Hold { SurfaceNorth, Orbit, SrfVel, Inertial, Climb, Insert }
        private double climbMax = 35, climbQa = 8000, climbCmd = double.NaN;   // 1.71: „orient = climb” – start rakiety z powietrza
        private Hold holdMode = Hold.SurfaceNorth;
        private Vector3d holdDir = Vector3d.forward;
        private Quaternion holdRot = Quaternion.identity;
        private bool burnOn;
        private bool siteSet;
        private double siteLat, siteLon, siteLead = 3900;
        private double attError = 180;

        // --- podejście i lądowanie (MechJeb Aircraft Autopilot) ---
        private bool approachOn, rwySet, gearDone, landedDone, gearReported = true; private double gearWaitUT;
        private double rwyLatA, rwyLonA, rwyLatB, rwyLonB, rwyAlt;
        private Vector3d thrPos, rwyDir;     // próg pasa (świat, względem ciała) i kierunek lądowania (jednostkowy)
        private double rwyHeading;
        private string approachPhase = "";
        public string LandingVerdict = "";
        public string ApproachInfo { get { return approachOn ? approachPhase : patternOn ? patternPhase : ""; } }
        private List<EngineGroup> groups;
        private SoyuzTemplate.Result id;
        private float nextGroups;

        private void Awake() { Instance = this; GameEvents.onVesselCreate.Add(OnVesselCreated); }

        // 1.71: „za kabiną” – po rozdzieleniu w czasie programu, gdy przy aktywnym statku nie zostało nic, czym da się sterować
        // (ModuleCommand), a nowy statek z tego rozdzielenia je ma, okno przełącza na nowy i program leci dalej na nim.
        // Spiral: po zwolnieniu korzeniem rakiety jest I stopień – odrzut I stopnia (i potem MiG-a od II stopnia) zostawiałby
        // gracza na pustym stopniu, a MiG z MechJebem leciałby sam, aż gra „spakuje” go 2,3 km dalej.
        private readonly List<Vessel> splitNew = new List<Vessel>();
        private Vessel adoptTo; private float adoptUntil;
        private void OnVesselCreated(Vessel v) { if (v != null && Active && vessel != null) splitNew.Add(v); }

        private static bool HasCommand(Vessel v)
        {
            if (v == null) return false;
            foreach (Part p in v.parts) if (p.FindModuleImplementing<ModuleCommand>() != null) return true;
            return false;
        }

        private void FollowCommandPart()
        {
            if (splitNew.Count == 0 || vessel == null) return;
            splitNew.RemoveAll(x => x == null || x == vessel || x.state == Vessel.State.DEAD);
            if (splitNew.Count == 0 || HasCommand(vessel)) { splitNew.Clear(); return; }
            Vessel to = splitNew.Find(x => x.loaded && HasCommand(x));
            splitNew.Clear();
            if (to == null) return;
            FlightLogger.Event("Program lotu: przy „" + vessel.vesselName + "” nie zostało sterowania – przełączam na „" + to.vesselName + "” (" + to.parts.Count + " części), program leci dalej");
            FlightLogger.Follow(to);
            adoptTo = to; adoptUntil = Time.realtimeSinceStartup + 5f;
            try { FlightGlobals.ForceSetActiveVessel(to); } catch (Exception e) { FlightLogger.Event("Przełączenie nieudane: " + e.Message); }
        }
        // ---- duży licznik odległości od lotniska (na górze ekranu, gdy program albo podejście działa)
        private double hudRMax = double.NaN, hudDpsi = double.NaN, hudCos = double.NaN;
        private GUIStyle hudBig, hudSmall, hudShadowBig, hudShadowSmall;
        private static void HudText(Rect r, string t, GUIStyle st, GUIStyle sh, Color c)
        {
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), t, sh);
            st.normal.textColor = c; GUI.Label(r, t, st);
        }
        // włącznik dużego licznika (zakładka Program); zapamiętywany w PluginData/hud.cfg
        private static bool bigHud = true, bigHudLoaded;
        private static string HudFile { get { return Paths.InPluginData("hud.cfg"); } }
        public static bool BigHud
        {
            get
            {
                if (!bigHudLoaded) { bigHudLoaded = true; try { if (File.Exists(HudFile)) bigHud = ConfigNode.Load(HudFile).GetValue("bigHud") != "False"; } catch { } }
                return bigHud;
            }
            set
            {
                bigHud = value; bigHudLoaded = true;
                try { ConfigNode n = new ConfigNode(); n.AddValue("bigHud", value ? "True" : "False"); n.Save(HudFile); } catch { }
            }
        }

        private void OnGUI()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || vessel != FlightGlobals.ActiveVessel) return;
            if (!BigHud || Hud.Hidden) return;                 // 1.71: duży napis (odległość do lotniska…) znika z interfejsem po F2
            if (!Active && !approachOn) return;
            if (hudBig == null)
            {
                hudBig = new GUIStyle(GUI.skin.label) { fontSize = 40, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                hudSmall = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter, wordWrap = true };
                hudShadowBig = new GUIStyle(hudBig); hudShadowBig.normal.textColor = Color.black;
                hudShadowSmall = new GUIStyle(hudSmall); hudShadowSmall.normal.textColor = Color.black;
            }
            if (mph != MPh.None && mph != MPh.Done)
            {
                double tb = !double.IsNaN(mBurnUT) ? mBurnUT - Planetarium.GetUniversalTime() : double.NaN;
                bool burning = mph == MPh.BurnApRaiseAp || mph == MPh.BurnPlane || mph == MPh.BurnRaise || mph == MPh.BurnA || mph == MPh.BurnP || mph == MPh.BurnCombo || mph == MPh.BurnLower;
                string bigM = burning ? "IMPULS" : !double.IsNaN(tb) && tb > 0 ? "IMPULS ZA " + KSPUtil.PrintTimeCompact(tb, false) : "MANEWR";
                string smallM = ManeuverInfo + " · orbita " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + "×" + (vessel.orbit.ApA / 1000).ToString("F0", Inv) + " km, " + vessel.orbit.inclination.ToString("F1", Inv) + "° → cel " +
                                mPe.ToString("F0", Inv) + "×" + mAp.ToString("F0", Inv) + " km, " + mInc.ToString("F1", Inv) + "°";
                // 1.55.1: szerokość ≤ ekranu, opis zawijany w dół (wcześniej długi opis – np. nazwa statku przy odejściu – zawijał się
                // w pole 26 px wyśrodkowane w pionie i wchodził na duży napis / wychodził poza ekran)
                float wm = Math.Min(1100f, Screen.width - 40f), xm = (Screen.width - wm) / 2, ym = Screen.height * 0.11f;
                HudText(new Rect(xm, ym, wm, 50), bigM, hudBig, hudShadowBig, burning ? Color.yellow : Color.white);
                HudText(new Rect(xm, ym + 50, wm, hudSmall.CalcHeight(new GUIContent(smallM), wm) + 4), smallM, hudSmall, hudShadowSmall, Color.white);
                return;
            }
            if (!siteSet) return;
            double brg;
            double km = GreatCircle(vessel.latitude, vessel.longitude, siteLat, siteLon, out brg) * vessel.mainBody.Radius / 1000;
            string big; Color col = Color.white;
            if (approachOn && rwySet && !vessel.Landed)
                big = "DO PROGU " + (RunwayDistance() / 1000).ToString(RunwayDistance() < 100000 ? "F1" : "F0", Inv) + " km";
            else if (vessel.Landed && LandingVerdict.Length > 0)
            { big = LandingVerdict.StartsWith("NA PASIE") ? "NA PASIE" : "POZA PASEM"; col = LandingVerdict.StartsWith("NA PASIE") ? Color.green : Color.red; }
            else big = (SiteName.Length > 0 ? SiteName.ToUpperInvariant() + ": " : "DO LOTNISKA ") + km.ToString(km < 100 ? "F1" : "F0", Inv) + " km";
            string small = "wys. " + (vessel.altitude / 1000).ToString("F1", Inv) + " km · " + vessel.srfSpeed.ToString("F0", Inv) + " m/s";
            bool inEntry = entryGuide && vessel.mainBody.atmosphere && vessel.altitude < vessel.mainBody.atmosphereDepth;
            if (inEntry && !double.IsNaN(hudRMax) && km > 1)
            {
                double ratio = hudCos > 1e-3 ? 1 / hudCos : 99;
                small += " · zasięg do TAEM (M 2,5, 100 km przed) ~" + (hudRMax / 1000).ToString("F0", Inv) + " km (" + (ratio >= 1.1 ? "zapas" : ratio >= 0.95 ? "na styk" : "ZA MAŁO") + ")";
                if (!approachOn) col = ratio >= 1.1 ? Color.green : ratio >= 0.95 ? Color.yellow : Color.red;
                if (!double.IsNaN(hudDpsi)) small += " · lotnisko " + Math.Abs(hudDpsi).ToString("F0", Inv) + "° w " + (hudDpsi >= 0 ? "prawo" : "lewo");
            }
            else if (!double.IsNaN(planUT) && planUT > Planetarium.GetUniversalTime())
                small += " · impuls za " + KSPUtil.PrintTimeCompact(planUT - Planetarium.GetUniversalTime(), false);
            if (StallLevel > 0 && !vessel.Landed) { small += StallLevel == 2 ? " · PRZECIĄGNIĘCIE" : " · blisko przeciągnięcia"; }
            float w = Math.Min(900f, Screen.width - 40f), x = (Screen.width - w) / 2, y = Screen.height * 0.11f;
            HudText(new Rect(x, y, w, 50), big, hudBig, hudShadowBig, col);
            HudText(new Rect(x, y + 50, w, hudSmall.CalcHeight(new GUIContent(small), w) + 4), small, hudSmall, hudShadowSmall, Color.white);
        }

        private void OnDestroy() { GameEvents.onVesselCreate.Remove(OnVesselCreated); if (Instance == this) Instance = null; EndSeparation(); InputLockManager.RemoveControlLock(RelLockId); ReleaseAttitude(); if (steerVessel != null) steerVessel.OnFlyByWire -= SteerFbw; RollDampRelease(); }

        public bool Active { get { return Running != null && Current >= 0 && Current < Running.steps.Count; } }

        public void Begin(FlightPrograms.Program p) { Begin(p, false); }

        /// <param name="resume">1.77: wznowienie w połowie lotu – bez sprawdzania „requires” (N1 na orbicie nie ma już NK-15
        /// Bloku A, więc wznowienie z quicksave'a 28.12 po cichu odmawiało startu programu).</param>
        public void Begin(FlightPrograms.Program p, bool resume)
        {
            Stop();
            TakeoffDone = false;   // 1.71.2: flaga „start zakończony” poprzedniego programu nie przechodzi na nowy
            vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || p == null || p.steps.Count == 0) { LastMessage = "Brak statku albo pusty program."; return; }
            if (!resume)
            {
                List<string> miss = FlightPrograms.MissingParts(p, vessel);
                if (miss.Count > 0)
                {
                    LastMessage = "Program „" + p.name + "” nie pasuje do tego statku – brak części: " + string.Join(", ", miss.ToArray());
                    FlightLogger.Event("Program lotu: " + LastMessage);
                    return;
                }
            }
            foreach (FlightPrograms.Step s in p.steps) s.activatedAt = -1;
            Running = p;
            Current = 0;
            burnOn = false;
            {
                string sch = p.node != null ? p.node.GetValue("scheme") : null;
                s1k1 = sch != null && sch.Split(new[] { "//" }, StringSplitOptions.None)[0].Trim().ToUpperInvariant() == "1K1";
                if (p.node != null)
                {
                    s1k1Course = Num(p.node.GetValue("landingCourse"), 246.6);
                    s1k1CreD = Num(p.node.GetValue("creDistance"), 24) * 1000;
                    s1k1CreR = Num(p.node.GetValue("creRadius"), 25) * 1000;
                    s1k1TaemOff = Num(p.node.GetValue("creTaemOffset"), 100) * 1000;
                    s1k1Aim = Num(p.node.GetValue("creAim"), 20) * 1000;
                    string cs = p.node.GetValue("creSide");
                    s1k1CreSide = cs != null && cs.Trim().ToLowerInvariant().StartsWith("l") ? -1 : 1;
                }
                creOn = creDone = creFrozen = false;
                if (s1k1) FlightLogger.Event("Program lotu: schemat podejścia jak 1K1 – kurs lądowania " + s1k1Course.ToString("F1", Inv) + "°, ЦРЭ " + (s1k1CreR / 1000).ToString("F0", Inv) + " km w odl. " + (s1k1CreD / 1000).ToString("F0", Inv) + " km, styczna " + (s1k1CreSide > 0 ? "prawa" : "lewa"));
            }
            {
                bool vf; string vn = p.node != null ? p.node.GetValue("vehicle") : null;
                // 1.67: „vehicle = wybrany” – samolot wybrany w oknie АП-105 albo rozpoznany (po nazwie/częściach), inaczej szacunek
                if (vn != null && vn.Split(new[] { "//" }, StringSplitOptions.None)[0].Trim().ToLowerInvariant() == "wybrany")
                {
                    VehicleProfile.CheckReload();
                    VehicleProfile.Current = VehicleProfile.ForVessel(vessel); vf = true;
                    FlightLogger.Event("Program lotu: samolot „" + VehicleProfile.Current.name + "”" + (VehicleProfile.Current.file.Length > 0 ? " (" + VehicleProfile.Current.file + ")" : "") +
                                       (VehicleProfile.Current.estimateInfo.Length > 0 ? " – " + VehicleProfile.Current.estimateInfo : ""));
                }
                else { VehicleProfile.Current = VehicleProfile.Find(vn, out vf); if (VehicleProfile.Current.baseEstimate) VehicleProfile.Current = VehicleProfile.Resolve(VehicleProfile.Current, vessel); }
                if (!vf) { LastMessage = "Brak profilu statku „" + vn.Trim() + "” w PluginData/Vehicles – używam Burana."; FlightLogger.Event("Program lotu: " + LastMessage); }
                else if (!string.IsNullOrEmpty(vn)) FlightLogger.Event("Program lotu: profil statku „" + VehicleProfile.Current.name + "” (" + VehicleProfile.Current.file + ")");
            }
            siteSet = false;
            string site = p.node != null ? p.node.GetValue("site") : null;
            string rwyCfg = p.node != null ? p.node.GetValue("runway") : null;
            bool chosen = (site != null && site.Trim().ToLowerInvariant() == "wybrane") || (rwyCfg != null && rwyCfg.Trim().ToLowerInvariant() == "wybrane");
            if (chosen)
            {
                if (Airports.List.Count == 0) Airports.Refresh();
                Airports.Airport ap = Airports.Selected;
                if (ap == null) { Running = null; LastMessage = "Nie wybrano lotniska (zakładka Program → Lotnisko docelowe)."; return; }
                site = ap.Lat.ToString("F5", CultureInfo.InvariantCulture) + " " + ap.Lon.ToString("F5", CultureInfo.InvariantCulture);
                rwyCfg = ap.latA.ToString("F5", CultureInfo.InvariantCulture) + " " + ap.lonA.ToString("F5", CultureInfo.InvariantCulture) + " " +
                         ap.latB.ToString("F5", CultureInfo.InvariantCulture) + " " + ap.lonB.ToString("F5", CultureInfo.InvariantCulture) + " " + ap.alt.ToString("F1", CultureInfo.InvariantCulture);
                SiteName = ap.name;
            }
            else SiteName = "";
            if (site != null)
            {
                string[] ll = site.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (ll.Length >= 2) { siteLat = Num(ll[0], 0); siteLon = Num(ll[1], 0); siteSet = true; }
            }
            siteLead = p.node != null ? Num(p.node.GetValue("siteLead"), 3900) : 3900;
            planAngle = p.node != null ? Num(p.node.GetValue("deorbitAngle"), 185) : 185;
            planMaxXr = p.node != null ? Num(p.node.GetValue("maxCrossRange"), 1000) : 1000;
            planMaxXrLeft = p.node != null ? Num(p.node.GetValue("maxCrossRangeLeft"), planMaxXr) : planMaxXr;
            planMinEntryMet = p.node != null ? Num(p.node.GetValue("minEntryMET"), 0) : 0;
            entryRangeKm = p.node != null ? Num(p.node.GetValue("entryRange"), 0) : 0;
            deorbitPeriKm = p.node != null ? Num(p.node.GetValue("deorbitPeri"), 30) : 30;
            entryAltKm = p.node != null ? Num(p.node.GetValue("entryAlt"), 120) : 120;
            if (p.node != null && p.node.HasValue("daylight")) RequireDaylight = p.node.GetValue("daylight").Trim().ToLowerInvariant() == "true";
            if (FlightPrograms.DaylightMission && siteSet) RequireDaylight = true;      // start był w oknie pod lądowanie w dzień
            launchHoldUT = double.NaN;
            planUT = double.NaN; nextPlan = 0; PlanInfo = "";
            approachOn = false; rwySet = false;
            string rwy = rwyCfg;
            if (rwy != null)
            {
                string[] r = rwy.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (r.Length >= 5) { rwyLatA = Num(r[0], 0); rwyLonA = Num(r[1], 0); rwyLatB = Num(r[2], 0); rwyLonB = Num(r[3], 0); rwyAlt = Num(r[4], 0); rwySet = true; }
            }
            qMax = 0;
            lastActivation = Planetarium.GetUniversalTime();
            RefreshGroups();
            LastMessage = "Program „" + p.name + "” uzbrojony.";
            FlightLogger.StartFor(vessel);
            FlightLogger.Event("Program lotu: start „" + p.name + "”");
            Debug.Log("[RSSBalancer] Program lotu: start " + p.name);
            ConfigNode shipNode = FlightPrograms.SavedShipNode(vessel != null ? vessel.vesselName : null);
            RocketTemplates.RocketDef tdef = RocketTemplates.ByName(shipNode != null ? shipNode.GetValue("template") : null);
            string tunInfo = Tun.Load(p.node, shipNode, tdef != null ? tdef.node : null, VehicleProfile.Current != null ? VehicleProfile.Current.node : null);
            if (tunInfo.Length > 0) FlightLogger.Event(tunInfo);
            LoadRendezvousSettings(p.node);
            rdv = RDV.None; rdvTarget = null; rdvB3Orbit = RdvB3Orbit1; rdvEngineAt = double.NaN; blk = null; blkB1UT = double.NaN; blkDocking = false; blkStopPending = false; rdvB3Plan = double.NaN; RendezvousInfo = ""; sepPayloadUT = double.NaN;
            RdvPlan = null;
            rdvProfile = "";
            rdvWindowOnly = p.node != null && (p.node.GetValue("windowOnly") ?? "").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim() == "1";
            if (rdvWindowOnly && vessel.situation != Vessel.Situations.PRELAUNCH && vessel.situation != Vessel.Situations.LANDED)
            { LastMessage = "Tylko warp do okna działa na wyrzutni."; FlightLogger.Event("Tylko warp: statek nie stoi na wyrzutni"); Running = null; Current = -1; return; }
            if (rdvWindowOnly && vessel.situation == Vessel.Situations.LANDED && p.node.HasValue("rendezvousTarget"))
                AskRendezvousWindow(p.node.GetValue("rendezvousTarget"));
            else
            if (vessel.situation == Vessel.Situations.PRELAUNCH && p.node != null && p.node.HasValue("launchWindow"))
                AskLaunchWindow(p, p.node.GetValue("launchWindow"));
            else if (vessel.situation == Vessel.Situations.PRELAUNCH && p.node != null && p.node.HasValue("rendezvousTarget"))
                AskRendezvousWindow(p.node.GetValue("rendezvousTarget"));
            else if (vessel.situation == Vessel.Situations.PRELAUNCH && p.node != null && p.node.HasValue("moonWindow"))
                AskMoonWindow(p.node);       // 1.72.1: okno startowe na Księżyc (FlightProgramRunner.Moon.cs)
        }

        private double burnOnSince = double.NaN, burnNoThrustSince = double.NaN;

        /// <summary>1.71.3: impuls („burn = on”) bez ciągu przy pełnym gazie przez 3 s = koniec paliwa (MiG-105 27.12 14:47: monopropelent
        /// skończył się w połowie hamowania, perygeum 126 zamiast 60 km – program wisiał w kroku impulsu i blokował warp).
        /// Wyłącza impuls, gaz, RCS i orientację, zatrzymuje program i mówi, co zostało.</summary>
        private void BurnFuelWatch()
        {
            double now = Planetarium.GetUniversalTime();
            if (double.IsNaN(burnOnSince)) burnOnSince = now;
            bool full = FlightInputHandler.state.mainThrottle > 0.9f;
            if (!full || now - burnOnSince < 3 || EngineThrustKN() > 0.01) { burnNoThrustSince = double.NaN; return; }
            if (double.IsNaN(burnNoThrustSince)) { burnNoThrustSince = now; return; }
            if (now - burnNoThrustSince < 3) return;
            Orbit o = vessel.orbit;
            string msg = "IMPULS PRZERWANY – silnik bez ciągu przy pełnym gazie (koniec paliwa?). Orbita " + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km";
            burnOn = false; burnOnSince = double.NaN; burnNoThrustSince = double.NaN; FlightInputHandler.state.mainThrottle = 0f;
            vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, false);
            ScreenMessages.PostScreenMessage(msg + "\nProgram zatrzymany, RCS wyłączone", 15f, ScreenMessageStyle.UPPER_CENTER, Color.red);
            FlightLogger.Event(msg + " – impuls, RCS i program wyłączone (" + FuelSummary() + ")");
            Stop();
        }

        private string FuelSummary()
        {
            var tot = new Dictionary<string, double>();
            foreach (Part p in vessel.parts) foreach (PartResource r in p.Resources) { double a; tot.TryGetValue(r.resourceName, out a); tot[r.resourceName] = a + r.amount; }
            var sb = new System.Text.StringBuilder();
            foreach (var kv in tot) if (kv.Key == "MonoPropellant" || kv.Key == "LiquidFuel" || kv.Key == "Oxidizer" || kv.Key == "LqdHydrogen") sb.Append((sb.Length > 0 ? ", " : "") + kv.Key + " " + kv.Value.ToString("F1", Inv));
            return sb.Length > 0 ? sb.ToString() : "brak paliwa";
        }

        private bool AscentEnabledSafe() { try { return vessel != null && AscentEnabled(); } catch { return false; } }

        private static string StopCaller()
        {
            try
            {
                var st = new System.Diagnostics.StackTrace(2, false);
                for (int i = 0; i < st.FrameCount && i < 3; i++) { var m = st.GetFrame(i).GetMethod(); if (m != null) return m.DeclaringType.Name + "." + m.Name; }
            }
            catch { }
            return "?";
        }

        public void Stop()
        {
            if (Running != null) FlightLogger.Event("Program lotu: zatrzymany („" + Running.name + "”) – wywołał: " + StopCaller());
            // 1.71.3: autopilot startu MechJeba też wyłączony (lot 27.12 04:24: po „Zatrzymaj” PVG dalej sterował i trzymał gaz 0,
            // a MechJeb przy włączonym autopilocie wyłącza SAS – nie dało się włączyć SAS)
            if (aoPhase == AO.Ascent || aoPhase == AO.Finish)
            {
                if (AscentEnabledSafe()) try { MechJebAscent(false); FlightLogger.Event("Program lotu: autopilot startu MechJeba wyłączony"); } catch { }
                aoPhase = AO.None;
            }
            RestoreAscentTarget("program zatrzymany");
            ReleaseAttitude();
            StopPattern();
            StopApproach();
            steerHdg = double.NaN;
            if (burnOn) { burnOn = false; FlightInputHandler.state.mainThrottle = 0f; }
            if (mph != MPh.None && mph != MPh.Done) FlightInputHandler.state.mainThrottle = 0f;
            mph = MPh.None; mUrgent = false; aoFinishAfterSep = false; aoPendingVal = null;
            StopRendezvous();
            RcsCoastGuard(false);    // 1.60.1: RCS wyłączony na czas czekania wraca po zatrzymaniu programu
            StopBlocks();
            StopMoon();
            EndSeparation();
            ReleaseBlock(false, null);
            Running = null;
            Current = -1;
        }

        public void Skip()
        {
            if (!Active) return;
            Running.steps[Current].activatedAt = -2;
            Current++;
            lastActivation = Planetarium.GetUniversalTime();
            if (!Active) Finish();
        }

        private void Finish()
        {
            FlightLogger.Event("Program lotu: koniec „" + Running.name + "”");
            LastMessage = "Program „" + Running.name + "” zakończony.";
            Running = null;
            Current = -1;
        }

        private void RefreshGroups()
        {
            if (vessel == null) return;
            try
            {
                groups = EngineGroups.Build(vessel.parts, null);
                id = SoyuzTemplate.Identify(groups);
            }
            catch { groups = null; id = null; }
        }



        private void FixedUpdate()
        {
            PhysWarpUpdate();
            // 1.71.2: blokada stage'owania tylko w trakcie rozpędzania na nosicielu, który jest aktywny
            if (relBlocked && (!patternOn || !patRelease || vessel == null || vessel != FlightGlobals.ActiveVessel || !double.IsNaN(relSepUT))) ReleaseBlock(false, null);
            if (patternOn && vessel != null && vessel == FlightGlobals.ActiveVessel) Pattern();
            if (approachOn && vessel != null && vessel == FlightGlobals.ActiveVessel && !Active) Approach();
            AbortTick();                     // 1.77: przerwanie lądowania – także bez programu
            RollDampTick();                  // 1.78.3: wygaszanie obrotu wokół osi przy lądowaniu MechJebem
            if (!Active) { splitNew.Clear(); return; }
            if (vessel != null && vessel == FlightGlobals.ActiveVessel) FollowCommandPart();
            if (adoptTo != null && FlightGlobals.ActiveVessel == adoptTo) { vessel = adoptTo; adoptTo = null; FlightLogger.Event("Program lotu: dalej na „" + vessel.vesselName + "”"); }
            else if (adoptTo != null && Time.realtimeSinceStartup < adoptUntil && vessel != null && vessel == FlightGlobals.ActiveVessel) return;   // czekam na przełączenie
            else adoptTo = null;
            if (vessel == null || vessel != FlightGlobals.ActiveVessel)
            {
                if (!RendezvousAdopt(FlightGlobals.ActiveVessel)) { LastMessage = "Zmieniono statek – program zatrzymany."; Stop(); return; }
            }

            qMax = Math.Max(qMax, vessel.dynamicPressurekPa);
            // Grupy silników rozpoznajemy RAZ przy starcie programu (na wyrzutni) – po odrzucie bloków
            // ponowne rozpoznanie widzi już tylko rdzeń i nie umie go nazwać „rdzeniem”.
            if ((id == null || !id.ok) && vessel.situation == Vessel.Situations.PRELAUNCH && Time.realtimeSinceStartup > nextGroups)
            { nextGroups = Time.realtimeSinceStartup + 2f; RefreshGroups(); }
            if (holdAttitude) HoldAttitude();
            if (!approachOn && vessel.mainBody.atmosphere && vessel.altitude < vessel.mainBody.atmosphereDepth) { double e1, v1, a1; StallLevel = StallCheck(out e1, out v1, out a1); }
            if (approachOn) Approach();
            AutoOrbitPendingTick();
            if (aoPhase == AO.Ascent || aoPhase == AO.Finish) AutoOrbitTick();
            if (aoHeldTarget != null && aoPhase != AO.Ascent && aoPhase != AO.Finish) RestoreAscentTarget(aoPhase == AO.Done ? "na orbicie" : "koniec wznoszenia");
            if (mph != MPh.None && mph != MPh.Done) Maneuver();
            SeparatePayloadTick();
            RendezvousTick();
            BlocksTick();
            WarpNeighbourGuard();
            if (burnOn) FlightInputHandler.state.mainThrottle = holdAttitude && attError < Tun.D("burn.alignedTol") ? 1f : 0f;
            if (burnOn) BurnFuelWatch(); else burnNoThrustSince = double.NaN;
            // Bezpieczne zatrzymanie warpa przed impulsem. Do 1.30 było tu natychmiastowe SetRate(0) przy „tin < 20 + 3·krok”
            // – przy warpie ×100 000 to wypadało godziny przed impulsem, a nagłe zrzucenie warpa z takiej prędkości
            // (powtarzane, bo warp znów ruszał) psuło orbitę: lot 22:11 155×155 → 173×136 km, lot 23:14 251×263 → 484×42 km.
            // Teraz: przy dużym warpie oddajemy hamowanie stockowemu WarpTo (zwalnia stopniowo), a natychmiast stop dopiero < 20 s.
            WarpEventGuard();
            LogPlanInfo();

            // okno startowe: czekamy (warp) do chwili startu, kroki programu stoją
            if (!double.IsNaN(launchHoldUT))
            {
                double nowL = Planetarium.GetUniversalTime();
                if (nowL < launchHoldUT)
                {
                    // napis odświeżany raz na sekundę zamiast budowania tekstu w każdej klatce fizyki
                    double sec = double.IsPositiveInfinity(launchHoldUT) ? -1 : Math.Floor(launchHoldUT - nowL);
                    if (sec != holdShownSec || !ReferenceEquals(LastMessage, holdMsg))
                    {
                        holdShownSec = sec;
                        holdMsg = sec < 0 ? "Okno startowe: czekam na odpowiedź." :
                                  rdvWindowOnly ? "Tylko warp: zatrzymanie za " + KSPUtil.PrintTimeCompact(launchHoldUT - nowL, false) + (RdvPlan != null ? ", okno za " + KSPUtil.PrintTimeCompact(RdvPlan.L - nowL, false) : "") + "." :
                                  "Okno startowe: start za " + KSPUtil.PrintTimeCompact(launchHoldUT - nowL, false) + ".";
                    }
                    LastMessage = holdMsg;
                    return;
                }
                if (rdvWindowOnly)
                {
                    if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
                    string left = RdvPlan != null ? KSPUtil.PrintTimeCompact(Math.Max(0, RdvPlan.L - nowL), false) : "?";
                    FlightLogger.Event("Tylko warp: jesteśmy przed oknem – start za " + left + "; program zakończony");
                    launchHoldUT = double.NaN;
                    Stop();
                    LastMessage = "Okno startowe za " + left + ". Teraz włącz program lotu (np. „Spotkanie na orbicie”) – znajdzie to samo okno.";
                    return;
                }
                FlightLogger.Event("Okno startowe – start");
                launchHoldUT = double.NaN;
                lastActivation = nowL;
            }

            // kilka kroków może się wykonać w jednej klatce (np. „always”)
            for (int guard = 0; guard < 8 && Active; guard++)
            {
                FlightPrograms.Step s = Running.steps[Current];
                if (Planetarium.GetUniversalTime() - lastActivation < s.delay) return;
                if (!Condition(s.when)) return;
                Execute(s);
                s.activatedAt = vessel.missionTime;
                lastActivation = Planetarium.GetUniversalTime();
                Current++;
                if (pendingProgram != null)
                {
                    // „program = nazwa” – przejście do kolejnego programu (np. po wynoszeniu od razu powrót)
                    string pn = pendingProgram; pendingProgram = null;
                    FlightPrograms.Program np = FlightPrograms.Programs.Find(x => x.name == pn);
                    if (np == null) { LastMessage += "\nBrak programu „" + pn + "”."; FlightLogger.Event("Program lotu: brak programu „" + pn + "”"); return; }
                    Finish();
                    Begin(np);
                    return;
                }
            }
            if (!Active) Finish();
        }
    }
}
