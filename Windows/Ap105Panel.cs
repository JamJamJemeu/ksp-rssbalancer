using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Autopilot АП-105 (1.66) – okno w stylu kabiny MiG-105.11 (turkusowa tablica, czarne przyrządy) z elementami
    /// panelu AP-28 (lampki, przyciski, liczniki bębenkowe, bursztynowy wyświetlacz).
    /// Przyrządy: УС (prędkość przyrządowa), АГД (sztuczny horyzont), ВД-10 (wysokościomierz), ВАР (wariometr),
    /// ПНП (kurs z indeksem zadanego), ОБОРОТЫ (ciąg silnika).
    /// Tryby przez autopilota samolotowego MechJeba: СТАБ (skrzydła poziomo, lot poziomy), КУРС, ВЫС (wysokość
    /// nad poziomem morza), СКОР (automat ciągu, prędkość przyrządowa), ВЕРТ (prędkość pionowa).
    /// Programy: ВЗЛЁТ (sam start i wznoszenie, potem КУРС+ВЫС+СКОР), КРУГ (na ziemi: start + krąg + lądowanie,
    /// w powietrzu: dołączenie do kręgu), ЗАХОД (zajście i lądowanie), ОТКЛ (wszystko wyłączone).
    /// Pliki programów i domyślne wartości w PluginData/ap105.cfg (progTakeoff, progCircuit, progJoin, autoShowParts).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public partial class Ap105Panel : MonoBehaviour
    {
        private const int WindowId = 0x52415035;
        private const float W = 760f, H = 802f;
        private static readonly WindowPrefs P = new WindowPrefs("Autopilot АП-105 (MiG-105)", "ap105.cfg", new Rect(160, 60, W, H), false);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // współrzędne – takie same jak w tools/panelart/bake_ap105.py
        private static readonly float[] ModeX = { 510, 560, 610, 660, 710 };
        private const float ModeY = 157;
        private static readonly float[] ProgX = { 512, 560, 608, 656 };   // 1.69: + ДОМОЙ
        private const float ProgY = 270;
        private static readonly float[] BankX = { 628, 672, 716 };
        private static readonly float[] SetX = { 30, 200, 370, 520 };
        private const float SetY = 444;
        private static readonly int[] Banks = { 10, 20, 30 };

        private static string progTakeoff = "Samolot_start.cfg", progCircuit = "Samolot_krag.cfg", progJoin = "Samolot_zachod.cfg";   // 1.67: programy ogólne (samolot i lotnisko z okna)
        private static string vehSel = "";               // nazwa profilu wybranego ręcznie ("" = АВТО)
        private static bool airportsLoaded;
        private static string autoShowParts = "MiG105";
        private static int bankSel = 2;
        private static float scale = 1f;                  // skala okna (uchwyt w prawym dolnym rogu, jak telemetria i mapa)
        private const float MinScale = 0.5f, MaxScale = 1.6f;
        private bool resizing;
        private static string lang = "";

        // stan autopilota
        private bool apOn, stab, kurs, vys, skor, vert;
        private double hdgSet = 0, altSet = 1000, spdSet = 350, vsSet = 0;     // kurs [°], wysokość ASL [m], prędkość przyrządowa [km/h], pionowa [m/s]
        private bool wasTakeoff;
        private object apMod;          // MechJebModuleAirplaneAutopilot, którego jesteśmy użytkownikiem
        private static Ap105Panel inst;
        /// <summary>1.70: autopilot MechJeba prowadzony teraz z okna (zadajniki) – okno samo dodaje wznoszenie ogranicznika prędkości.</summary>
        public static object OwnedAp { get { return inst != null && inst.apOn ? inst.apMod : null; } }
        private string msg = "";
        private float msgT;
        private Vessel lastVessel, shownFor;
        private float repT, repStart; private int repKey = -1;

        public static bool Show { get { Load(); return P.Show; } set { Load(); P.Show = value; } }
        private static bool Ru { get { return lang == "" ? BalancerSettings.TelemetryRussian : lang == "ru"; } }
        private static string L(string ru, string pl) { return Ru ? ru : pl; }

        private static void Load()
        {
            if (!P.Load()) return;
            string s;
            if ((s = P.Get("progTakeoff")) != null) progTakeoff = s.Trim();
            if ((s = P.Get("progCircuit")) != null) progCircuit = s.Trim();
            if ((s = P.Get("progJoin")) != null) progJoin = s.Trim();
            if ((s = P.Get("autoShowParts")) != null) autoShowParts = s.Trim();
            // 1.67: dawne programy MiG-a (na sztywno MiG105 + Jubilejnyj) → ogólne, z wyborem samolotu i lotniska w oknie
            if (progTakeoff == "MiG105_start.cfg") progTakeoff = "Samolot_start.cfg";
            if (progCircuit == "MiG105_krag.cfg") progCircuit = "Samolot_krag.cfg";
            if (progJoin == "MiG105_zachod.cfg") progJoin = "Samolot_zachod.cfg";
            if ((s = P.Get("vehicle")) != null) vehSel = s.Trim();
            if ((s = P.Get("speedLimit")) != null) { try { SpeedLimiter.CurrentMode = (SpeedLimiter.Mode)Enum.Parse(typeof(SpeedLimiter.Mode), s.Trim(), true); } catch { } }
            int b; if (int.TryParse(P.Get("bank"), out b)) bankSel = Mathf.Clamp(b, 0, Banks.Length - 1);
            float sc; if (float.TryParse(P.Get("scale"), NumberStyles.Float, Inv, out sc)) scale = Mathf.Clamp(sc, MinScale, MaxScale);
            string lg = P.Get("lang"); if (lg == "pl" || lg == "ru") lang = lg;
            string fa = P.Get("flapsAuto"); if (fa != null) FlapsControl.AutoPref = fa.Trim() != "false";
            Save(false);
        }

        private static void Save(bool write = true)
        {
            P.Set("progTakeoff", progTakeoff); P.Set("progCircuit", progCircuit); P.Set("progJoin", progJoin);
            P.Set("autoShowParts", autoShowParts); P.Set("bank", bankSel.ToString(Inv)); P.Set("lang", lang);
            P.Set("vehicle", vehSel);
            P.Set("scale", scale.ToString("F3", Inv));
            P.Set("flapsAuto", FlapsControl.AutoPref ? "true" : "false");
            P.Set("speedLimit", SpeedLimiter.CurrentMode.ToString());
            if (write) P.Save();
        }

        private void Say(string s) { msg = s; msgT = Time.realtimeSinceStartup; }

        // ------------------------------------------------------------------ logika

        private void Update()
        {
            inst = this;
            Resize();
            if (VehicleProfile.CheckReload()) Say(L("ПРОФИЛИ ОБНОВЛЕНЫ", "PROFILE PRZEŁADOWANE"));
            // wybór ręczny po nazwie (przetrwa przeładowanie plików i restart)
            if (vehSel.Length > 0 && (VehicleProfile.Selected == null || !string.Equals(VehicleProfile.Selected.name, vehSel, StringComparison.OrdinalIgnoreCase)))
            {
                if (VehicleProfile.List.Count == 0) VehicleProfile.Reload();
                VehicleProfile.Selected = VehicleProfile.List.Find(x => string.Equals(x.name, vehSel, StringComparison.OrdinalIgnoreCase));
            }
            else if (vehSel.Length == 0) VehicleProfile.Selected = null;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != lastVessel)
            {
                if (lastVessel != null) ApOff(false);
                lastVessel = v;
                // okno samo się pokazuje dla statku z częściami MiG-105 (raz na statek; zamknięte zostaje zamknięte)
                Load();
                if (v != null && v != shownFor && !P.Show && HasParts(v)) { shownFor = v; P.Show = true; }
            }
        }

        private static bool HasParts(Vessel v)
        {
            if (string.IsNullOrEmpty(autoShowParts)) return false;
            foreach (string pre in autoShowParts.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                foreach (Part p in v.parts)
                    if (p.partInfo != null && p.partInfo.name.Replace('.', '_').StartsWith(pre, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void FixedUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (v == null) return;
            // koniec programu „ВЗЛЁТ”: okno przejmuje autopilota (kurs pasa, wysokość kręgu, prędkość)
            // 1.71.2: tylko gdy program prowadzi właśnie ten statek (nie np. rakietę po przełączeniu z nosiciela)
            if (run != null && run.TakeoffDone && !wasTakeoff && run.ProgramVessel == v)
            {
                object ap = FlightProgramRunner.AirplaneOf(v);
                if (ap != null)
                {
                    hdgSet = Math.Round(run.RunwayHeading);
                    double at = FlightProgramRunner.GetD(ap, "AltitudeTarget");
                    if (!double.IsNaN(at)) altSet = Math.Round(at / 10) * 10;
                    spdSet = Math.Round(Ias(v) / 5) * 5;
                    vsSet = 10;
                    TakeOver(ap);
                    kurs = vys = skor = true; stab = vert = false;
                    run.ReleaseAirplaneUser();
                    if (run.Active) { FlightLogger.Event("АП-105: ВЗЛЁТ выполнен – panel przejmuje, program „" + (run.Running != null ? run.Running.name : "?") + "” zatrzymany"); run.Stop(); }
                    Say(L("ВЗЛЁТ ВЫПОЛНЕН – АП: КУРС, ВЫС, СКОР", "START WYKONANY – AP: KURS, WYS, PRĘDKOŚĆ"));
                }
            }
            wasTakeoff = run != null && run.TakeoffDone;
            if (run != null && run.AircraftProgramFlying) return;     // program prowadzi – okno tylko pokazuje
            if (!apOn) return;
            object m = FlightProgramRunner.AirplaneOf(v);
            if (m == null) { Say(L("НЕТ MECHJEB – АП ОТКЛ", "BRAK MECHJEBA – AP WYŁ.")); apOn = false; return; }
            if (m != apMod) TakeOver(m);
            Apply(v, m);
        }

        private void TakeOver(object ap)
        {
            if (HomeReturn.Instance != null) HomeReturn.Instance.Stop(FlightGlobals.ActiveVessel, "АП", false);
            if (apMod != null && apMod != ap) FlightProgramRunner.UserCall(apMod, this, false);
            apMod = ap; apOn = true;
            FlightProgramRunner.UserCall(ap, this, true);
        }

        private void Apply(Vessel v, object ap)
        {
            double bank = Banks[bankSel];
            FlightProgramRunner.SetF(ap, "RollLimit", bank + 5);
            FlightProgramRunner.SetF(ap, "BankAngle", bank);
            FlightProgramRunner.SetF(ap, "PitchUpLimit", 20.0);
            FlightProgramRunner.SetF(ap, "PitchDownLimit", 15.0);
            // poprzeczna: КУРС, albo СТАБ = skrzydła poziomo
            if (kurs)
            {
                FlightProgramRunner.SetF(ap, "HeadingTarget", hdgSet);
                if (!FlightProgramRunner.GetB(ap, "HeadingHoldEnabled")) FlightProgramRunner.Call(ap, "EnableHeadingHold");
            }
            else
            {
                if (FlightProgramRunner.GetB(ap, "HeadingHoldEnabled")) FlightProgramRunner.Call(ap, "DisableHeadingHold");
                FlightProgramRunner.SetF(ap, "RollTarget", 0.0);
                FlightProgramRunner.SetF(ap, "RollHoldEnabled", stab);
            }
            // podłużna: ВЫС (z ograniczeniem prędkości pionowej z zadajnika ВЕРТ), ВЕРТ, albo СТАБ = lot poziomy
            if (vys)
            {
                FlightProgramRunner.SetF(ap, "AltitudeTarget", altSet);
                FlightProgramRunner.SetF(ap, "VertSpeedTarget", Math.Max(2.0, Math.Abs(vsSet) > 0.5 ? Math.Abs(vsSet) : 10.0));
                if (!FlightProgramRunner.GetB(ap, "AltitudeHoldEnabled")) FlightProgramRunner.Call(ap, "EnableAltitudeHold");
            }
            else
            {
                if (FlightProgramRunner.GetB(ap, "AltitudeHoldEnabled")) { FlightProgramRunner.SetF(ap, "AltitudeHoldEnabled", false); }
                if (vert || stab)
                {
                    FlightProgramRunner.SetF(ap, "VertSpeedTarget", vert ? vsSet + SpeedLimiter.VsBoost(v) : 0.0);   // 1.70: + wznoszenie ogranicznika (AUTO)
                    if (!FlightProgramRunner.GetB(ap, "VertSpeedHoldEnabled")) FlightProgramRunner.Call(ap, "EnableVertSpeedHold");
                }
                else if (FlightProgramRunner.GetB(ap, "VertSpeedHoldEnabled")) FlightProgramRunner.Call(ap, "DisableVertSpeedHold");
            }
            // СКОР: automat ciągu – prędkość przyrządowa (EAS) przeliczona na prawdziwą, bo MechJeb trzyma prędkość względem ziemi
            if (skor)
            {
                double rho = Math.Max(0.05, v.atmDensity);
                FlightProgramRunner.SetF(ap, "SpeedTarget", spdSet / 3.6 * Math.Sqrt(1.225 / rho));
                if (!FlightProgramRunner.GetB(ap, "SpeedHoldEnabled")) FlightProgramRunner.Call(ap, "EnableSpeedHold");
            }
            else if (FlightProgramRunner.GetB(ap, "SpeedHoldEnabled")) FlightProgramRunner.Call(ap, "DisableSpeedHold");
        }

        /// <summary>Wyłącza wszystkie tryby autopilota i oddaje moduł MechJeba (inni użytkownicy, np. program, zostają).</summary>
        private void ApOff(bool say = true)
        {
            object ap = apMod;
            if (ap != null)
            {
                FlightProgramRunner run = FlightProgramRunner.Instance;
                if (run == null || !run.AircraftProgramFlying)
                {
                    FlightProgramRunner.Call(ap, "DisableHeadingHold");
                    FlightProgramRunner.SetF(ap, "AltitudeHoldEnabled", false);
                    FlightProgramRunner.Call(ap, "DisableVertSpeedHold");
                    FlightProgramRunner.Call(ap, "DisableSpeedHold");
                    FlightProgramRunner.SetF(ap, "RollHoldEnabled", false);
                }
                FlightProgramRunner.UserCall(ap, this, false);
            }
            apMod = null; apOn = false;
            if (say) Say(L("АП ОТКЛЮЧЕН", "AP WYŁĄCZONY"));
        }

        private void OnDestroy() { ApOff(false); if (inst == this) inst = null; }

        private void Sync(Vessel v)
        {
            hdgSet = Math.Round(Heading(v)); altSet = Math.Round(v.altitude / 10) * 10;
            spdSet = Math.Round(Ias(v) / 5) * 5; vsSet = Math.Round(v.verticalSpeed);
        }

        private static double Ias(Vessel v) { return Math.Sqrt(2 * v.dynamicPressurekPa * 1000 / 1.225) * 3.6; }

        private static double Heading(Vessel v)
        {
            Vector3d up = (v.CoMD - v.mainBody.position).normalized;
            Vector3d north = Vector3d.Exclude(up, v.mainBody.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            Vector3d f = (Vector3d)v.ReferenceTransform.up;
            return (Math.Atan2(Vector3d.Dot(f, east), Vector3d.Dot(f, north)) * 180 / Math.PI + 360) % 360;
        }

        private static void Attitude(Vessel v, out double pitch, out double roll)
        {
            Vector3d up = (v.CoMD - v.mainBody.position).normalized;
            Vector3d fwd = (Vector3d)v.ReferenceTransform.up, right = (Vector3d)v.ReferenceTransform.right;
            pitch = Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(fwd, up)))) * 180 / Math.PI;
            Vector3d rh = Vector3d.Exclude(up, right).normalized;      // prawe skrzydło w poziomie
            roll = Vector3d.Angle(right, rh) * Math.Sign(-Vector3d.Dot(right, up));   // + = przechylenie w prawo (prawe skrzydło w dół)
            if (double.IsNaN(roll)) roll = 0;
        }

        private static double ThrustPct(Vessel v)
        {
            double f = 0, mx = 0;
            foreach (Part p in v.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited) { f += e.finalThrust; mx += e.maxThrust; }
            return mx > 0 ? f / mx * 100 : 0;
        }

        // ------------------------------------------------------------------ programy

        private void StartProgram(string file, string what)
        {
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (run == null) { Say(L("НЕТ ПРОГРАММЫ ПОЛЁТА", "BRAK PROGRAMU LOTU")); return; }
            ApOff(false);
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null && v.LandedOrSplashed)
            {
                // start z ziemi: lotnisko = to, na którym samolot stoi (najbliższe, do 6 km)
                Airports.Airport near = NearestAirport(v);
                if (near == null || Airports.GreatCircleM(v.latitude, v.longitude, near.Lat, near.Lon) > Math.Max(6000, near.length))
                { Say(L("НЕ НА АЭРОДРОМЕ – ВЫБЕРИ ПОЛОСУ", "NIE NA LOTNISKU – BRAK PASA W POBLIŻU")); return; }
                if (near != Airports.Selected) Airports.Select(near);
            }
            else if (Airports.Selected == null) { Say(L("ВЫБЕРИ АЭРОДРОМ", "WYBIERZ LOTNISKO")); return; }
            if (HomeReturn.Instance != null && v != null) HomeReturn.Instance.Stop(v, "program", false);
            string r = run.BeginFile(file);
            Say(r.Length == 0 ? what : L("ОШИБКА: ", "BŁĄD: ") + r);
            // 1.68: program z profilem, który ma klapy – klapy AUTO (ręczny wybór wyłącza je do ponownego włączenia)
            FlapsControl fc = FlapsControl.Instance;
            if (r.Length == 0 && fc != null && fc.HasFlaps && fc.HasAutoCfg && fc.CurrentMode != FlapsControl.Mode.Auto) { fc.SetAuto(true, "start programu"); Save(); }
        }

        private void AllOff()
        {
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (run != null && (run.Active || run.AircraftProgramFlying)) run.Stop();
            if (HomeReturn.Instance != null) HomeReturn.Instance.Stop(FlightGlobals.ActiveVessel, "ОТКЛ");
            ApOff(false);
            stab = kurs = vys = skor = vert = false;
            Say(L("ВСЁ ОТКЛЮЧЕНО – РУЧНОЕ УПРАВЛЕНИЕ", "WSZYSTKO WYŁĄCZONE – STEROWANIE RĘCZNE"));
        }

        // ------------------------------------------------------------------ GUI

        private void OnGUI()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!Show || v == null) return;
            if (P.Minimized) return;                     // 1.71: zwinięte do paska (WindowTray)
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            TelemetryWindow.EnsureSkin();
            P.Scale = scale;
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            P.Moved(GUI.Window(WindowId, P.Place(W, H), DrawWindow, "", GUIStyle.none));
            FlapSettingsGUI();
            GUI.matrix = old;
        }

        /// <summary>Przeciąganie uchwytu w prawym dolnym rogu zmienia skalę okna (lewy górny róg zostaje w miejscu).</summary>
        private void Resize()
        {
            if (!resizing) return;
            if (!Input.GetMouseButton(0)) { resizing = false; Save(); return; }
            float left = P.Rect.x * scale, top = P.Rect.y * scale;
            float mx = Input.mousePosition.x, my = Screen.height - Input.mousePosition.y;
            float ns = Mathf.Clamp(Math.Max((mx - left) / W, (my - top) / H), MinScale, MaxScale);
            scale = ns; P.Scale = ns;
            P.Rect.x = left / ns; P.Rect.y = top / ns;
        }

        private void DrawWindow(int id)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            if (!PanelArt.Ok || PanelArt.Tex("bg_ap105") == null)
            {
                Ap28Skin.Fill(new Rect(0, 0, W, 60), new Color(0.1f, 0.1f, 0.1f, 0.95f));
                GUI.Label(new Rect(10, 10, W - 20, 40), "АП-105: brak grafiki PluginData/Panels/bg_ap105.png " + (PanelArt.Error ?? ""));
                if (GUI.Button(new Rect(W - 30, 5, 22, 18), "X")) Show = false;
                GUI.DragWindow(); return;
            }
            FlightProgramRunner run = FlightProgramRunner.Instance;
            bool prog = run != null && run.AircraftProgramFlying;
            object ap = FlightProgramRunner.AirplaneOf(v);
            PanelArt.Sprite("bg_ap105", new Rect(0, 0, W, H));
            if (Ap28Skin.Rock(new Rect(W - 26, 2, 18, 14), "X", false)) Show = false;
            if (Ap28Skin.Rock(new Rect(W - 56, 2, 26, 14), Ru ? "PL" : "RU", false)) { lang = Ru ? "pl" : "ru"; Save(); }

            double ias = Ias(v), alt = v.altitude, vs = v.verticalSpeed, hdg = Heading(v), pitch, roll;
            Attitude(v, out pitch, out roll);
            Instruments(v, ias, alt, vs, hdg, pitch, roll);

            // ---- АВТОПИЛОТ
            bool engaged = apOn || prog;
            if (PanelArt.RoundButton(new Vector2(560, 80), 40, false, ap != null && !prog))
            {
                if (apOn) ApOff();
                else
                {
                    Sync(v);
                    if (!stab && !kurs && !vys && !skor && !vert) { stab = true; }
                    TakeOver(ap);
                    Say(L("АП ВКЛЮЧЕН", "AP WŁĄCZONY"));
                }
            }
            PanelArt.Lamp(new Vector2(650, 70), 22, "green", engaged);
            PanelArt.Lamp(new Vector2(710, 70), 22, "amber", ap != null);
            bool[] modes = { stab, kurs, vys, skor, vert };
            bool[] live = ModeLamps(ap, prog, modes);
            for (int i = 0; i < 5; i++)
            {
                PanelArt.Lamp(new Vector2(ModeX[i], 134), 12, "green", live[i]);
                if (PanelArt.RoundButton(new Vector2(ModeX[i], ModeY), 26, false, !prog)) ToggleMode(v, ap, i);
            }

            // ---- ПРОГРАММА
            bool landed = v.LandedOrSplashed;
            bool pTake = run != null && run.PatternTakeoffOnly, pCirc = run != null && run.PatternOn && !run.PatternTakeoffOnly, pApp = run != null && run.ApproachOn;
            PanelArt.Lamp(new Vector2(ProgX[0], 244), 14, "amber", pTake);
            PanelArt.Lamp(new Vector2(ProgX[1], 244), 14, "amber", pCirc);
            PanelArt.Lamp(new Vector2(ProgX[2], 244), 14, "amber", pApp);
            if (PanelArt.RoundButton(new Vector2(ProgX[0], ProgY), 32, false, landed && !prog))
                StartProgram(progTakeoff, L("ВЗЛЁТ: РАЗБЕГ", "START: ROZBIEG"));
            if (PanelArt.RoundButton(new Vector2(ProgX[1], ProgY), 32, false, !prog))
                StartProgram(landed ? progCircuit : progJoin, landed ? L("КРУГ: ВЗЛЁТ, КРУГ, ПОСАДКА", "KRĄG: START, KRĄG, LĄDOWANIE") : L("КРУГ: ВХОД В КРУГ", "KRĄG: DOŁĄCZENIE"));
            if (PanelArt.RoundButton(new Vector2(ProgX[2], ProgY), 32, false, !landed && !prog))
                StartProgram(progJoin, L("ЗАХОД НА ПОСАДКУ", "ZAJŚCIE DO LĄDOWANIA"));
            // 1.69: ДОМОЙ – powrót na wybrane lotnisko i krążenie, także po przełączeniu na inny statek
            HomeReturn hr = HomeReturn.Instance;
            bool homeOn = hr != null && hr.Active(v);
            Vessel homeOther = hr != null && !homeOn ? hr.FirstVessel : null;      // inny statek wraca (siedzimy w MiG-u)
            PanelArt.Lamp(new Vector2(ProgX[3], 244), 14, "amber", homeOn || homeOther != null);
            if (PanelArt.RoundButton(new Vector2(ProgX[3], ProgY), 32, false, hr != null && (!landed || homeOther != null)))
            {
                if (homeOn) { hr.Stop(v, "przycisk ДОМОЙ"); Say(L("ДОМОЙ ОТКЛ", "POWRÓT WYŁ")); }
                else if (homeOther != null)
                {
                    // z innego statku: przełączenie na wracający samolot (klawisze [ ] też działają)
                    if (homeOther.loaded) { hr.RequestSwitch(homeOther); Say(L("ПЕРЕКЛЮЧЕНИЕ: ", "PRZEŁĄCZENIE: ") + homeOther.vesselName); }
                    else Say(L("САМОЛЁТ ВНЕ ЗОНЫ", "SAMOLOT POZA ZASIĘGIEM"));
                }
                else
                {
                    if (run != null && (run.Active || run.AircraftProgramFlying)) run.Stop();
                    ApOff(false); stab = kurs = vys = skor = vert = false;
                    string e = hr.Begin(v, Airports.Selected);
                    if (e.Length > 0) Say(e);
                    else
                    {
                        // 1.69: od razu na najbliższy inny statek (odczepiony MiG-105) – w atmosferze gra nie pozwala przez mapę
                        string diag;
                        Vessel other = HomeReturn.NearestOther(v, 25000, out diag);
                        FlightLogger.Event("ДОМОЙ: kandydaci do przełączenia: " + diag);
                        if (other != null)
                        {
                            FlightLogger.Event("ДОМОЙ: przełączenie na " + other.vesselName + " (" + (Vector3d.Distance(other.CoMD, v.CoMD)).ToString("0", Inv) + " m)");
                            hr.RequestSwitch(other);
                            ScreenMessages.PostScreenMessage(v.vesselName + L(" ЛЕТИТ ДОМОЙ – ПЕРЕКЛЮЧЕНИЕ НА ", " WRACA NA LOTNISKO – PRZEŁĄCZAM NA ") + other.vesselName, 6f, ScreenMessageStyle.UPPER_CENTER, Color.green);
                        }
                        else { Say(L("ДОМОЙ: НЕТ ДРУГОГО СТАТКА РЯДОМ", "POWRÓT: BRAK INNEGO STATKU OBOK – ODCZEP NAJPIERW")); ScreenMessages.PostScreenMessage("ДОМОЙ: " + diag, 8f, ScreenMessageStyle.UPPER_CENTER, Color.yellow); }
                    }
                }
            }
            if (PanelArt.RoundButton(new Vector2(715, ProgY), 34, true)) AllOff();

            // ---- ОГРАН. КРЕНА
            for (int i = 0; i < Banks.Length; i++)
            {
                bool hit = PanelArt.Lamp(new Vector2(BankX[i], 356), 12, "amber", bankSel == i, true);
                if (hit || PanelArt.Hit(new Rect(BankX[i] - 18, 368, 36, 16))) { bankSel = i; Save(); }
            }

            // ---- ЗАДАТЧИКИ
            Setter(0, ((int)Math.Round(hdgSet) % 360).ToString("000", Inv), Heading(v).ToString("000", Inv) + "°", 1, ref hdgSet, 0, 360, true);
            Setter(1, Math.Max(0, Math.Min(99999, altSet)).ToString("00000", Inv), alt.ToString("0", Inv) + " " + L("М", "M"), 10, ref altSet, 0, 99990, false);
            Setter(2, Math.Max(0, Math.Min(999, spdSet)).ToString("000", Inv), ias.ToString("0", Inv) + " " + L("КМ/Ч", "KM/H"), 5, ref spdSet, 0, 990, false);
            Setter(3, (vsSet >= 0 ? "+" : "-") + Math.Min(99, Math.Abs(vsSet)).ToString("00", Inv), vs.ToString("+0;-0", Inv) + " " + L("М/С", "M/S"), 1, ref vsSet, -50, 50, false);
            if (PanelArt.RoundButton(new Vector2(710, 466), 28)) { Sync(v); Say(L("ЗАДАТЧИКИ = ТЕКУЩИЕ", "ZADAJNIKI = BIEŻĄCE")); }
            if (!Input.GetMouseButton(0)) repKey = -1;

            // ---- wyświetlacz
            string l1, l2;
            if (prog)
            {
                l1 = (pTake ? L("ПРОГРАММА ВЗЛЁТ", "PROGRAM START") : pCirc ? L("ПРОГРАММА КРУГ", "PROGRAM KRĄG") : L("ПРОГРАММА ПОСАДКА", "PROGRAM LĄDOWANIE")) +
                     "   " + L("КРЕН ", "PRZECH. ") + Math.Abs(roll).ToString("0", Inv) + "°" + (run.StallLevel > 0 ? L("   СВАЛИВАНИЕ!", "   PRZECIĄGNIĘCIE!") : "");
                l2 = run.ApproachInfo;
            }
            else
            {
                l1 = apOn ? L("АП ВКЛ", "AP WŁ") + (stab ? L("  СТАБ", "  STAB") : "") + (kurs ? L("  КУРС ", "  KURS ") + ((int)hdgSet % 360).ToString("000", Inv) : "") +
                            (vys ? L("  ВЫС ", "  WYS ") + altSet.ToString("0", Inv) : "") + (vert && !vys ? L("  ВЕРТ ", "  PION ") + vsSet.ToString("+0;-0", Inv) : "") +
                            (skor ? L("  СКОР ", "  PRĘDK ") + spdSet.ToString("0", Inv) : "") + L("  КРЕН МАКС ", "  PRZECH MAKS ") + Banks[bankSel] + "°"
                          : ap == null ? L("НЕТ MECHJEB – АП НЕДОСТУПЕН", "BRAK MECHJEBA – AP NIEDOSTĘPNY") : L("АП ОТКЛ – РУЧНОЕ УПРАВЛЕНИЕ", "AP WYŁ – STEROWANIE RĘCZNE");
                l2 = Time.realtimeSinceStartup - msgT < 8 && msg.Length > 0 ? msg :
                     L("V ", "V ") + ias.ToString("0", Inv) + L(" КМ/Ч  H ", " KM/H  H ") + alt.ToString("0", Inv) + L(" М  VY ", " M  VY ") + vs.ToString("+0.0;-0.0", Inv) + L(" М/С  ТЯГА ", " M/S  CIĄG ") + ThrustPct(v).ToString("0", Inv) + "%";
            }
            if (!prog && HomeReturn.Instance != null && HomeReturn.Instance.AnyActive && !(Time.realtimeSinceStartup - msgT < 8 && msg.Length > 0))
                l2 = L("ДОМОЙ: ", "POWRÓT: ") + HomeReturn.Instance.Status(v);
            FlapsControl fcw = FlapsControl.Instance;
            if (fcw != null && fcw.Warning.Length > 0 && !(Time.realtimeSinceStartup - msgT < 8 && msg.Length > 0)) l2 = fcw.Warning;
            PanelArt.Status(new Rect(30, 745, 700, 44), Fit(l1.ToUpperInvariant(), 13, 680), Fit((l2 ?? "").ToUpperInvariant(), 13, 680));
            Selectors(v, prog);
            Flaps(v);
            Limiter(v);
            Rect grip = new Rect(W - 24, H - 24, 20, 20);
            if (SovietSkin.Grip != null) GUI.DrawTexture(grip, SovietSkin.Grip);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && grip.Contains(Event.current.mousePosition))
            { resizing = true; Event.current.Use(); }
            P.MinButton(W);                  // 1.71: zwinięcie do paska okien
            GUI.DragWindow(new Rect(0, 0, W, 10));
        }

        private static readonly Color Amber = new Color(1f, 0.68f, 0.13f);

        private static List<Airports.Airport> SortedAirports(Vessel v)
        {
            if (!airportsLoaded || Airports.List.Count == 0) { Airports.Refresh(); airportsLoaded = true; }
            var l = new List<Airports.Airport>(Airports.List);
            if (v != null) l.Sort((a, b) => Airports.GreatCircleM(v.latitude, v.longitude, a.Lat, a.Lon).CompareTo(Airports.GreatCircleM(v.latitude, v.longitude, b.Lat, b.Lon)));
            return l;
        }

        private static Airports.Airport NearestAirport(Vessel v)
        {
            List<Airports.Airport> l = SortedAirports(v);
            return l.Count > 0 ? l[0] : null;
        }

        /// <summary>1.67: wybór samolotu (АВТО = rozpoznanie po nazwie statku/częściach, inaczej szacunek) i lotniska.</summary>
        private void Selectors(Vessel v, bool prog)
        {
            // --- САМОЛЁТ
            VehicleProfile cur = VehicleProfile.ForVessel(v);
            string vt = VehicleProfile.Selected == null ? L("АВТО: ", "AUTO: ") + (cur.file.Length > 0 ? cur.name : L("ОЦЕНКА", "SZACUNEK")) : cur.name;
            PanelArt.Text(38, 559, Fit(vt.Replace('_', ' ').ToUpperInvariant(), 12, 206), 12, Amber, 0, 1.2f);
            int n = VehicleProfile.List.Count, idx = VehicleProfile.Selected == null ? -1 : VehicleProfile.List.IndexOf(VehicleProfile.Selected);
            int step = 0;
            if (Ap28Skin.Rock(new Rect(256, 555, 20, 22), "◄", false)) step = -1;
            if (Ap28Skin.Rock(new Rect(278, 555, 20, 22), "►", false)) step = 1;
            if (step != 0 && !prog)
            {
                idx += step;                                    // −1 = АВТО, potem profile z plików
                if (idx < -1) idx = n - 1; if (idx >= n) idx = -1;
                vehSel = idx < 0 ? "" : VehicleProfile.List[idx].name;
                VehicleProfile.Selected = idx < 0 ? null : VehicleProfile.List[idx];
                Save();
                Say(idx < 0 ? L("САМОЛЁТ: АВТО", "SAMOLOT: AUTO") : L("САМОЛЁТ: ", "SAMOLOT: ") + vehSel);
            }
            PanelArt.Lamp(new Vector2(325, 552), 8, "green", VehicleProfile.Selected == null);
            if (PanelArt.RoundButton(new Vector2(325, 568), 20, false, !prog)) { vehSel = ""; VehicleProfile.Selected = null; Save(); Say(L("САМОЛЁТ: АВТО", "SAMOLOT: AUTO")); }
            if (PanelArt.RoundButton(new Vector2(368, 568), 20, false, !prog))
            {
                if (cur.file.Length > 0) Say(L("ПРОФИЛЬ УЖЕ ЕСТЬ: ", "PROFIL JUŻ JEST: ") + cur.file);
                else
                {
                    string r = VehicleProfile.WriteFile(v, cur);
                    Say(r.StartsWith("!") ? r.Substring(1) : L("ПРОФИЛЬ ЗАПИСАН: ", "ZAPISANO PROFIL: ") + System.IO.Path.GetFileName(r));
                    FlightLogger.Event("АП-105: profil samolotu – " + (r.StartsWith("!") ? r.Substring(1) : r) + " (" + cur.estimateInfo + ")");
                }
            }
            // --- АЭРОДРОМ
            List<Airports.Airport> al = SortedAirports(v);
            Airports.Airport sel = Airports.Selected;
            string at = sel == null ? L("НЕ ВЫБРАН", "NIE WYBRANO") :
                        sel.name + "  " + (Airports.GreatCircleM(v.latitude, v.longitude, sel.Lat, sel.Lon) / 1000).ToString("0", Inv) + L(" КМ", " KM");
            PanelArt.Text(413, 559, Fit(at.ToUpperInvariant(), 12, 236), 12, Amber, 0, 1.2f);
            int ai = sel != null ? al.IndexOf(sel) : -1, astep = 0;
            if (Ap28Skin.Rock(new Rect(661, 555, 20, 22), "◄", false)) astep = -1;
            if (Ap28Skin.Rock(new Rect(683, 555, 20, 22), "►", false)) astep = 1;
            if (astep != 0 && al.Count > 0 && !prog)
            {
                ai = ai < 0 ? 0 : (ai + astep + al.Count) % al.Count;
                Airports.Select(al[ai]); Say(L("АЭРОДРОМ: ", "LOTNISKO: ") + al[ai].name);
            }
            if (PanelArt.RoundButton(new Vector2(728, 568), 20, false, !prog && al.Count > 0))
            { Airports.Select(al[0]); Say(L("БЛИЖАЙШИЙ: ", "NAJBLIŻSZE: ") + al[0].name); }
        }

        // współrzędne bloku ЗАКРЫЛКИ / РЕВЕРС – jak w bake_ap105.py
        private static readonly float[] FlapX = { 294, 328, 362 };
        private const float FlapY = 636, FlapAutoX = 410, MoveLampX = 252, RevX = 680, RevLampX = 714, FlapSetX = 466;
        private bool flapSetOpen;

        /// <summary>1.68: klapy 0/15/30 (z profilu) + AUTO, wskaźnik faktycznego wychylenia i lampka ruchu; rewers z blokadą w powietrzu.</summary>
        private void Flaps(Vessel v)
        {
            FlapsControl fc = FlapsControl.Instance;
            bool has = fc != null && fc.HasFlaps;
            double[] pos = fc != null ? fc.Positions : new double[] { 0, 15, 30 };
            Color dimC = new Color(0.75f, 0.78f, 0.72f, 0.9f);
            string ft = !has ? L("НЕТ ЗАКРЫЛКОВ", "BRAK KLAP")
                      : fc.Actual.ToString("0.0", Inv) + "°/" + fc.Selected.ToString("0", Inv) + "°  " +
                        (fc.CurrentMode == FlapsControl.Mode.Auto ? Faza(fc.PhaseName) : fc.CurrentMode == FlapsControl.Mode.Hold ? L("РУЧН.", "RĘCZ.") : L("КЛАВ.", "KLAW."));
            PanelArt.Text(38, 627, Fit(ft.ToUpperInvariant(), 12, 136), 12, Amber, 0, 1.2f);
            // 1.68.2: dowolny kąt co 5° (ręcznie – AUTO wyłączone)
            int fst = 0;
            if (Ap28Skin.Rock(new Rect(187, 625, 20, 22), "▼", false)) fst = -1;
            if (Ap28Skin.Rock(new Rect(209, 625, 20, 22), "▲", false)) fst = 1;
            if (fst != 0 && has)
            {
                double baseA = fc.CurrentMode == FlapsControl.Mode.Off ? fc.Actual : fc.Selected;
                double na = Math.Max(0, Math.Min(fc.MaxAngle, Math.Round(baseA / 5) * 5 + 5 * fst));
                fc.Press(na); Save();
                Say(L("ЗАКРЫЛКИ ", "KLAPY ") + na.ToString("0", Inv) + L("° – АВТО ОТКЛ", "° – AUTO WYŁ"));
            }
            PanelArt.Lamp(new Vector2(MoveLampX, FlapY), 14, "amber", has && fc.Moving);
            for (int i = 0; i < FlapX.Length; i++)
            {
                bool ok = has && i < pos.Length;
                if (i < pos.Length)
                {
                    bool on = has && fc.CurrentMode != FlapsControl.Mode.Off && Math.Abs(fc.Selected - pos[i]) < 0.5;
                    string t = pos[i].ToString("0", Inv);
                    PanelArt.Text(FlapX[i] - PanelArt.TextWidth(t, 10, 1.2f) / 2, 612, t, 10, on ? Amber : dimC, 0, 1.2f);
                }
                if (PanelArt.RoundButton(new Vector2(FlapX[i], FlapY), 24, false, ok)) { fc.Press(pos[i]); Save(); Say(L("ЗАКРЫЛКИ ", "KLAPY ") + pos[i].ToString("0", Inv) + L("° – АВТО ОТКЛ", "° – AUTO WYŁ")); }
            }
            bool autoOk = has && fc.HasAutoCfg;
            if (PanelArt.RoundButton(new Vector2(FlapAutoX, FlapY), 24, false, autoOk))
            {
                if (fc.CurrentMode == FlapsControl.Mode.Auto) { fc.SetAuto(false); Say(L("ЗАКРЫЛКИ: АВТО ОТКЛ", "KLAPY: AUTO WYŁ")); }
                else { fc.SetAuto(true, "przycisk"); if (fc.CurrentMode == FlapsControl.Mode.Auto) Say(L("ЗАКРЫЛКИ: АВТО", "KLAPY: AUTO")); }
                Save();
            }
            PanelArt.Lamp(new Vector2(FlapAutoX + 22, FlapY), 10, "green", autoOk && fc.CurrentMode == FlapsControl.Mode.Auto);
            if (PanelArt.RoundButton(new Vector2(FlapSetX, FlapY), 24, false, has)) flapSetOpen = !flapSetOpen;
            // --- РЕВЕРС
            bool rh = fc != null && fc.HasReverse;
            string rt = !rh ? L("НЕТ", "BRAK") :
                        fc.ReverseState == FlapsControl.Rev.Engage ? (fc.ReverseWaitsFlaps ? L("ЖДУ ЗАКРЫЛКИ", "CZEKA NA KLAPY") : L("ВКЛЮЧЕНИЕ", "WŁĄCZANIE")) :
                        fc.ReverseState == FlapsControl.Rev.Active ? L("ТОРМОЖЕНИЕ", "HAMOWANIE") :
                        fc.ReverseState == FlapsControl.Rev.Release ? L("ВЫКЛЮЧЕНИЕ", "WYŁĄCZANIE") :
                        !v.Landed ? L("БЛОК В ВОЗДУХЕ", "BLOKADA W LOCIE") : fc.ReverseOut ? L("ВКЛ (ВРУЧН.)", "WŁ (RĘCZNIE)") : L("ОТКЛ", "WYŁ");
            PanelArt.Text(513, 627, Fit(rt, 12, 126), 12, Amber, 0, 1.2f);
            if (PanelArt.RoundButton(new Vector2(RevX, FlapY), 24, false, rh)) fc.ReversePress();
            PanelArt.Lamp(new Vector2(RevLampX, FlapY), 12, "amber", rh && (fc.ReverseOut || fc.ReverseState != FlapsControl.Rev.Idle));
        }

        // 1.70: ОГРАНИЧЕНИЕ СКОРОСТИ – współrzędne jak w bake_ap105.py (LIM_X, LIM_LAMP, BYP_X, LIM_Y)
        private static readonly float[] LimX = { 406, 450, 494 };
        private const float LimLampX = 548, BypX = 630, LimY = 706;

        /// <summary>Wskaźnik ogranicznika prędkości: q/qMax, V/Vmax na tej wysokości, najmniejsza wysokość dla obecnej prędkości
        /// (albo co robi AUTO), tryby ВЫКЛ/ИНД/АВТО, lampka przekroczenia (miga przy przekroczeniu), obejście z odliczaniem.</summary>
        private void Limiter(Vessel v)
        {
            SpeedLimiter sl = SpeedLimiter.Instance;
            if (sl == null) return;
            SpeedLimitLogic lg = sl.L;
            SpeedLimiter.Mode md = SpeedLimiter.CurrentMode;
            string t;
            if (md == SpeedLimiter.Mode.Off) t = L("ОТКЛ", "WYŁ") + "   Q " + sl.Q.ToString("0", Inv) + L(" КПА", " KPA");
            else if (!sl.HasAtm || v.Landed) t = "Q " + sl.Q.ToString("0", Inv) + "/" + sl.QMax.ToString("0", Inv) + L(" КПА", " KPA") + "   " + (v.Landed ? L("НА ЗЕМЛЕ", "NA ZIEMI") : L("ВНЕ АТМОСФЕРЫ", "POZA ATMOSFERĄ"));
            else
            {
                t = "Q " + sl.Q.ToString("0", Inv) + "/" + sl.QMax.ToString("0", Inv) + "  V " + sl.Vtas.ToString("0", Inv) + "/" + (double.IsInfinity(sl.Vmax) ? "-" : sl.Vmax.ToString("0", Inv)) + L(" М/С", " M/S");
                if (lg.Acting && (lg.Capping || lg.VsBoost > 0.5))
                    t += L("  АВТО: ", "  AUTO: ") + (lg.VsBoost > 0.5 ? "VY+" + lg.VsBoost.ToString("0", Inv) + " " : "") + (lg.Capping ? L("ТЯГА ", "CIĄG ") + (lg.Cap * 100).ToString("0", Inv) + "%" : "");
                else if (!double.IsNaN(sl.HMin) && sl.HMin > 0) t += L("  HМИН ", "  HMIN ") + (sl.HMin / 1000).ToString("0.0", Inv) + L(" КМ", " KM");
                if (sl.TempPct > lg.cfg.tempMax - 10) t += L("  ТЕМП ", "  TEMP ") + sl.TempPct.ToString("0", Inv) + "%";
            }
            Color col = md == SpeedLimiter.Mode.Off ? new Color(0.75f, 0.78f, 0.72f, 0.9f) : lg.State >= SpeedLimitLogic.St.Over ? new Color(1f, 0.35f, 0.25f, 1f) : Amber;
            PanelArt.Text(38, 697, Fit(t.ToUpperInvariant(), 12, 326), 12, col, 0, 1.2f);
            SpeedLimiter.Mode[] modes = { SpeedLimiter.Mode.Off, SpeedLimiter.Mode.Ind, SpeedLimiter.Mode.Auto };
            string[] names = { L("ОГРАНИЧИТЕЛЬ ОТКЛ", "OGRANICZNIK WYŁ"), L("ОГРАНИЧИТЕЛЬ: ИНДИКАЦИЯ", "OGRANICZNIK: WSKAŹNIK"), L("ОГРАНИЧИТЕЛЬ: АВТО", "OGRANICZNIK: AUTO") };
            for (int i = 0; i < 3; i++)
            {
                if (PanelArt.RoundButton(new Vector2(LimX[i], LimY), 24)) { SpeedLimiter.SetMode(modes[i]); Save(); Say(names[i]); }
                PanelArt.Lamp(new Vector2(LimX[i] + 17, LimY + 10), 8, "green", md == modes[i]);
            }
            bool warn = md != SpeedLimiter.Mode.Off && lg.State >= SpeedLimitLogic.St.Warn;
            bool over = md != SpeedLimiter.Mode.Off && lg.State >= SpeedLimitLogic.St.Over;
            bool blink = (Time.realtimeSinceStartup * 3f) % 1f < 0.5f;
            PanelArt.Lamp(new Vector2(LimLampX, LimY), 18, "amber", over ? blink : warn);
            if (PanelArt.RoundButton(new Vector2(BypX, LimY), 26, true)) { sl.PressBypass(); Say(sl.Bypass ? L("ОБХОД ОГРАНИЧИТЕЛЯ", "OBEJŚCIE OGRANICZNIKA") : L("ОБХОД ОТКЛ", "OBEJŚCIE WYŁ")); }
            PanelArt.Lamp(new Vector2(BypX + 32, LimY), 14, "amber", sl.Bypass);
            if (sl.Bypass) PanelArt.Text(BypX + 46, 700, sl.BypassLeft.ToString("0", Inv) + L(" С", " S"), 11, Amber, 0, 1.2f);
        }

        private string Faza(string ph)
        {
            switch (ph)
            {
                case "ZIEMIA": return L("ВЗЛЁТ", "START");
                case "WZNOSZENIE": return L("НАБОР", "WZNOSZENIE");
                case "PRZELOT": return L("ПОЛЁТ", "PRZELOT");
                case "PODEJŚCIE": return L("ЗАХОД", "PODEJŚCIE");
                case "DOBIEG": return L("ПРОБЕГ", "DOBIEG");
            }
            return ph;
        }

        private static string Fit(string s, float size, float w)
        {
            if (PanelArt.TextWidth(s, size, 1.2f) <= w) return s;
            while (s.Length > 4 && PanelArt.TextWidth(s + "…", size, 1.2f) > w) s = s.Substring(0, s.Length - 1);
            return s + "…";
        }

        /// <summary>Lampki trybów: przy programie – co naprawdę włączone w MechJebie, inaczej – wybrane tryby.</summary>
        private bool[] ModeLamps(object ap, bool prog, bool[] modes)
        {
            if (!prog || ap == null) return apOn ? modes : new bool[5];
            bool hh = FlightProgramRunner.GetB(ap, "HeadingHoldEnabled"), ah = FlightProgramRunner.GetB(ap, "AltitudeHoldEnabled");
            bool vh = FlightProgramRunner.GetB(ap, "VertSpeedHoldEnabled"), sh = FlightProgramRunner.GetB(ap, "SpeedHoldEnabled");
            return new[] { false, hh, ah, sh, vh && !ah };
        }

        private void ToggleMode(Vessel v, object ap, int i)
        {
            if (ap == null) { Say(L("НЕТ MECHJEB", "BRAK MECHJEBA")); return; }
            switch (i)
            {
                case 0: stab = !stab; if (stab) { vsSet = 0; } break;
                case 1: kurs = !kurs; if (kurs && !apOn) hdgSet = Math.Round(Heading(v)); break;
                case 2: vys = !vys; if (vys) { vert = false; if (!apOn) altSet = Math.Round(v.altitude / 10) * 10; } break;
                case 3: skor = !skor; if (skor && !apOn) spdSet = Math.Round(Ias(v) / 5) * 5; break;
                case 4: vert = !vert; if (vert) { vys = false; if (!apOn) vsSet = Math.Round(v.verticalSpeed); } break;
            }
            bool any = stab || kurs || vys || skor || vert;
            if (any && !apOn) { TakeOver(ap); Say(L("АП ВКЛЮЧЕН", "AP WŁĄCZONY")); }
            else if (!any && apOn) ApOff();
        }

        /// <summary>Zadajnik: licznik, ▲▼ (trzymane – coraz szybciej), pod spodem wartość bieżąca.</summary>
        private void Setter(int k, string digits, string now, double step, ref double val, double lo, double hi, bool wrap)
        {
            float x = SetX[k];
            float w = PanelArt.Counter(x, SetY, digits, true);
            Rect up = new Rect(x + w + 10, SetY - 2, 22, 16), dn = new Rect(x + w + 10, SetY + 18, 22, 16);
            int dir = 0;
            if (Ap28Skin.Rock(up, "▲", true)) dir = 1;
            if (Ap28Skin.Rock(dn, "▼", true)) dir = -1;
            if (dir != 0 && Event.current.type == EventType.Repaint)
            {
                float now0 = Time.realtimeSinceStartup;
                int key = k * 2 + (dir > 0 ? 1 : 0);
                double mult = 1;
                bool fire = false;
                if (repKey != key) { repKey = key; repT = now0 + 0.45f; repStart = now0; fire = true; }
                else if (now0 >= repT) { fire = true; repT = now0 + 0.07f; mult = now0 - repStart > 2.5f ? 10 : 1; }   // trzymane dłużej – 10× szybciej
                if (fire)
                {
                    val += dir * step * mult;
                    if (wrap) val = (val % 360 + 360) % 360; else val = Math.Max(lo, Math.Min(hi, val));
                }
            }
            PanelArt.Text(x + 2, SetY + 50, L("ТЕК. ", "TERAZ ") + now, 9, new Color(0.75f, 0.78f, 0.72f, 0.9f), 0, 1.2f);
        }

        // ------------------------------------------------------------------ przyrządy

        private static readonly Color Needle = new Color(0.95f, 0.94f, 0.9f), Orange = new Color(0.94f, 0.63f, 0.13f);
        private static readonly Color Sky = new Color(0.24f, 0.50f, 0.77f), Ground = new Color(0.47f, 0.29f, 0.15f);

        private static void Hand(Vector2 c, float ang, float r, float w = 2.4f, float tail = 10f, Color? col = null)
        {
            float a = ang * Mathf.Deg2Rad;
            Vector2 d = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
            Draw.Line(c - d * tail, c + d * r, col ?? Needle, w);
            Draw.Fill(new Rect(c.x - 3, c.y - 3, 6, 6), new Color(0.12f, 0.12f, 0.12f));
        }

        private void Instruments(Vessel v, double ias, double alt, double vs, double hdg, double pitch, double roll)
        {
            // УС
            Vector2 cu = new Vector2(85, 112);
            PanelArt.SpriteAt("ap105_us", cu);
            Bug(cu, (float)(-150 + Math.Max(0, Math.Min(800, spdSet)) / 800 * 300), 66);
            Hand(cu, (float)(-150 + Math.Max(0, Math.Min(830, ias)) / 800 * 300), 56);
            // АГД
            Vector2 ca = new Vector2(240, 112);
            Horizon(ca, 58, pitch, roll);
            PanelArt.SpriteAt("ap105_agbez", ca);
            Draw.Line(ca + new Vector2(-36, 0), ca + new Vector2(-12, 0), Orange, 3f);
            Draw.Line(ca + new Vector2(12, 0), ca + new Vector2(36, 0), Orange, 3f);
            Draw.Line(ca + new Vector2(-12, 0), ca + new Vector2(0, 6), Orange, 3f);
            Draw.Line(ca + new Vector2(0, 6), ca + new Vector2(12, 0), Orange, 3f);
            // ВД-10
            Vector2 cv = new Vector2(395, 112);
            PanelArt.SpriteAt("ap105_vd", cv);
            Bug(cv, (float)(Math.Max(0, altSet) % 1000 / 1000 * 360), 66);
            Hand(cv, (float)(Math.Max(0, alt) / 10000 * 360), 34, 4.5f, 6);
            Hand(cv, (float)(Math.Max(0, alt) % 1000 / 1000 * 360), 56);
            // ВАР (0 na lewo, wznoszenie w górę)
            Vector2 cw = new Vector2(85, 300);
            PanelArt.SpriteAt("ap105_var", cw);
            double k = Math.Min(30, Math.Abs(vs)), g = k <= 10 ? k / 10 * 90 : 90 + (k - 10) / 20 * 70;
            Hand(cw, (float)(-90 + (vs >= 0 ? g : -g)), 50);
            // ПНП: róża obraca się, indeks kursu zadanego na róży
            Vector2 cp = new Vector2(240, 300);
            Matrix4x4 m0 = GUI.matrix;
            Draw.RotateAround((float)-hdg, cp);
            PanelArt.SpriteAt("ap105_card", cp);
            GUI.matrix = m0;
            GUI.matrix = m0;
            Bug(cp, (float)(hdgSet - hdg), 59);
            PanelArt.SpriteAt("ap105_pnp", cp);
            // ОБОРОТЫ (ciąg silnika w % – w KSP silnik nie ma obrotów)
            Vector2 co = new Vector2(395, 300);
            PanelArt.SpriteAt("ap105_ob", co);
            Hand(co, (float)(-135 + Math.Min(110, ThrustPct(v)) / 110 * 270), 50);

            // klik w tarczę: УС – prędkość zadana, ВД – setki metrów zadanej wysokości, ПНП – kurs zadany
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                float a;
                if (DialClick(cu, 66, e.mousePosition, out a)) { spdSet = Math.Round(Math.Max(0, Math.Min(800, (a + 150) / 300 * 800)) / 5) * 5; e.Use(); }
                else if (DialClick(cv, 66, e.mousePosition, out a)) { altSet = Math.Floor(Math.Max(0, altSet) / 1000) * 1000 + Math.Round(Mod(a, 360) / 360 * 1000 / 10) * 10; e.Use(); }
                else if (DialClick(cp, 70, e.mousePosition, out a)) { hdgSet = Math.Round(Mod(hdg + a, 360)) % 360; e.Use(); }
            }
        }

        private static double Mod(double x, double m) { return ((x % m) + m) % m; }

        /// <summary>Klik w pierścień tarczy (poza osią): kąt od góry zgodnie z ruchem wskazówek [−180, 180].</summary>
        private static bool DialClick(Vector2 c, float r, Vector2 m, out float ang)
        {
            Vector2 d = m - c; ang = Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg;
            return d.magnitude > r * 0.35f && d.magnitude < r + 4;
        }

        /// <summary>Indeks wartości zadanej: pomarańczowy trójkąt na brzegu tarczy, wierzchołkiem do środka.</summary>
        private static void Bug(Vector2 c, float ang, float r)
        {
            float a = ang * Mathf.Deg2Rad;
            Vector2 d = new Vector2(Mathf.Sin(a), -Mathf.Cos(a)), n = new Vector2(-d.y, d.x);
            Vector2 tip = c + d * (r - 9), b1 = c + d * (r + 1) + n * 6, b2 = c + d * (r + 1) - n * 6;
            for (int i = 0; i <= 8; i++)
            {
                float t = i / 8f;
                Draw.Line(tip, Vector2.Lerp(b1, b2, t), Orange, 2f);
            }
            Draw.Line(b1, b2, new Color(0.2f, 0.1f, 0f), 1f);
        }

        /// <summary>Sztuczny horyzont w kole o promieniu r: wiersze 1 px (niebo/ziemia), linia horyzontu i drabinka pochylenia.</summary>
        private static void Horizon(Vector2 c, float r, double pitchDeg, double rollDeg)
        {
            const float K = 1.6f;                                   // px na stopień pochylenia
            float ph = (float)(rollDeg * Math.PI / 180);
            float sn = Mathf.Sin(ph), cs = Mathf.Cos(ph);
            float off = Mathf.Clamp((float)pitchDeg * K, -r * 1.5f, r * 1.5f);   // nos w górę – horyzont w dół
            // ziemia, gdzie (x,y)·g > off; g = (sin φ, cos φ) (oś y w dół; przechylenie w prawo obraca obraz w lewo)
            for (float y = -r; y < r; y += 1f)
            {
                float yc = y + 0.5f, hw = Mathf.Sqrt(Mathf.Max(0, r * r - yc * yc));
                if (hw < 0.5f) continue;
                float x0 = -hw, x1 = hw;
                if (Mathf.Abs(sn) < 1e-4f)
                {
                    bool gr = yc * cs > off;
                    Draw.Fill(new Rect(c.x + x0, c.y + y, x1 - x0, 1.05f), gr ? Ground : Sky);
                    continue;
                }
                float xs = (off - yc * cs) / sn;                    // granica w tym wierszu
                float xa = Mathf.Clamp(xs, x0, x1);
                // dla sn > 0 ziemia na prawo od xs, dla sn < 0 na lewo
                Color left = sn > 0 ? Sky : Ground, right = sn > 0 ? Ground : Sky;
                if (xa > x0) Draw.Fill(new Rect(c.x + x0, c.y + y, xa - x0, 1.05f), left);
                if (xa < x1) Draw.Fill(new Rect(c.x + xa, c.y + y, x1 - xa, 1.05f), right);
            }
            Vector2 u = new Vector2(cs, -sn), g = new Vector2(sn, cs);
            Line(c, g * off, u, r - 2, Color.white, 2f, r);
            for (int p = -20; p <= 20; p += 10)
            {
                if (p == 0) continue;
                Line(c, g * (off - p * K), u, p % 20 == 0 ? 16 : 9, Color.white, 1.2f, r);
            }
        }

        private static void Line(Vector2 c, Vector2 mid, Vector2 u, float half, Color col, float w, float r)
        {
            // odcinek mid ± u·half przycięty do koła r
            float b = Vector2.Dot(mid, u), cc = mid.sqrMagnitude - r * r, disc = b * b - cc;
            if (disc <= 0) return;
            float sq = Mathf.Sqrt(disc), t0 = Mathf.Max(-half, -b - sq), t1 = Mathf.Min(half, -b + sq);
            if (t1 <= t0) return;
            Draw.Line(c + mid + u * t0, c + mid + u * t1, col, w);
        }
    }
}
