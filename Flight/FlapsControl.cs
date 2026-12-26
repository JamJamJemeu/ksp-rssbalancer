using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ModuleWheels;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.68: klapy i hamowanie śmigłami dla АП-105 – ogólnie, liczby z profilu samolotu (węzły FLAPS i REVERSE).
    /// Klapa = ModuleControlSurface z ignorePitch, ignoreYaw i ignoreRoll (lotki w tej samej części się nie liczą).
    /// Sterowanie przez deploy/deployAngle (deployInvert i mirrorDeploy zostają grze), stan czytany z modułów –
    /// klawisz gracza (grupa akcji) jest wykrywany i wyłącza AUTO. Zmiana kąta płynna (rate °/s).
    /// Bez węzła FLAPS w profilu: tylko ręczne przyciski (gdy samolot ma klapy), żadnej korekty wyważenia, AUTO nieaktywne.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class FlapsControl : MonoBehaviour
    {
        public static FlapsControl Instance { get; private set; }
        public enum Mode { Off, Hold, Auto }
        public enum Rev { Idle, Engage, Active, Release }
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly FieldInfo DeflF = typeof(ModuleControlSurface).GetField("deflection", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FlapsCfg ManualCfg = new FlapsCfg();

        private Vessel vessel, fbwVessel;
        private int partCount;
        private readonly List<ModuleControlSurface> flaps = new List<ModuleControlSurface>(), elevs = new List<ModuleControlSurface>();
        private readonly List<float> restore = new List<float>(), lastAngle = new List<float>();
        private readonly List<bool> lastDeploy = new List<bool>();
        private readonly List<ModuleAnimateGeneric> revs = new List<ModuleAnimateGeneric>();
        private readonly List<ModuleWheelBase> wheels = new List<ModuleWheelBase>();
        private VehicleProfile prof;
        private FlapsCfg cfg;                  // z profilu (null = bez FLAPS)
        private ReverseCfg rcfg;
        private FlapsLogic logic;
        private float nextProf;

        private Mode mode = Mode.Off;
        private bool autoInit;
        private double sel, cmd, actual;       // wybrane ustawienie, płynnie zadawany kąt, średnie faktyczne wychylenie [°]
        private bool moving;
        private string warn = ""; private float warnT;
        private string invertInfo = "";

        // nadzór ruchu
        private double bank0; private float spreadT = -1, rollCtrlT = -1;
        private bool wasMoving;

        // wyważenie (korekta wyprzedzająca)
        private double trimRef = double.NaN, ff, trimSign = 1;
        private readonly List<double> sxy = new List<double>(), sxx = new List<double>();
        private double kElev = double.NaN, elevDeg;
        private double pRawAvg = double.NaN;
        private double learnP0, learnTr0, learnV0; private float learnEnd = -1; private bool learnArmed;

        // rewers
        private Rev rev = Rev.Idle;
        private bool revManual, revDone, revAirWarned;

        // ------------------------------------------------------------------ dla okna i dziennika
        public bool HasFlaps { get { return flaps.Count > 0; } }
        public bool HasAutoCfg { get { return cfg != null; } }
        public double[] Positions { get { return (cfg ?? ManualCfg).positions; } }
        public double Selected { get { return sel; } }
        public double MaxAngle { get { double m = 0; foreach (ModuleControlSurface f in flaps) { float lim = f.deployAngleLimits.y > 1f ? f.deployAngleLimits.y : 1.5f * f.ctrlSurfaceRange; m = Math.Max(m, lim); } return m > 0 ? Math.Min(45, m) : 30; } }
        public FlapsCfg Cfg { get { return cfg; } }
        public VehicleProfile Profile { get { return prof; } }
        public double Actual { get { return actual; } }
        public bool Moving { get { return moving; } }
        public Mode CurrentMode { get { return mode; } }
        public string PhaseName { get { return mode == Mode.Auto && logic != null ? FlapsLogic.Name(logic.phase) : mode == Mode.Hold ? "RĘCZNIE (АП)" : flaps.Count > 0 ? "RĘCZNIE (GRA)" : "-"; } }
        public string Warning { get { return Time.realtimeSinceStartup - warnT < 12f ? warn : invertInfo; } }
        public bool HasReverse { get { return revs.Count > 0 && rcfg != null; } }
        public Rev ReverseState { get { return rev; } }
        public bool ReverseOut { get { foreach (ModuleAnimateGeneric m in revs) if (m != null && (!m.animSwitch || m.animTime > 0.01f)) return true; return false; } }
        public double ElevatorDeg { get { return elevDeg; } }
        public double TrimFF { get { return ff; } }
        public static bool AutoPref = true;   // zapamiętane w ap105.cfg (okno)

        private void Awake() { Instance = this; }
        private void OnDestroy() { if (Instance == this) Instance = null; Unhook(); try { RestoreMj(); } catch { } }

        private void Say(string s, bool screen = true)
        {
            warn = s; warnT = Time.realtimeSinceStartup;
            FlightLogger.Event("АП-105: " + s);
            if (screen) ScreenMessages.PostScreenMessage("АП-105: " + s, 6f, ScreenMessageStyle.UPPER_CENTER, Color.yellow);
        }

        // ------------------------------------------------------------------ polecenia z okna

        public void Press(double pos)
        {
            if (flaps.Count == 0) return;
            if (invertInfo.Length > 0 && pos > 0) { Say("KLAPY ZABLOKOWANE – " + invertInfo); return; }
            Own(Mode.Hold);
            sel = pos;
            FlightLogger.Event("АП-105: klapy ręcznie " + pos.ToString("0", Inv) + "° – AUTO wyłączone");
        }

        public void SetAuto(bool on, string why = "")
        {
            if (on && (cfg == null || flaps.Count == 0)) return;
            if (on && mode == Mode.Auto) return;
            if (on && invertInfo.Length > 0) { Say("AUTO NIEDOSTĘPNE – " + invertInfo); return; }
            AutoPref = on;
            if (on) { Own(Mode.Auto); logic = new FlapsLogic(cfg); FlightLogger.Event("АП-105: klapy AUTO" + (why.Length > 0 ? " (" + why + ")" : "")); }
            else if (mode == Mode.Auto) { Own(Mode.Hold); sel = Snap(actual); }
        }

        public void ReversePress()
        {
            if (!HasReverse) return;
            if (rev == Rev.Idle)
            {
                if (!OnGround()) { Say("РЕВЕРС ТОЛЬКО НА ЗЕМЛЕ / REWERS TYLKO NA ZIEMI"); return; }
                if (vessel.srfSpeed * 3.6 > rcfg.maxSpeed) { Say("REWERS DOPIERO PONIŻEJ " + rcfg.maxSpeed.ToString("0", Inv) + " KM/H"); return; }
                rev = Rev.Engage; revManual = true;
                FlightLogger.Event("АП-105: rewers – włączenie ręczne");
            }
            else { rev = Rev.Release; FlightLogger.Event("АП-105: rewers – wyłączenie ręczne"); }
        }

        private void Own(Mode m)
        {
            if (mode == Mode.Off)
            {
                cmd = actual;
                for (int i = 0; i < flaps.Count; i++) { lastDeploy[i] = flaps[i].deploy; lastAngle[i] = flaps[i].deployAngle; }
            }
            mode = m;
        }

        private double Snap(double a)
        {
            double best = 0, bd = double.MaxValue;
            foreach (double p in Positions) if (Math.Abs(p - a) < bd) { bd = Math.Abs(p - a); best = p; }
            return best;
        }

        // ------------------------------------------------------------------ części

        private void Rescan(Vessel v)
        {
            flaps.Clear(); elevs.Clear(); restore.Clear(); lastAngle.Clear(); lastDeploy.Clear(); revs.Clear(); wheels.Clear(); sxy.Clear(); sxx.Clear();
            kElev = double.NaN; invertInfo = "";
            if (v == null) return;
            var bad = new List<string>();
            foreach (Part p in v.parts)
            {
                Part pre = p.partInfo != null ? p.partInfo.partPrefab : null;
                for (int i = 0; i < p.Modules.Count; i++)
                {
                    ModuleControlSurface cs = p.Modules[i] as ModuleControlSurface;
                    if (cs != null)
                    {
                        ModuleControlSurface pc = pre != null && i < pre.Modules.Count ? pre.Modules[i] as ModuleControlSurface : null;
                        if (cs.ignorePitch && cs.ignoreYaw && cs.ignoreRoll)
                        {
                            flaps.Add(cs);
                            float ra = pc != null && !float.IsNaN(pc.deployAngle) ? pc.deployAngle : cs.ctrlSurfaceRange;
                            restore.Add(ra); lastAngle.Add(cs.deployAngle); lastDeploy.Add(cs.deploy);
                            // stary zapis statku: deployInvert inny niż w części (Tu-95 do 24.12: lewa klapa szła w górę)
                            if (pc != null && pc.deployInvert != cs.deployInvert) bad.Add(p.partInfo.title);
                        }
                        else if (!cs.ignorePitch && cs.ignoreYaw && cs.ignoreRoll) { elevs.Add(cs); sxy.Add(0); sxx.Add(0); }
                        continue;
                    }
                    ModuleWheelBase wb = p.Modules[i] as ModuleWheelBase;
                    if (wb != null) { wheels.Add(wb); continue; }
                    ModuleAnimateGeneric ag = p.Modules[i] as ModuleAnimateGeneric;
                    if (ag != null && rcfg != null && ag.animationName == rcfg.anim) revs.Add(ag);
                }
            }
            // 1.68.2: samolot z podwieszonym statkiem (Tu-95KM + MiG-105): tylko klapy części z profilu (parts = Tu95), klapy
            // MiG-a zostają jego – wcześniej liczyły się do średniej i do ruchu (11:36: 28° na pasie zamiast 15°)
            if (prof != null && prof.parts != null && prof.parts.Length > 0 && flaps.Count > 0)
            {
                var keep = new List<int>();
                for (int i = 0; i < flaps.Count; i++) if (OwnPart(flaps[i].part)) keep.Add(i);
                if (keep.Count > 0 && keep.Count < flaps.Count)
                {
                    FlightLogger.Event("АП-105: klapy innych części pominięte (" + (flaps.Count - keep.Count) + " mod.) – sterowane tylko części profilu „" + prof.name + "”");
                    var f2 = new List<ModuleControlSurface>(); var r2 = new List<float>(); var a2 = new List<float>(); var d2 = new List<bool>();
                    foreach (int i in keep) { f2.Add(flaps[i]); r2.Add(restore[i]); a2.Add(lastAngle[i]); d2.Add(lastDeploy[i]); }
                    flaps.Clear(); flaps.AddRange(f2); restore.Clear(); restore.AddRange(r2); lastAngle.Clear(); lastAngle.AddRange(a2); lastDeploy.Clear(); lastDeploy.AddRange(d2);
                }
                var e2 = new List<ModuleControlSurface>();
                foreach (ModuleControlSurface e in elevs) if (OwnPart(e.part)) e2.Add(e);
                if (e2.Count > 0 && e2.Count < elevs.Count) { elevs.Clear(); elevs.AddRange(e2); sxy.Clear(); sxx.Clear(); foreach (var e in elevs) { sxy.Add(0); sxx.Add(0); } }
            }
            bad.Clear();
            foreach (ModuleControlSurface m in flaps)
            {
                Part pre = m.part.partInfo != null ? m.part.partInfo.partPrefab : null;
                int idx = m.part.Modules.IndexOf(m);
                ModuleControlSurface pc = pre != null && idx >= 0 && idx < pre.Modules.Count ? pre.Modules[idx] as ModuleControlSurface : null;
                if (pc != null && pc.deployInvert != m.deployInvert) bad.Add(m.part.partInfo.title);
            }
            if (bad.Count > 0)
            {
                invertInfo = "ZŁE KLAPY – deployInvert INNY NIŻ W CZĘŚCI: " + string.Join(", ", bad.ToArray()) + " – WCZYTAJ CRAFT OD NOWA W HANGARZE";
                Say(invertInfo);
            }
            if (flaps.Count > 0 || revs.Count > 0)
                FlightLogger.Event("АП-105: klapy " + flaps.Count + " mod., stery wysokości " + elevs.Count + ", rewers " + revs.Count + " mod., koła " + wheels.Count +
                                   (cfg != null ? ", profil „" + prof.name + "” z FLAPS" : ", bez FLAPS w profilu – tylko ręcznie"));
        }

        private bool OwnPart(Part p)
        {
            string n = p.partInfo != null ? p.partInfo.name : p.name;
            foreach (string pre in prof.parts) if (n.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static float Defl(ModuleControlSurface m)
        {
            if (DeflF == null) return m.deploy ? Math.Abs(m.currentDeployAngle) : 0f;
            return (float)DeflF.GetValue(m);
        }

        private bool MainGround()
        {
            Vessel v = vessel;
            if (wheels.Count == 0) return v.Landed;
            Vector3 nose = v.ReferenceTransform.up, com = v.CoM;
            bool any = false, main = false;
            foreach (ModuleWheelBase w in wheels)
            {
                if (w == null || !w.isGrounded) continue;
                any = true;
                if (Vector3.Dot(w.part.transform.position - com, nose) < 0) main = true;   // za środkiem masy = koła główne
            }
            return main || (any && v.Landed && v.srfSpeed < 5);
        }

        private bool OnGround() { return vessel != null && vessel.Landed && MainGround(); }

        // ------------------------------------------------------------------ pętla

        private void FixedUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            if (Time.realtimeSinceStartup >= nextProf || v != vessel)
            {
                nextProf = Time.realtimeSinceStartup + 2f;
                FlightProgramRunner run0 = FlightProgramRunner.Instance;
                // tylko profil z pliku (szacunek nie ma klap) – bez liczenia szacunku dla każdej rakiety
                VehicleProfile np = run0 != null && run0.AircraftProgramFlying ? VehicleProfile.Current : VehicleProfile.Resolve(VehicleProfile.Selected ?? VehicleProfile.Detect(v), v);
                FlapsCfg nf = np != null ? np.flaps : null;
                ReverseCfg nr = np != null ? np.reverse : null;
                bool cfgChanged = !ReferenceEquals(nf, cfg);            // nowy obiekt tylko po zmianie pliku profilu
                bool revChanged = (nr == null ? "" : nr.anim) != (rcfg == null ? "" : rcfg.anim);
                prof = np; cfg = nf; rcfg = nr;
                if (cfgChanged && mode == Mode.Auto) { if (cfg == null) { mode = Mode.Hold; sel = Snap(actual); } else logic = new FlapsLogic(cfg, logic); }
                if (revChanged || cfgChanged) partCount = -1;
            }
            if (v != vessel || v.parts.Count != partCount)
            {
                bool newVessel = v != vessel;
                vessel = v; partCount = v.parts.Count;
                Rescan(v);
                if (newVessel) { mode = Mode.Off; autoInit = false; rev = Rev.Idle; revDone = false; trimRef = double.NaN; logic = null; }
                Hook();
            }
            MjGains(v);
            if (flaps.Count == 0 && revs.Count == 0) return;
            float dt = TimeWarp.fixedDeltaTime;

            // faktyczne wychylenie
            double sum = 0, mn = double.MaxValue, mx = 0;
            foreach (ModuleControlSurface m in flaps) { double d = Math.Abs(Defl(m)); sum += d; mn = Math.Min(mn, d); mx = Math.Max(mx, d); }
            actual = flaps.Count > 0 ? sum / flaps.Count : 0;
            double spread = flaps.Count > 1 ? mx - mn : 0;

            // AUTO z zapamiętanego wyboru: raz na statek, gdy profil ma FLAPS
            if (!autoInit && cfg != null && flaps.Count > 0) { autoInit = true; bool shown = Ap105Panel.Show; if (AutoPref && invertInfo.Length == 0) SetAuto(true, "zapamiętane"); }

            // Gracz przestawił klapy (klawisz 5 = grupa akcji na WSZYSTKICH klapach, suwak) – AUTO wyłączone do ponownego
            // włączenia. 1.68.1: zmiana tylko części klap to nie gracz (lot Tu-95 24.12 10:18: dwie z czterech klap same
            // chowały się i wysuwały razem z grupą Brakes) – przywracamy stan autopilota i zapisujemy, które części.
            if (mode != Mode.Off)
            {
                int changed = 0; var who = new List<string>();
                for (int i = 0; i < flaps.Count; i++)
                {
                    ModuleControlSurface m = flaps[i];
                    if (m.deploy != lastDeploy[i] || (m.deploy && Math.Abs(m.deployAngle - lastAngle[i]) > 0.5f)) { changed++; who.Add(m.part.partInfo.title); }
                }
                bool brakesNow = v.ActionGroups[KSPActionGroup.Brakes];
                bool brakesFlip = brakesNow != lastBrakes;
                if (changed > 0 && changed == flaps.Count && !brakesFlip)
                {
                    double ps = 0; int n = 0;
                    foreach (ModuleControlSurface f in flaps) if (f.deploy) { ps += f.deployAngle; n++; }
                    Say("KLAPY RĘCZNIE (" + (n > 0 ? (ps / n).ToString("0", Inv) : "0") + "°) – AUTO WYŁĄCZONE", false);
                    mode = Mode.Off; logic = null;
                }
                else if (changed > 0)
                {
                    if (Time.realtimeSinceStartup - extWarnT > 10f)
                    {
                        extWarnT = Time.realtimeSinceStartup;
                        FlightLogger.Event("АП-105: klapy zmienione z zewnątrz (" + changed + " z " + flaps.Count + ": " + string.Join(", ", who.ToArray()) +
                                           (brakesFlip ? ", razem z grupą Brakes" : "") + ") – przywrócone; sprawdź grupy akcji klap w hangarze");
                    }
                }
                lastBrakes = brakesNow;
            }
            else lastBrakes = v.ActionGroups[KSPActionGroup.Brakes];

            FlightProgramRunner run = FlightProgramRunner.Instance;
            double eas = Math.Sqrt(2 * v.dynamicPressurekPa * 1000 / 1.225) * 3.6;
            double agl = v.heightFromTerrain > 0 && v.heightFromTerrain < 5000 ? v.heightFromTerrain : v.altitude - Math.Max(0, v.terrainAltitude);
            bool mainGround = MainGround();

            if (mode == Mode.Auto && logic != null)
            {
                FlapsIn fi = new FlapsIn
                {
                    t = Planetarium.GetUniversalTime(), eas = eas, mass = v.totalMass, agl = agl, vs = v.verticalSpeed,
                    throttle = v.ctrlState.mainThrottle, mainGround = mainGround, gearDown = v.ActionGroups[KSPActionGroup.Gear],
                    program = run != null && run.AircraftProgramFlying, final = run != null && run.FinalApproach, current = actual
                };
                sel = logic.Step(fi);
                if (logic.evt.Length > 0) FlightLogger.Event("АП-105: " + logic.evt + " – EAS " + eas.ToString("0", Inv) + " km/h, h " + agl.ToString("0", Inv) + " m");
            }
            if (invertInfo.Length > 0 && mode != Mode.Off) sel = 0;           // złe klapy: tylko chowanie

            if (mode != Mode.Off)
            {
                double rate = (cfg ?? ManualCfg).rate;
                cmd = cmd + Math.Max(-rate * dt, Math.Min(rate * dt, sel - cmd));
                Write(cmd);
            }
            moving = flaps.Count > 0 && (Math.Abs(actual - (mode != Mode.Off ? cmd : actual)) > 0.5 || (mode != Mode.Off && Math.Abs(cmd - sel) > 0.05) || Math.Abs(actual - lastActual) > 1.0 * dt);
            lastActual = actual;
            Watch(v, spread);
            Elevators(v);
            Learn(v, eas);
            Reverse(v, eas, agl, mainGround, run);
        }

        private double lastActual;
        private bool lastBrakes; private float extWarnT = -100f;

        /// <summary>1.68.1: z AtmosphereAutopilot (klasa SyncModuleControlSurface) napęd klap nie działa – wysunięcie ~0,5 s,
        /// schowanie przez deploy = False natychmiast. Dlatego płynność daje sam deployAngle (rate °/s z profilu), klapa
        /// wysunięta zawsze co najmniej MinDeploy° (Sync dzieli przez deployAngle), deploy = False dopiero poniżej tego kąta,
        /// a po schowaniu w deployAngle wraca ostatni wybrany kąt – klawisz 5 wysuwa wtedy jak zwykle.</summary>
        private const float MinDeploy = 1f;
        private double lastSelPos;

        private void Write(double a)
        {
            if (sel > 0.5) lastSelPos = sel;
            for (int i = 0; i < flaps.Count; i++)
            {
                ModuleControlSurface m = flaps[i];
                float lim = m.deployAngleLimits.y > 1f ? m.deployAngleLimits.y : 1.5f * m.ctrlSurfaceRange;
                bool dep = a >= MinDeploy;
                float ang = dep ? (float)Math.Min(a, lim) : (float)Math.Min(lim, lastSelPos > 0.5 ? lastSelPos : restore[i]);
                if (Math.Abs(m.deployAngle - ang) > 1e-3f) m.deployAngle = ang;      // najpierw kąt (nigdy 0 przy deploy)
                if (m.deploy != dep) m.deploy = dep;
                lastDeploy[i] = dep; lastAngle[i] = ang;
            }
        }

        /// <summary>W ruchu klap: niesymetryczne wychylenie albo przechył, którego autopilot nie zadał → stop i ostrzeżenie.</summary>
        private void Watch(Vessel v, double spread)
        {
            double bank = Bank(v);
            if (moving && !wasMoving) { bank0 = bank; spreadT = rollCtrlT = -1; }
            wasMoving = moving;
            if (!moving || mode == Mode.Off || v.Landed) return;
            FlapsCfg c = cfg ?? ManualCfg;
            float now = Time.time;
            string why = null;
            if (spread > c.asymDeg) { if (spreadT < 0) spreadT = now; if (now - spreadT > 0.5f) why = "ASYMETRIA KLAP " + spread.ToString("0.0", Inv) + "°"; } else spreadT = -1;
            object ap = FlightProgramRunner.AirplaneOf(v);
            bool hh = ap != null && FlightProgramRunner.GetB(ap, "HeadingHoldEnabled"), rh = ap != null && FlightProgramRunner.GetB(ap, "RollHoldEnabled");
            if (why == null && (hh || rh))
            {
                if (Math.Abs(v.ctrlState.roll) > c.rollCtrl) { if (rollCtrlT < 0) rollCtrlT = now; if (now - rollCtrlT > 1f) why = "LOTKI " + (v.ctrlState.roll * 100).ToString("0", Inv) + "% – PRZECHYŁ OD KLAP"; } else rollCtrlT = -1;
                double expect = double.NaN;
                if (rh) expect = FlightProgramRunner.GetD(ap, "RollTarget");
                else
                {
                    double ht = FlightProgramRunner.GetD(ap, "HeadingTarget"), he = ((ht - Heading(v)) % 360 + 540) % 360 - 180;
                    if (Math.Abs(he) < 3) expect = 0;                   // kurs utrzymany – skrzydła poziomo
                }
                if (why == null && !double.IsNaN(expect) && Math.Abs(Math.Abs(bank) - Math.Abs(expect)) > c.rollStop) why = "NIEZADANY PRZECHYŁ " + bank.ToString("0", Inv) + "°";
            }
            else if (why == null && Math.Abs(v.ctrlState.roll) < 0.1 && Math.Abs(bank - bank0) > c.rollStop) why = "NIEZADANY PRZECHYŁ " + bank.ToString("0", Inv) + "°";
            if (why == null) return;
            // zatrzymanie na kącie, który autopilot właśnie zadawał (nie na zmierzonym – zmierzony z innymi klapami
            // potrafił rosnąć i każdy kolejny „stop” wysuwał klapy dalej, aż do 53°)
            sel = Math.Round(cmd, 1); cmd = sel; mode = Mode.Hold; logic = null;
            Write(cmd);
            Say("STOP KLAP: " + why + " – klapy zatrzymane na " + cmd.ToString("0", Inv) + "°, AUTO wyłączone");
        }

        private static double Bank(Vessel v)
        {
            // 1.68.2: kąt przechylenia z rzutu skrzydła na pion (wcześniej SignedAngle dawał ±180° przy skrzydłach poziomo –
            // Tu-95KM 24.12 11:36: „niezadany przechył 180°” zaraz po oderwaniu i klapy uciekły do 53°)
            Vector3 up = (v.CoMD - v.mainBody.position).normalized, right = v.ReferenceTransform.right;
            return -Math.Asin(Mathf.Clamp(Vector3.Dot(right, up), -1f, 1f)) * 180 / Math.PI;   // + = prawe skrzydło w dół
        }

        private static double Heading(Vessel v)
        {
            Vector3d up = (v.CoMD - v.mainBody.position).normalized;
            Vector3d north = Vector3d.Exclude(up, v.mainBody.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            Vector3d f = v.ReferenceTransform.up;
            double h = Math.Atan2(Vector3d.Dot(f, east), Vector3d.Dot(f, north)) * 180 / Math.PI;
            return h < 0 ? h + 360 : h;
        }

        // ------------------------------------------------------------------ nastawy MechJeba z profilu

        private readonly Dictionary<string, double> mjSaved = new Dictionary<string, double>();
        private object mjAp; private float mjNext;

        /// <summary>1.68.1: mj.airplane.&lt;pole&gt; z profilu (np. PitKp, RolKi) – wpisane do autopilota samolotowego MechJeba, gdy
        /// trzyma on cokolwiek (kurs, wysokość, prędkość pionową, przechylenie); po wyłączeniu wszystkiego – stare wartości wracają
        /// (MechJeb zapisuje je w ustawieniach statku). Tu-95 24.12 10:18: domyślne nastawy dawały bujanie ±10 m/s i ±30° przechylenia.</summary>
        // 1.69: bujanie (PIO) i silniki o dużym ciągu – nastawy MechJeba zmniejszane automatycznie, także bez profilu z pliku
        private double pioPitchK = 1, pioRollK = 1, pioYawK = 1;
        private readonly Queue<float> pitchFlips = new Queue<float>(), rollFlips = new Queue<float>(), yawFlips = new Queue<float>();
        private int pitchSign, rollSign, yawSign; private float pitchAdjT = -100f, rollAdjT = -100f, yawAdjT = -100f;
        private static readonly string[] Managed = { "PitKp", "PitKi", "RolKp", "RolKi", "AccKp", "AccKi" };

        private static double ThrustToWeight(Vessel v)
        {
            double thr = 0;
            foreach (Part p in v.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited && e.propellants.Exists(x => x.name == "IntakeAir" || x.name == "IntakeAtm")) thr += e.maxThrust;
            return thr / Math.Max(0.1, v.totalMass * 9.81);
        }

        /// <summary>Wykrywa bujanie: prędkość kątowa zmienia znak co chwilę (≥5 razy w 16 s przy ponad 3°/s pochylenia albo 6°/s
        /// przechylenia) – wtedy nastawy P i I tej osi ×0,6 (najmniej 0,3 wyjściowych). GSR Spirali 24.12 13:35: okres ~6,5 s,
        /// rosnące wahania ±25 m/s i przyziemienie z 23 m/s.</summary>
        private void PioWatch(Vessel v, object ap)
        {
            if (ap == null || v.Landed || !(FlightProgramRunner.GetB(ap, "AltitudeHoldEnabled") || FlightProgramRunner.GetB(ap, "VertSpeedHoldEnabled") ||
                                            FlightProgramRunner.GetB(ap, "HeadingHoldEnabled") || FlightProgramRunner.GetB(ap, "RollHoldEnabled")))
            { pitchFlips.Clear(); rollFlips.Clear(); yawFlips.Clear(); return; }
            float now = Time.time;
            double q = Vector3.Dot(v.angularVelocity, v.ReferenceTransform.right) * 180 / Math.PI;
            double pr = Vector3.Dot(v.angularVelocity, v.ReferenceTransform.up) * 180 / Math.PI;
            Flip(q, 3, ref pitchSign, pitchFlips, now);
            Flip(pr, 6, ref rollSign, rollFlips, now);
            double yr = Vector3.Dot(v.angularVelocity, v.ReferenceTransform.forward) * 180 / Math.PI;   // oś pionowa
            Flip(yr, 2, ref yawSign, yawFlips, now);
            if (yawFlips.Count >= 5 && now - yawAdjT > 16f && pioYawK > 0.21 && Tun.D("ap.yawDamper") > 0)
            {
                pioYawK = Math.Max(0.2, pioYawK * 0.6); yawAdjT = now; yawFlips.Clear(); mjNext = 0;
                Say("BUJANIE W ODCHYLENIU – tłumik odchylenia (MechJeb YawKp/YawKd) ×" + pioYawK.ToString("0.00", Inv), false);
            }
            if (pitchFlips.Count >= 5 && now - pitchAdjT > 16f && pioPitchK > 0.31)
            {
                pioPitchK = Math.Max(0.3, pioPitchK * 0.6); pitchAdjT = now; pitchFlips.Clear(); mjNext = 0;
                Say("BUJANIE W POCHYLENIU – MechJeb PitKp/PitKi ×" + pioPitchK.ToString("0.00", Inv), false);
            }
            if (rollFlips.Count >= 5 && now - rollAdjT > 16f && pioRollK > 0.31)
            {
                pioRollK = Math.Max(0.3, pioRollK * 0.6); rollAdjT = now; rollFlips.Clear(); mjNext = 0;
                Say("BUJANIE W PRZECHYLENIU – MechJeb RolKp/RolKi ×" + pioRollK.ToString("0.00", Inv), false);
            }
        }

        private static void Flip(double rate, double thr, ref int sign, Queue<float> q, float now)
        {
            int sg = rate > thr ? 1 : rate < -thr ? -1 : 0;
            if (sg != 0 && sg != sign) { if (sign != 0) q.Enqueue(now); sign = sg; }
            while (q.Count > 0 && now - q.Peek() > 16f) q.Dequeue();
        }

        /// <summary>1.68.1: mj.airplane.&lt;pole&gt; z profilu (np. PitKp, RolKi) – wpisane do autopilota samolotowego MechJeba, gdy
        /// trzyma on cokolwiek; po wyłączeniu wszystkiego – stare wartości wracają (MechJeb zapisuje je w ustawieniach statku).
        /// 1.69: do tego mnożniki z wykrycia bujania (pochylenie, przechylenie) i automat ciągu łagodniej przy T/W &gt; 0,6.</summary>
        private void MjGains(Vessel v)
        {
            object ap0 = FlightProgramRunner.AirplaneOf(v);
            PioWatch(v, ap0);
            if (Time.realtimeSinceStartup < mjNext) return;
            mjNext = Time.realtimeSinceStartup + 1f;
            object ap = ap0;
            if (mjAp != null && !ReferenceEquals(ap, mjAp)) { RestoreMj(); pioPitchK = pioRollK = pioYawK = 1; }   // inny statek
            if (ap == null) return;
            bool on = FlightProgramRunner.GetB(ap, "HeadingHoldEnabled") || FlightProgramRunner.GetB(ap, "AltitudeHoldEnabled") ||
                      FlightProgramRunner.GetB(ap, "VertSpeedHoldEnabled") || FlightProgramRunner.GetB(ap, "RollHoldEnabled") || FlightProgramRunner.GetB(ap, "SpeedHoldEnabled");
            if (!on) { if (mjAp != null) RestoreMj(); return; }
            var want = new Dictionary<string, double>();
            if (prof != null)
                foreach (KeyValuePair<string, string> kv in prof.mjAirplane)
                { double w; if (double.TryParse(kv.Value, NumberStyles.Float, Inv, out w)) want[kv.Key] = w; }
            // 1.69.3: tłumik odchylenia – MechJeb przy trzymaniu kursu już steruje sterem kierunku na zerowy ślizg (YawKp/Ki/Kd),
            // ale domyślnie 1 / 0,25 / 0,02: 1° ślizgu = 1 % steru, czyli prawie nic. ap.yawDamper = 1 → YawKp 3, YawKd 1,5
            // (człon D działa na szybkość zmian ślizgu = tłumienie holendra); przy bujaniu w odchyleniu ×0,6 (najmniej 0,2).
            double yd = Tun.D("ap.yawDamper");
            if (yd > 0)
            {
                if (!want.ContainsKey("YawKp")) want["YawKp"] = 3.0 * yd;
                if (!want.ContainsKey("YawKd")) want["YawKd"] = 1.5 * yd;
                want["YawKp"] *= pioYawK; want["YawKd"] *= pioYawK;
            }
            double tw = ThrustToWeight(v), accK = tw > 0.6 ? 0.6 / tw : 1;
            foreach (string key in Managed)
            {
                double mult = key.StartsWith("Pit") ? pioPitchK : key.StartsWith("Rol") ? pioRollK : (want.ContainsKey(key) ? 1 : accK);
                if (mult >= 0.999 && !want.ContainsKey(key)) continue;
                double cur = FlightProgramRunner.GetD(ap, key); if (double.IsNaN(cur)) continue;
                double baseV = want.ContainsKey(key) ? want[key] : mjSaved.ContainsKey(key) ? mjSaved[key] : cur;
                want[key] = baseV * mult;
            }
            var set = new List<string>();
            foreach (KeyValuePair<string, double> kv in want)
            {
                double cur = FlightProgramRunner.GetD(ap, kv.Key);
                if (double.IsNaN(cur)) continue;                                      // nie ma takiego pola
                if (!mjSaved.ContainsKey(kv.Key)) mjSaved[kv.Key] = cur;
                // bez drobnych poprawek co sekundę (T/W zmienia się ze spalaniem paliwa) – dopiero od 5% różnicy
                if (Math.Abs(cur - kv.Value) > 0.05 * Math.Max(Math.Abs(kv.Value), 1e-3)) { FlightProgramRunner.SetF(ap, kv.Key, kv.Value); set.Add(kv.Key + " " + cur.ToString("0.###", Inv) + "→" + kv.Value.ToString("0.###", Inv)); }
            }
            mjAp = ap;
            if (set.Count > 0) FlightLogger.Event("АП-105: MechJeb nastawy" + (prof != null ? " z profilu „" + prof.name + "”" : "") + (accK < 1 ? ", T/W " + tw.ToString("0.00", Inv) : "") + ": " + string.Join(", ", set.ToArray()));
        }

        private void RestoreMj()
        {
            if (HomeReturn.Instance != null && HomeReturn.Instance.OwnsAp(mjAp)) { mjSaved.Clear(); mjAp = null; return; }   // ДОМОЙ trzyma nastawy profilu
            if (mjAp != null) foreach (KeyValuePair<string, double> kv in mjSaved) FlightProgramRunner.SetF(mjAp, kv.Key, kv.Value);
            if (mjSaved.Count > 0) FlightLogger.Event("АП-105: MechJeb – przywrócone poprzednie nastawy (" + mjSaved.Count + ")");
            mjSaved.Clear(); mjAp = null;
        }

        // ------------------------------------------------------------------ wyważenie

        /// <summary>Stery wysokości: wychylenie [°] na jednostkę drążka mierzone w locie (znak zależy od modelu części).</summary>
        private void Elevators(Vessel v)
        {
            if (elevs.Count == 0) { kElev = double.NaN; elevDeg = 0; return; }
            double p = v.ctrlState.pitch, s = 0; int pos = 0, neg = 0; double ks = 0;
            for (int i = 0; i < elevs.Count; i++)
            {
                double d = Defl(elevs[i]); s += d;
                sxy[i] = sxy[i] * 0.998 + p * d; sxx[i] = sxx[i] * 0.998 + p * p;
                if (sxx[i] > 0.5) { double k = sxy[i] / sxx[i]; if (Math.Abs(k) > 2) { ks += k; if (k > 0) pos++; else neg++; } }
            }
            elevDeg = s / elevs.Count;
            kElev = pos + neg > 0 && (pos == 0 || neg == 0) ? ks / (pos + neg) : double.NaN;
        }

        private void Hook() { Unhook(); if (vessel != null) { vessel.OnFlyByWire += Fbw; fbwVessel = vessel; } }
        private void Unhook() { if (fbwVessel != null) fbwVessel.OnFlyByWire -= Fbw; fbwVessel = null; }

        /// <summary>Korekta wyprzedzająca: zmiana steru potrzebna do lotu poziomego przy zmianie kąta klap (tabela trim z profilu),
        /// wygasa w trimWashout s – w tym czasie autopilot sam ją przejmuje. Tylko gdy autopilot trzyma pochylenie.</summary>
        private void Fbw(FlightCtrlState s)
        {
            ff = 0;
            Vessel v = fbwVessel;
            if (cfg == null || !cfg.HasTrim || flaps.Count == 0 || v == null || v.Landed) { trimRef = double.NaN; return; }
            double tr = cfg.Trim(actual), dt = TimeWarp.fixedDeltaTime;
            if (double.IsNaN(trimRef)) trimRef = tr;
            trimRef += (tr - trimRef) * Math.Min(1.0, dt / Math.Max(0.5, cfg.trimWash));
            pRawAvg = double.IsNaN(pRawAvg) ? s.pitch : pRawAvg + (s.pitch - pRawAvg) * Math.Min(1.0, dt / 3.0);
            object ap = FlightProgramRunner.AirplaneOf(v);
            FlightProgramRunner run = FlightProgramRunner.Instance;
            bool apPitch = (ap != null && (FlightProgramRunner.GetB(ap, "AltitudeHoldEnabled") || FlightProgramRunner.GetB(ap, "VertSpeedHoldEnabled"))) ||
                           (run != null && run.AircraftProgramFlying);
            if (!apPitch || double.IsNaN(kElev)) return;
            ff = Math.Max(-cfg.trimMax, Math.Min(cfg.trimMax, Ff(tr - trimRef)));
            s.pitch = Mathf.Clamp(s.pitch + (float)ff, -1f, 1f);
        }

        /// <summary>Zmiana wychylenia drążka [−1…1] dla zmiany potrzebnego steru: trimUp – stopnie „nos w górę” (drążek +
        /// to zawsze nos w górę, liczy się tylko wielkość przełożenia), trim – w jednostkach pola deflection (znak z pomiaru).</summary>
        private double Ff(double dTrim) { return (cfg.trimUp ? dTrim / Math.Abs(kElev) : dTrim / kElev) * trimSign; }

        /// <summary>Sprawdzenie znaku korekty: po ustaleniu się lotu porównuje, jak naprawdę zmienił się drążek autopilota,
        /// z przewidywaniem z tabeli trim. Przeciwny znak (inna konwencja „deflection” niż w tabeli) – znak odwrócony, w dzienniku.</summary>
        private void Learn(Vessel v, double eas)
        {
            if (cfg == null || !cfg.HasTrim || double.IsNaN(kElev) || double.IsNaN(pRawAvg) || v.Landed) { learnArmed = false; return; }
            if (moving)
            {
                if (!learnArmed) { learnArmed = true; learnP0 = pRawAvg; learnTr0 = cfg.Trim(actual); learnV0 = eas; }
                learnEnd = -1; return;
            }
            if (!learnArmed) return;
            if (learnEnd < 0) learnEnd = Time.time;                 // koniec ruchu – czekamy na ustalenie lotu
            if (Time.time - learnEnd < 12f) return;
            learnArmed = false;
            double pred = Ff(cfg.Trim(actual) - learnTr0), got = pRawAvg - learnP0;
            if (Math.Abs(eas - learnV0) > 15 || Math.Abs(pred) < 0.08 || Math.Abs(got) < 0.05) return;
            if (Math.Sign(pred) == Math.Sign(got))
            { FlightLogger.Event("АП-105: wyważenie – znak korekty zgodny (przewidziane " + pred.ToString("+0.00;-0.00", Inv) + ", autopilot " + got.ToString("+0.00;-0.00", Inv) + ")"); return; }
            trimSign = -trimSign;
            Say("WYWAŻENIE: odwrócony znak korekty klap (przewidziane " + pred.ToString("+0.00;-0.00", Inv) + ", autopilot " + got.ToString("+0.00;-0.00", Inv) + ")", false);
        }

        // ------------------------------------------------------------------ rewers

        private float allGroundT = -1; private double revPitch0 = double.NaN; private bool revWaitFlaps;
        public bool ReverseWaitsFlaps { get { return revWaitFlaps; } }

        private bool AllWheelsGround()
        {
            if (wheels.Count == 0) return vessel.Landed;
            foreach (ModuleWheelBase w in wheels) if (w != null && !w.isGrounded) return false;
            return true;
        }

        private static double PitchDeg(Vessel v)
        {
            Vector3d up = (v.CoMD - v.mainBody.position).normalized;
            return Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot((Vector3d)v.ReferenceTransform.up, up)))) * 180 / Math.PI;
        }

        private void Reverse(Vessel v, double eas, double agl, bool mainGround, FlightProgramRunner run)
        {
            if (revs.Count == 0 || rcfg == null) return;
            bool ground = v.Landed && mainGround;
            double V = v.srfSpeed * 3.6;
            revWaitFlaps = false;
            if (!ground)
            {
                // gra nie blokuje rewersu w powietrzu – blokujemy my
                bool on = false;
                foreach (ModuleAnimateGeneric m in revs) if (m != null && !m.animSwitch) { m.Toggle(); on = true; }
                if (rev == Rev.Engage || rev == Rev.Active) FlightInputHandler.state.mainThrottle = 0f;
                if (on && !revAirWarned) { revAirWarned = true; Say("REWERS W POWIETRZU ZABLOKOWANY – wyłączony"); }
                if (rev != Rev.Idle) { FlightLogger.Event("АП-105: rewers przerwany – samolot w powietrzu (h " + agl.ToString("0", Inv) + " m)"); rev = Rev.Idle; }
                if (agl > 20) revDone = false;
                allGroundT = -1; revPitch0 = double.NaN;
                return;
            }
            revAirWarned = false;
            bool allG = AllWheelsGround();
            if (allG) { if (allGroundT < 0) allGroundT = Time.time; } else allGroundT = -1;
            float gT = allGroundT < 0 ? 0 : Time.time - allGroundT;

            // 1.68.1: nadzór, kto by nie włączył (także klawisz 7): lot Tu-95 24.12 10:18 – śmigła przestawione przy 200 km/h,
            // samolot w 4 s zadarł nos do 50° i obrócił się o 85° na pasie. Nos w górę albo obrót – natychmiast z powrotem.
            bool out_ = ReverseOut;
            if (out_ || rev == Rev.Engage || rev == Rev.Active)
            {
                double pitch = PitchDeg(v);
                if (double.IsNaN(revPitch0)) revPitch0 = pitch;
                double yawRate = Math.Abs(Vector3.Dot(v.angularVelocity, v.ReferenceTransform.forward)) * 180 / Math.PI;   // oś pionowa statku
                string why = pitch - revPitch0 > rcfg.pitchStop ? "nos w górę o " + (pitch - revPitch0).ToString("0.0", Inv) + "°"
                           : yawRate > rcfg.yawRateStop && V > 30 ? "obrót " + yawRate.ToString("0.0", Inv) + "°/s" : null;
                if (why != null && rev != Rev.Release)
                {
                    FlightInputHandler.state.mainThrottle = 0f;
                    foreach (ModuleAnimateGeneric m in revs) if (m != null && !m.animSwitch) m.Toggle();
                    rev = Rev.Release; revDone = true;
                    Say("REWERS PRZERWANY: " + why + " przy " + V.ToString("0", Inv) + " km/h");
                }
            }
            else revPitch0 = double.NaN;

            switch (rev)
            {
                case Rev.Idle:
                    {
                        bool landing = (mode == Mode.Auto && logic != null && logic.phase == FlapsLogic.Phase.Rollout) ||
                                       (run != null && run.ApproachOn && run.LandingVerdict.Length > 0);
                        // dopiero po pewnym przyziemieniu: wszystkie koła (z przednim) na ziemi od groundTime s, poniżej maxSpeed
                        if (rcfg.auto && landing && !revDone && V > rcfg.offSpeed + 15 && V < rcfg.maxSpeed && gT >= rcfg.groundTime)
                        { rev = Rev.Engage; revManual = false; FlightLogger.Event("АП-105: rewers – po przyziemieniu, " + V.ToString("0", Inv) + " km/h, koła na ziemi " + gT.ToString("0.0", Inv) + " s"); }
                        break;
                    }
                case Rev.Engage:
                    {
                        if (flaps.Count > 0 && actual > 1.0) { revWaitFlaps = true; break; }   // najpierw klapy schowane
                        if (!allG) break;                                                     // przednie koło w górze – czekamy
                        FlightInputHandler.state.mainThrottle = 0f;
                        bool all = true;
                        foreach (ModuleAnimateGeneric m in revs) { if (m.animSwitch) m.Toggle(); if (m.animTime < 0.99f) all = false; }
                        if (all) { rev = Rev.Active; revDone = true; FlightLogger.Event("АП-105: rewers włączony (animacja 1) – gaz " + (rcfg.throttle * 100).ToString("0", Inv) + "%, " + V.ToString("0", Inv) + " km/h"); }
                        if (V < rcfg.offSpeed) rev = Rev.Release;
                        break;
                    }
                case Rev.Active:
                    FlightInputHandler.state.mainThrottle = (float)rcfg.throttle;
                    if (V < rcfg.offSpeed) { rev = Rev.Release; FlightLogger.Event("АП-105: rewers – " + V.ToString("0", Inv) + " km/h, gaz 0 i wyłączenie"); }
                    break;
                case Rev.Release:
                    {
                        FlightInputHandler.state.mainThrottle = 0f;
                        bool all = true;
                        foreach (ModuleAnimateGeneric m in revs) { if (!m.animSwitch) m.Toggle(); if (m.animTime > 0.01f) all = false; }
                        if (all) { rev = Rev.Idle; FlightLogger.Event("АП-105: rewers wyłączony (ciąg normalny)"); }
                        break;
                    }
            }
        }

        public string ModeLabel { get { return mode == Mode.Auto ? "AUTO" : mode == Mode.Hold ? "RĘCZNIE" : "GRA"; } }
    }
}
