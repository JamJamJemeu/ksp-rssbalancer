using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Okno pod F8 (VAB/SPH i lot). Każda zakładka ma swój plik EngineBalancer.*Tab.cs:
    ///   Statek     – ISP × i Ciąg × dla całego statku, dopasowanie całkowitej Δv.
    ///   Grupy      – osobne mnożniki dla każdej grupy silników (odpalenie → odrzut), czas pracy przed/po, dopasowanie czasu.
    ///   Rakiety    – wzorce rakiet (Sojuz, Energia, Proton-K i z plików PluginData/Rakiety), sprawdzenie stagingu.
    ///   Misja      – ile Δv trzeba na orbitę, do księżyca, na planetę (liczone z planet w grze).
    ///   Program    – programy lotu (cyklogramy), start na orbitę, lotnisko docelowe, stan programu.
    ///   Presety    – zapis/wczytanie ustawień wszystkich grup pod nazwą rakiety.
    ///   MechJeb    – presety MechJeba z plików.
    ///   Ustawienia – włączniki ekranów i pulpitów w locie, „Ułóż okna”, efekty w locie, dziennik, narzędzia, skala okna.
    /// Wartości trafiają do ModuleEngineBalancer w każdym silniku, więc zapisują się w save i w pliku statku.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.FlightAndEditor, false)]
    public partial class EngineBalancer : MonoBehaviour
    {
        private const int WindowId = 0x52535342;
        private const string LockId = "RSSBalancer_WindowLock";
        private static readonly string[] Tabs = { "Statek", "Grupy", "Rakiety", "Misja", "Program", "Presety", "MechJeb", "Ustawienia", "Kerbale" };   // 1.73: Kerbale – Crew/KerbalRecruiter.cs

        private static bool show = false;
        // 1.71: zwijanie okna do paska okien (WindowTray) – położenie okno pamięta samo, tu tylko stan „zwinięte”
        private static readonly WindowPrefs MinPrefs = new WindowPrefs("Engine Balancer", "balancer_win.cfg", new Rect(0, 0, 10, 10), true) { IsOpen = () => show };
        private static int tab = 0;
        private const float WinW = 440f, WinMinH = 600f;
        private static Rect window = new Rect(300f, 120f, WinW, WinMinH);
        private bool scaling; private Vector2 scaleStartMouse; private float scaleStart;

        // --- Statek ---
        private static float ispMult = 1f;
        private static float thrustMult = 1f;
        private string totalTarget = "";

        // --- Grupy ---
        private List<EngineGroup> groups = new List<EngineGroup>();
        private float nextRefresh;
        private Vector2 groupScroll;

        // --- Sojuz ---
        private string sBooster, sCore, sTwr, sUpper, sLead;

        // --- Misja ---
        private int targetIdx = -1;     // -1 = tylko orbita
        private int missionMode = 1;    // 0 orbita celu, 1 lądowanie, 2 lądowanie i powrót
        private string altKm = "";
        private string latDeg = "";
        private CelestialBody lastLaunchBody;

        // --- Presety ---
        private string presetName = "";
        private Vector2 presetScroll;
        private Vector2 mjScroll;
        private bool mjLoaded;
        private bool progLoaded;
        private Vector2 progScroll;
        private int progSel;
        private int aoFor = -1;
        private string aoPe = "", aoAp = "", aoInc = "", aoCheck = "", aoLast = "", aoStageAtTxt = "";
        // rakieta programu startu: wzorzec (nazwa z PluginData/Rakiety), „-” = świadomie bez wzorca, "" = nie wybrano
        private string aoTpl = "", aoTplHow = "", aoTplSearch = "";
        private bool aoTplOpen, aoPlanShow;
        private readonly List<string> aoPlanLines = new List<string>();
        private Vector2 aoTplScroll;

        private int AoLastStage(FlightPrograms.Program p)
        {
            int v; return int.TryParse(aoLast.Trim(), out v) && v >= 0 ? v : -1;
        }
        private Preset pendingDelete;

        private string status;

        // ================================================================== cykl życia

        private void Start()
        {
            Hud.Hook();
            PresetStore.EnsureLoaded();
            BalancerSettings.EnsureLoaded();
            LoadSoyuzFields();
        }

        private void LoadSoyuzFields()
        {
            sBooster = BalancerSettings.BoosterTime.ToString(CultureInfo.InvariantCulture);
            sCore = BalancerSettings.CoreTime.ToString(CultureInfo.InvariantCulture);
            sTwr = BalancerSettings.LiftoffTwr.ToString("F2", CultureInfo.InvariantCulture);
            sUpper = BalancerSettings.UpperTime.ToString(CultureInfo.InvariantCulture);
            sLead = BalancerSettings.HotStagingLead.ToString("F1", CultureInfo.InvariantCulture);
        }

        private void OnDestroy()
        {
            InputLockManager.RemoveControlLock(LockId);
        }

        // Blokada klawiszy gry, gdy kursor jest nad oknem (wpisywanie liczb nie odpala stage'ów). Zdejmowana też przy
        // ukryciu okna i interfejsu (F2) – inaczej zostawała, jeśli kursor był nad oknem w chwili ukrycia.
        private bool locked;
        private void SetLock(bool on)
        {
            if (on == locked) return;
            locked = on;
            if (on) InputLockManager.SetControlLock(ControlTypes.All, LockId);
            else InputLockManager.RemoveControlLock(LockId);
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                show = !show;
                if (show)
                {
                    if (string.IsNullOrEmpty(presetName)) presetName = CurrentShipName();
                    Refresh();
                }
                else SetLock(false);
            }

            if (show && Time.realtimeSinceStartup > nextRefresh)
            {
                nextRefresh = Time.realtimeSinceStartup + 1f;
                Refresh();
            }
        }

        private void OnGUI()
        {
            if (!show || Hud.Hidden || MinPrefs.Minimized) { SetLock(false); return; }

            float sc = Mathf.Clamp(BalancerSettings.WindowScale, 0.6f, 1.6f);
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(sc, sc, 1f));

            // Wąskie, wysokie okno: stała szerokość, etykiety zawijane.
            bool wrap = GUI.skin.label.wordWrap;
            GUI.skin.label.wordWrap = true;
            window.width = WinW;
            window.height = Mathf.Max(window.height, WinMinH);
            window = GUILayout.Window(WindowId, window, DrawWindow, "Engine Balancer", GUILayout.Width(WinW), GUILayout.MinHeight(WinMinH));
            GUI.skin.label.wordWrap = wrap;

            // Kursor nad oknem = gra nie reaguje na klawisze (wpisywanie liczb i nazw nie odpala stage'ów itd.)
            SetLock(window.Contains(Event.current.mousePosition));
            GUI.matrix = old;
        }

        private void DrawWindow(int id)
        {
            // zakładki w dwóch rzędach
            int newTab = GUILayout.SelectionGrid(tab, Tabs, 4);
            if (newTab != tab)
            {
                tab = newTab;
                status = null;
                pendingDelete = null;
                window.height = WinMinH; // okno samo dopasuje wysokość do zawartości zakładki
            }
            GUILayout.Space(6f);

            switch (tab)
            {
                case 0: DrawShipTab(); break;
                case 1: DrawGroupsTab(); break;
                case 2: DrawRocketsTab(); break;
                case 3: DrawMissionTab(); break;
                case 4: DrawProgramTab(); break;
                case 5: DrawPresetsTab(); break;
                case 6: DrawMechJebTab(); break;
                case 7: DrawSettingsTab(); break;
                case 8: KerbalRecruiter.Draw(); break;
            }

            if (!string.IsNullOrEmpty(status))
            {
                GUILayout.Space(4f);
                GUILayout.Label(status);
            }

            // uchwyt skalowania w prawym dolnym rogu
            Rect grip = new Rect(window.width - 18f, window.height - 18f, 16f, 16f);
            GUI.Label(grip, "◢");
            Event ev = Event.current;
            if (ev.type == EventType.MouseDown && grip.Contains(ev.mousePosition)) { scaling = true; scaleStartMouse = GUIUtility.GUIToScreenPoint(ev.mousePosition); scaleStart = BalancerSettings.WindowScale; ev.Use(); }
            if (scaling && ev.type == EventType.MouseDrag)
            {
                Vector2 now = GUIUtility.GUIToScreenPoint(ev.mousePosition);
                float k = 1f + (now.x - scaleStartMouse.x + now.y - scaleStartMouse.y) / (WinW + WinMinH);
                BalancerSettings.WindowScale = Mathf.Clamp(scaleStart * k, 0.6f, 1.6f);
                ev.Use();
            }
            if (scaling && ev.type == EventType.MouseUp) { scaling = false; BalancerSettings.Save(); ev.Use(); }

            MinPrefs.MinButton(window.width);
            GUI.DragWindow();
        }

        // ================================================================== logika

        private void Refresh()
        {
            groups = EngineGroups.Build(GetParts(), groups);
        }

        private void SetAll(float isp, float thrust)
        {
            Refresh();
            foreach (EngineGroup g in groups) { g.isp = isp; g.thrust = thrust; }
        }

        private void ApplyGroups(bool resetLimiter)
        {
            EngineGroups.Apply(GetParts(), groups, resetLimiter);
        }

        /// <summary>Mnoży ISP wszystkich grup tak, by całkowita Δv (próżnia) była równa celowi. Dokładne.</summary>
        private void FitTotal(double target)
        {
            double dv;
            if (!StockDeltaV.TotalVac(out dv))
            {
                status = "Brak danych Δv statku.";
                return;
            }

            Refresh();
            float k = (float)(target / dv);
            bool clamped = false;
            foreach (EngineGroup g in groups)
            {
                float v = g.appliedIsp * k;
                float c = Mathf.Clamp(v, ModuleEngineBalancer.MinIspMult, ModuleEngineBalancer.MaxIspMult);
                if (!Mathf.Approximately(v, c)) clamped = true;
                g.isp = Round2(c);
                g.thrust = g.appliedThrust;
            }
            ApplyGroups(false);

            status = "ISP pomnożone ×" + k.ToString("F2") + " → cel " + Ms(target) +
                     (clamped ? " (część grup doszła do limitu " + ModuleEngineBalancer.MaxIspMult.ToString("F0") + "×)" : "");
        }

        // ================================================================== pomocnicze

        private static GUIStyle sectionStyle;
        /// <summary>Nagłówek sekcji w ramce – wszystkie zakładki dzielą się na takie sekcje.</summary>
        private static void BeginSection(string title)
        {
            if (sectionStyle == null) sectionStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            GUILayout.BeginVertical("box");
            GUILayout.Label(title, sectionStyle);
        }
        private static void EndSection() { GUILayout.EndVertical(); GUILayout.Space(6f); }

        /// <summary>Przełącznik z opisem; zwraca nową wartość.</summary>
        private static bool Check(bool value, string label, float indent = 0f)
        {
            if (indent > 0) { GUILayout.BeginHorizontal(); GUILayout.Space(indent); }
            bool v = GUILayout.Toggle(value, " " + label);
            if (indent > 0) GUILayout.EndHorizontal();
            return v;
        }


        private double CurrentTwr()
        {
            return EngineGroups.LiftoffTwr(GetParts(), TotalMass(), groups, LaunchBody());
        }

        private static double TotalMass()
        {
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                return EditorLogic.fetch.ship.GetTotalMass();
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
                return FlightGlobals.ActiveVessel.GetTotalMass();
            return 0.0;
        }

        private static CelestialBody LaunchBody()
        {
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
                return FlightGlobals.ActiveVessel.mainBody;
            return FlightGlobals.GetHomeBody();
        }

        private static double DefaultLatitude()
        {
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
                return FlightGlobals.ActiveVessel.latitude;
            return BalancerSettings.LaunchLatitude; // zapamiętana (domyślnie Bajkonur 45.9°)
        }

        private static string CurrentShipName()
        {
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                return EditorLogic.fetch.ship.shipName ?? "";

            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
                return FlightGlobals.ActiveVessel.vesselName ?? "";

            return "";
        }

        private static List<Part> GetParts()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                if (EditorLogic.fetch == null || EditorLogic.fetch.ship == null) return null;
                return EditorLogic.fetch.ship.parts;
            }

            if (HighLogic.LoadedSceneIsFlight)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                return v != null ? v.parts : null;
            }

            return null;
        }

        private static void Field(string label, ref string value, string unit)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(200f));
            value = GUILayout.TextField(value ?? "", 6, GUILayout.Width(60f));
            GUILayout.Label(unit);
            GUILayout.EndHorizontal();
        }

        private static void Row(string label, double ms)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.ExpandWidth(true));
            GUILayout.Label(Ms(ms), GUILayout.Width(90f));
            GUILayout.EndHorizontal();
        }

        private static string Ms(double v) { return v.ToString("N0", CultureInfo.InvariantCulture).Replace(",", " ") + " m/s"; }

        private static string Sec(double s) { return s > 0 ? s.ToString("F0", CultureInfo.InvariantCulture) + " s" : "–"; }

        private static string Twr(double t) { return t > 0 ? t.ToString("F2", CultureInfo.InvariantCulture) : "–"; }

        private static float Step(float v) { return Mathf.Round(v * 20f) / 20f; }

        /// <summary>Suwak z krokiem 0,05, który nie psuje dokładnych wartości (np. 1,37 z automatu), dopóki się go nie ruszy.</summary>
        private static float Slider(float v, float min, float max)
        {
            float n = GUILayout.HorizontalSlider(v, min, max);
            return Mathf.Approximately(n, v) ? v : Step(n);
        }

        private static float Round2(float v) { return Mathf.Round(v * 100f) / 100f; }

        private static string Was(float now, float applied)
        {
            return Mathf.Approximately(now, applied) ? "" : "   (teraz " + applied.ToString("F2") + ")";
        }

        private static bool TryNum(string s, out double v)
        {
            return double.TryParse((s ?? "").Replace(',', '.').Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }
    }
}
