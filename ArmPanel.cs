using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Expansions.Serenity;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Pulpit sterowania manipulatorem (ПУМ) w stylu radzieckim – na wzór stanowiska operatora ramienia
    /// w tylnej części kabiny Burana: kineskop z kamerą chwytaka i celownikiem, każdy przegub osobno
    /// (bęben kąta, zadany kąt, przyciski ◄ ■ ► 0, lampka i klawisz zamka), prędkość ruchu
    /// (ТОЧНО / НОРМ / БЫСТРО), gotowe położenia z etapami (np. złożone / robocze) i blok chwytaka
    /// (uzbrojenie, zwolnienie chwytu, przegub luźny/sztywny, lampki stanu).
    /// Konfiguracja ramienia (części, nazwy przegubów, położenia) jest w cfg: węzły RSSB_ARM
    /// (np. GameData/BuranArmBG/RSSB_ARM_Buran.cfg). Bez cfg pulpit bierze wszystkie serwa obrotowe statku.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class ArmPanel : MonoBehaviour
    {
        private const int WindowId = 0x52535358;
        private const float W = 700f;
        private const float TvW = 288f, TvH = 200f;
        private static bool show = true, loaded;
        private static int zoom = 0, speed = 1;
        private static readonly float[] Fovs = { 60f, 25f };
        private static readonly float[] Speeds = { 2f, 10f, 30f };
        private static Rect win = new Rect(120, 80, W, 500);
        private static string CfgFile { get { return Path.Combine(Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), "RSSBalancer"), Path.Combine("PluginData", "armpanel.cfg")); } }
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private class Joint
        {
            public string id, ru, pl;
            public Part part;
            public ModuleRoboticRotationServo servo;
            public int hold;                      // −1/0/+1 – przycisk trzymany w tej klatce
        }
        private class Stage { public List<KeyValuePair<string, float>> set = new List<KeyValuePair<string, float>>(); }
        private class Pose { public string ru, pl; public List<Stage> stages = new List<Stage>(); }

        private readonly List<Joint> joints = new List<Joint>();
        private readonly List<Pose> poses = new List<Pose>();
        private ModuleGrappleNode grapple;
        private Transform camTf;
        private string armName = "";
        private Vessel builtFor;
        private int builtParts = -1;
        private float rebuildT;

        private Pose runPose; private int runStage; private float stageT;
        private string seqMsg = "";

        private GUIStyle sWin, sPlate, sPlateR, sCap, sDrum, sUnit, sLamp, sBtn, sBtnSm, sTv, sTvC, sTvR, sName;
        private bool styled;
        private Texture2D px;
        private TvFeed tv;
        private bool tvOn = true;
        private double hitDist = double.NaN;

        public static bool Show
        {
            get { Load(); return show; }
            set { Load(); show = value; Save(); }
        }

        private static void Load()
        {
            if (loaded) return; loaded = true;
            try
            {
                if (!File.Exists(CfgFile)) return;
                ConfigNode n = ConfigNode.Load(CfgFile);
                show = n.GetValue("show") != "False";
                float fx, fy; int z;
                if (float.TryParse(n.GetValue("x"), NumberStyles.Float, Inv, out fx) && float.TryParse(n.GetValue("y"), NumberStyles.Float, Inv, out fy)) { win.x = fx; win.y = fy; }
                if (int.TryParse(n.GetValue("zoom"), out z)) zoom = Mathf.Clamp(z, 0, Fovs.Length - 1);
                if (int.TryParse(n.GetValue("speed"), out z)) speed = Mathf.Clamp(z, 0, Speeds.Length - 1);
            }
            catch { }
        }

        private static void Save()
        {
            try
            {
                ConfigNode n = new ConfigNode();
                n.AddValue("show", show ? "True" : "False");
                n.AddValue("x", win.x.ToString(Inv)); n.AddValue("y", win.y.ToString(Inv));
                n.AddValue("zoom", zoom.ToString(Inv)); n.AddValue("speed", speed.ToString(Inv));
                n.Save(CfgFile);
            }
            catch { }
        }

        private static bool Ru { get { return BalancerSettings.TelemetryRussian; } }
        private static string L(string ru, string pl) { return Ru ? ru : pl; }

        private void OnDestroy() { if (tv != null) tv.Dispose(); }

        // ------------------------------------------------------------------ konfiguracja ramienia

        private static string PartName(Part p) { return p.partInfo != null ? p.partInfo.name : p.name; }
        private static string Norm(string n) { return (n ?? "").Replace('_', '.').Trim(); }

        private void Build(Vessel v)
        {
            builtFor = v; builtParts = v.parts.Count;
            joints.Clear(); poses.Clear(); grapple = null; camTf = null; armName = ""; runPose = null;
            ConfigNode cfg = null;
            foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("RSSB_ARM"))
            {
                foreach (ConfigNode j in n.GetNodes("JOINT"))
                {
                    string pn = Norm(j.GetValue("part"));
                    if (v.parts.Exists(p => PartName(p) == pn)) { cfg = n; break; }
                }
                if (cfg != null) break;
            }
            if (cfg != null)
            {
                armName = cfg.GetValue(Ru ? "ru" : "pl") ?? cfg.GetValue("name") ?? "";
                foreach (ConfigNode j in cfg.GetNodes("JOINT"))
                {
                    string pn = Norm(j.GetValue("part"));
                    Part p = v.parts.Find(q => PartName(q) == pn);
                    ModuleRoboticRotationServo s = p != null ? p.FindModuleImplementing<ModuleRoboticRotationServo>() : null;
                    if (s == null) continue;
                    joints.Add(new Joint { id = j.GetValue("id") ?? pn, ru = j.GetValue("ru") ?? p.partInfo.title, pl = j.GetValue("pl") ?? p.partInfo.title, part = p, servo = s });
                }
                string gp = Norm(cfg.GetValue("grapplePart"));
                Part g = !string.IsNullOrEmpty(gp) ? v.parts.Find(q => PartName(q) == gp) : null;
                if (g != null)
                {
                    grapple = g.FindModuleImplementing<ModuleGrappleNode>();
                    string ct = cfg.GetValue("cameraTransform");
                    if (!string.IsNullOrEmpty(ct)) camTf = g.FindModelTransform(ct);
                }
                foreach (ConfigNode pn in cfg.GetNodes("POSE"))
                {
                    Pose pose = new Pose { ru = pn.GetValue("ru") ?? "?", pl = pn.GetValue("pl") ?? pn.GetValue("ru") ?? "?" };
                    foreach (ConfigNode sn in pn.GetNodes("STAGE"))
                    {
                        Stage st = new Stage();
                        foreach (ConfigNode.Value val in sn.values)
                        {
                            float a;
                            if (float.TryParse(val.value, NumberStyles.Float, Inv, out a)) st.set.Add(new KeyValuePair<string, float>(val.name, a));
                        }
                        if (st.set.Count > 0) pose.stages.Add(st);
                    }
                    if (pose.stages.Count > 0) poses.Add(pose);
                }
            }
            else
            {
                foreach (Part p in v.parts)
                {
                    ModuleRoboticRotationServo s = p.FindModuleImplementing<ModuleRoboticRotationServo>();
                    if (s != null) joints.Add(new Joint { id = p.persistentId.ToString(), ru = p.partInfo.title, pl = p.partInfo.title, part = p, servo = s });
                }
            }
            if (grapple == null)
                foreach (Part p in v.parts)
                {
                    ModuleGrappleNode g = p.FindModuleImplementing<ModuleGrappleNode>();
                    if (g != null && (joints.Count == 0 || IsDownstream(p, joints[joints.Count - 1].part))) { grapple = g; break; }
                }
        }

        private static bool IsDownstream(Part p, Part of)
        {
            for (Part q = p; q != null; q = q.parent) if (q == of) return true;
            return false;
        }

        // ------------------------------------------------------------------ sterowanie

        private static float Clamp(ModuleRoboticRotationServo s, float a)
        {
            if (s.allowFullRotation) return Mathf.Repeat(a + 180f, 360f) - 180f;
            Vector2 lim = s.softMinMaxAngles;
            return Mathf.Clamp(a, Mathf.Min(lim.x, lim.y), Mathf.Max(lim.x, lim.y));
        }

        private static void SetTarget(Joint j, float a)
        {
            float t = Clamp(j.servo, a);
            j.servo.targetAngle = t;
        }

        private static void Unlock(Joint j) { if (j.servo.servoIsLocked) j.servo.DisengageServoLock(); }
        private static void Lock(Joint j) { if (!j.servo.servoIsLocked) j.servo.EngageServoLock(); }

        private void StartPose(Pose p)
        {
            runPose = p; runStage = -1; NextStage();
        }

        private void NextStage()
        {
            runStage++;
            if (runPose == null || runStage >= runPose.stages.Count)
            {
                if (runPose != null) seqMsg = L("ПОЛОЖЕНИЕ «", "POŁOŻENIE „") + (Ru ? runPose.ru : runPose.pl) + L("» ДОСТИГНУТО", "” OSIĄGNIĘTE");
                runPose = null; return;
            }
            stageT = Time.time;
            foreach (var kv in runPose.stages[runStage].set)
            {
                Joint j = joints.Find(q => q.id == kv.Key);
                if (j == null) continue;
                Unlock(j);
                SetTarget(j, kv.Value);
            }
            seqMsg = L("ЭТАП ", "ETAP ") + (runStage + 1) + "/" + runPose.stages.Count + " – " + (Ru ? runPose.ru : runPose.pl);
        }

        private void StopAll()
        {
            runPose = null;
            foreach (Joint j in joints) SetTarget(j, j.servo.currentAngle);
            seqMsg = L("СТОП", "STOP");
        }

        private void Update()
        {
            Load();
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            if (v != builtFor || v.parts.Count != builtParts || Time.time - rebuildT > 5f) { rebuildT = Time.time; Build(v); }
            if (joints.Count == 0) return;

            float rate = Speeds[speed];
            foreach (Joint j in joints)
            {
                if (j.servo == null) continue;
                // prędkość napędów ustawia pulpit tylko, gdy jest otwarty (KAL-1000 ma wtedy swoją)
                if (show && Math.Abs(j.servo.traverseVelocity - rate) > 0.01f) j.servo.traverseVelocity = rate;
                if (j.hold != 0)
                {
                    Unlock(j);
                    SetTarget(j, j.servo.targetAngle + j.hold * rate * Time.deltaTime);
                    j.hold = 0;
                }
            }

            if (runPose != null)
            {
                bool done = true;
                foreach (var kv in runPose.stages[runStage].set)
                {
                    Joint j = joints.Find(q => q.id == kv.Key);
                    if (j != null && Math.Abs(Mathf.DeltaAngle(j.servo.currentAngle, Clamp(j.servo, kv.Value))) > 0.5f) done = false;
                }
                if (done) NextStage();
                else if (Time.time - stageT > 180f) { seqMsg = L("ЭТАП НЕ ВЫПОЛНЕН ЗА 3 МИН – СТОП", "ETAP NIE SKOŃCZYŁ SIĘ W 3 MIN – STOP"); runPose = null; }
            }
        }

        private void LateUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!show || v == null || joints.Count == 0 || grapple == null || grapple.nodeTransform == null) return;
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            Transform nt = grapple.nodeTransform;
            Vector3 pos = camTf != null ? camTf.position : nt.position - nt.forward * 0.1f;
            // odległość do najbliższego obiektu na osi chwytaka (bez samego chwytaka)
            hitDist = double.NaN;
            try
            {
                RaycastHit[] hits = Physics.RaycastAll(nt.position, nt.forward, 50f, 1 << 0 | 1 << 15 | 1 << 19);
                foreach (RaycastHit h in hits)
                {
                    Part hp = h.collider != null ? h.collider.GetComponentInParent<Part>() : null;
                    if (hp == grapple.part) continue;
                    if (double.IsNaN(hitDist) || h.distance < hitDist) hitDist = h.distance;
                }
            }
            catch { }
            if (tvOn)
            {
                if (tv == null) tv = new TvFeed((int)TvW, (int)TvH) { Near = 0.02f };
                tv.Fov = Fovs[zoom];
                tv.Render(pos, nt.forward, nt.up);
            }
        }

        // ------------------------------------------------------------------ GUI

        private const float GroupsY = 142f;
        private float GroupH { get { return Math.Max(262f, 18f + joints.Count * 34f + 64f); } }
        private float WinH { get { return GroupsY + GroupH + 12f + 44f + 26f; } }

        private void OnGUI()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!show || v == null || joints.Count == 0) return;
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            TelemetryWindow.EnsureSkin();
            if (!styled) MakeStyles();
            win.width = W; win.height = WinH;
            win.x = Mathf.Clamp(win.x, -W + 80, Screen.width - 80);
            win.y = Mathf.Clamp(win.y, 0, Screen.height - 40);
            Rect r = GUI.Window(WindowId, win, DrawWindow, "", sWin);
            if (r.x != win.x || r.y != win.y) { win = r; if (Event.current.type == EventType.MouseUp) Save(); }
        }

        private void MakeStyles()
        {
            styled = true;
            px = new Texture2D(1, 1); px.SetPixel(0, 0, Color.white); px.Apply();
            sWin = new GUIStyle();
            sPlate = SovietSkin.Style(12, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sPlateR = SovietSkin.Style(11, SovietSkin.Brass, TextAnchor.MiddleRight);
            sCap = SovietSkin.Style(10, SovietSkin.Paint, TextAnchor.MiddleCenter);
            sName = SovietSkin.Style(11, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sDrum = SovietSkin.Style(14, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sUnit = SovietSkin.Style(10, SovietSkin.Brass, TextAnchor.MiddleLeft);
            sLamp = SovietSkin.Style(10, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sBtn = SovietSkin.Style(10, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sBtn.normal.background = SovietSkin.Button; sBtn.hover.background = SovietSkin.Button;
            sBtn.active.background = SovietSkin.ButtonOn; sBtn.border = new RectOffset(3, 3, 3, 3);
            sBtnSm = new GUIStyle(sBtn) { fontSize = 12 };
            sTv = SovietSkin.Style(11, SovietSkin.Phosphor, TextAnchor.MiddleLeft);
            sTvC = SovietSkin.Style(10, SovietSkin.Phosphor, TextAnchor.MiddleCenter);
            sTvR = SovietSkin.Style(11, SovietSkin.Phosphor, TextAnchor.MiddleRight);
        }

        private void DrawWindow(int id)
        {
            float H = WinH;
            Rect plate = Ap28Skin.Frame(new Rect(0, 0, W, H));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim;
            ModuleAnimateGeneric arm = ArmAnim();
            bool armed = arm == null || arm.animTime > 0.99f;
            string st = grapple != null ? grapple.state ?? "" : "";
            bool caught = st.StartsWith("Grappled");
            bool loose = caught && grapple.IsLoose();

            // ---- tytuł i lampki
            GUI.Label(new Rect(plate.x + 20, plate.y + 10, 260, 22), Ap28Skin.Spaced("МАНИПУЛЯТОР"), Ap28Skin.Text(14, Ap28Skin.Ink, TextAnchor.MiddleLeft));
            string[] an = { "ВЗВЕДЁН", "ГОТОВ", "ЗАХВАТ", "СВОБОДНО", "ЗАМКИ" };
            Ap28Skin.Lens[] al = { Ap28Skin.Lens.Green, Ap28Skin.Lens.Green, Ap28Skin.Lens.Green, Ap28Skin.Lens.Amber, Ap28Skin.Lens.Cyan };
            bool[] ao = { armed && grapple != null, st == "Ready" && armed, caught, loose, AllLocked() };
            float ax = plate.xMax - 40 - an.Length * 66;
            for (int i = 0; i < an.Length; i++) Ap28Skin.Ann(new Rect(ax + i * 66, plate.y + 12, 60, 18), an[i], al[i], ao[i]);
            if (Ap28Skin.Rock(new Rect(plate.xMax - 32, plate.y + 12, 20, 18), "X", false)) Show = false;

            // ---- pas klawiszy (jak rząd АП / ГОРИЗОНТ / КУРС … w AP-28): położenia z cfg + stałe funkcje
            int nk = poses.Count + 5;
            Ap28Skin.Group(new Rect(24, 58, W - 48, 74), "");
            float kw = (W - 48 - 16 - (nk - 1) * 8) / nk;
            float kx = 32;
            for (int i = 0; i < poses.Count; i++, kx += kw + 8)
                if (Ap28Skin.Key(new Rect(kx, 66, kw, 42), poses[i].ru, Ap28Skin.Lens.Amber, runPose == poses[i], true, poses[i].pl)) StartPose(poses[i]);
            if (Ap28Skin.Key(new Rect(kx, 66, kw, 42), "СТОП", Ap28Skin.Lens.Orange, false, true, "Stop")) StopAll();
            kx += kw + 8;
            if (Ap28Skin.Key(new Rect(kx, 66, kw, 42), "ВЗВОД", Ap28Skin.Lens.Green, armed && grapple != null, grapple != null && arm != null && !caught, armed ? "Rozbrój" : "Uzbrój")) arm.Toggle();
            kx += kw + 8;
            if (Ap28Skin.Key(new Rect(kx, 66, kw, 42), "РАСЦЕП", Ap28Skin.Lens.Red, caught, caught, "Puść"))
            {
                if (st.Contains("same vessel")) grapple.ReleaseSameVessel(); else grapple.Release();
            }
            kx += kw + 8;
            if (Ap28Skin.Key(new Rect(kx, 66, kw, 42), "ШАРНИР", Ap28Skin.Lens.Amber, loose, caught, loose ? "Luźny" : "Sztywny"))
            {
                if (loose) grapple.LockPivot(); else grapple.SetLoose();
            }
            kx += kw + 8;
            if (Ap28Skin.Key(new Rect(kx, 66, kw, 42), "ЗАМКИ", Ap28Skin.Lens.Cyan, AllLocked(), true, "Zamki"))
            {
                bool lockAll = !AllLocked();
                runPose = null;
                foreach (Joint j in joints) if (lockAll) Lock(j); else Unlock(j);
            }

            // ---- kamera chwytaka
            float gh = GroupH;
            Ap28Skin.Group(new Rect(24, GroupsY, 312, gh), L("КАМЕРА СХВАТА", "KAMERA CHWYTAKA"));
            Rect tvr = new Rect(36, GroupsY + 16, TvW, TvH);
            DockingScreen.Tube(px, tvr, tv, tvOn && grapple != null);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, TvW, TvH);
            DockingScreen.Reticle(px, lr, Fovs[zoom], GD, sTvC);
            sTv.normal.textColor = G; sTvR.normal.textColor = G;
            GUI.Label(new Rect(TvW - 160, 5, 152, 14), "Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " м"), sTvR);
            if (grapple == null) { sTvC.normal.textColor = GD; GUI.Label(new Rect(0, TvH / 2 + 20, TvW, 14), L("НЕТ СХВАТА", "BRAK CHWYTAKA"), sTvC); }
            else if (!tvOn || tv == null || !tv.Ok) { sTvR.normal.textColor = GD; GUI.Label(new Rect(TvW - 168, TvH - 18, 160, 14), tv != null && tv.Error != null ? "ТВ: " + tv.Error : L("ТВ ВЫКЛ", "TV WYŁ."), sTvR); }
            GUI.EndGroup();
            float bw = (TvW - 12) / 3f, by = tvr.yMax + 12;
            for (int i = 0; i < Fovs.Length; i++)
                if (Ap28Skin.Btn(new Rect(36 + i * (bw + 6), by, bw, 26), Fovs[i].ToString("0", Inv) + "°", zoom == i)) { zoom = i; Save(); }
            if (Ap28Skin.Btn(new Rect(36 + 2 * (bw + 6), by, bw, 26), "ТВ", tvOn)) tvOn = !tvOn;

            // ---- przeguby: nazwa, bęben kąta, kąt zadany, kołyski ◄ ■ ►, lampka zamka
            float gx = 348, gw = W - 24 - gx;
            Ap28Skin.Group(new Rect(gx, GroupsY, gw, gh), L("ЗВЕНЬЯ · УГОЛ / ЗАДАН.", "PRZEGUBY · KĄT / ZADANY"));
            GUIStyle sn = Ap28Skin.Text(10, Ap28Skin.Ink, TextAnchor.MiddleLeft);
            GUIStyle stg = Ap28Skin.Text(11, Ap28Skin.StatusText, TextAnchor.MiddleRight, true);
            for (int i = 0; i < joints.Count; i++)
            {
                Joint j = joints[i];
                if (j.servo == null) continue;
                float y = GroupsY + 18 + i * 34;
                GUI.Label(new Rect(gx + 8, y + 4, 92, 20), Ru ? j.ru : j.pl, sn);
                string ang = Mathf.Clamp(Mathf.Round(j.servo.currentAngle), -999f, 999f).ToString("+000;-000", Inv);
                Ap28Skin.Counter(gx + 102, y, ang, 12f, 20f);
                GUI.Label(new Rect(gx + 166, y + 4, 44, 20), j.servo.targetAngle.ToString("+0;-0", Inv), stg);
                if (Ap28Skin.Rock(new Rect(gx + 216, y + 5, 22, 18), "◄", true)) j.hold = -1;
                if (Ap28Skin.Rock(new Rect(gx + 240, y + 5, 22, 18), "■", false)) { runPose = null; SetTarget(j, j.servo.currentAngle); }
                if (Ap28Skin.Rock(new Rect(gx + 264, y + 5, 22, 18), "►", true)) j.hold = 1;
                bool locked = j.servo.servoIsLocked;
                if (Ap28Skin.Ann(new Rect(gx + 292, y + 5, 26, 18), "З", Ap28Skin.Lens.Cyan, locked, true))
                { if (locked) Unlock(j); else { runPose = null; Lock(j); } }
            }
            float sy = GroupsY + gh - 48;
            float sw = (gw - 16 - 8) / 3f;
            string[] sp = { "ТОЧНО", "НОРМ", "БЫСТРО" };
            for (int i = 0; i < 3; i++)
                if (Ap28Skin.Btn(new Rect(gx + 8 + i * (sw + 4), sy, sw, 26), sp[i], speed == i)) { speed = i; Save(); }
            GUI.Label(new Rect(gx, sy + 28, gw, 12), Ap28Skin.Spaced(L("СКОРОСТЬ ПРИВОДОВ ", "PRĘDKOŚĆ NAPĘDÓW ") + Speeds[speed].ToString("0", Inv) + " °/С"),
                Ap28Skin.Text(9, new Color(Ap28Skin.Ink.r, Ap28Skin.Ink.g, Ap28Skin.Ink.b, 0.8f), TextAnchor.MiddleCenter));

            // ---- bursztynowy wyświetlacz stanu
            string l1 = string.IsNullOrEmpty(seqMsg) ? L("ГОТОВ К РАБОТЕ", "GOTOWY DO PRACY") : seqMsg;
            string gs = grapple == null ? L("НЕТ СХВАТА", "BRAK CHWYTAKA") : caught ? (loose ? L("ЗАХВАТ · СВОБОДНО", "CHWYCONY · LUŹNY") : L("ЗАХВАТ", "CHWYCONY")) : armed ? L("ВЗВЕДЁН", "UZBROJONY") : L("НЕ ВЗВЕДЁН", "ROZBROJONY");
            string l2 = L("СХВАТ ", "CHWYTAK ") + gs + "   Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " М") + "   " + L("ЗАМКИ ", "ZAMKI ") + (AllLocked() ? L("ВКЛ", "WŁ") : L("СНЯТЫ", "ZDJĘTE"));
            Ap28Skin.Status(new Rect(24, GroupsY + gh + 12, W - 48, 44), (l1 + "\n" + l2).ToUpperInvariant());
            GUI.DragWindow(new Rect(0, 0, W, 44));
        }

        private bool AllLocked() { foreach (Joint j in joints) if (j.servo != null && !j.servo.servoIsLocked) return false; return joints.Count > 0; }

        private ModuleAnimateGeneric ArmAnim()
        {
            if (grapple == null) return null;
            int k = grapple.deployAnimationController;
            if (k < 0 || k >= grapple.part.Modules.Count) return null;
            return grapple.part.Modules[k] as ModuleAnimateGeneric;
        }

        private void DrumAngle(float x0, float y0, float a)
        {
            string d = Mathf.Clamp(a, -999f, 999f).ToString("+000.0;-000.0", Inv);
            float cw = 15f, chh = 22f, total = d.Length * cw + 6;
            GUI.DrawTexture(new Rect(x0 - 3, y0, total, chh + 6), SovietSkin.Slot);
            for (int i = 0; i < d.Length; i++)
            {
                Rect c = new Rect(x0 + i * cw, y0 + 3, cw, chh);
                if (d[i] == '.' || d[i] == '+' || d[i] == '-') { GUI.Label(c, d[i].ToString(), sUnit); continue; }
                GUI.DrawTexture(c, SovietSkin.Drum);
                GUI.Label(c, d[i].ToString(), sDrum);
            }
            GUI.Label(new Rect(x0 + total, y0 + 3, 12, chh), "°", sUnit);
        }

        private void Lamp(float lx, float ly, bool on, bool amber, string label)
        {
            Texture2D tex = !on ? SovietSkin.LampOff : amber ? SovietSkin.LampAmber : SovietSkin.LampGreen;
            GUI.DrawTexture(new Rect(lx - 4, ly - 4, 26, 26), tex);
            SovietSkin.Printed(new Rect(lx + 22, ly, 100, 18), label, sLamp);
        }

        private static void Screw(float sx, float sy) { GUI.DrawTexture(new Rect(sx, sy, 12, 12), SovietSkin.Screw); }
    }
}
