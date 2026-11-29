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

        private const float GroupsY = 144f;
        private float GroupH { get { return Math.Max(308f, 40f + joints.Count * 36f + 110f); } }
        private bool UseArt { get { return joints.Count <= 4 && poses.Count <= 2 && PanelArt.Ok; } }
        private float WinH { get { return UseArt ? 574f : GroupsY + GroupH + 10f + 64f + 10f; } }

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
            if (!UseArt) { DrawWindowFallback(id); return; }
            PanelArt.Sprite("bg_arm", new Rect(0, 0, W, 574));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim;
            ModuleAnimateGeneric arm = ArmAnim();
            bool armed = arm == null || arm.animTime > 0.99f;
            string st = grapple != null ? grapple.state ?? "" : "";
            bool caught = st.StartsWith("Grappled");
            bool loose = caught && grapple.IsLoose();
            bool allLocked = AllLocked();
            if (Ap28Skin.Rock(new Rect(672, 2, 16, 14), "X", false)) Show = false;

            // ---- ПОЛОЖЕНИЕ
            for (int i = 0; i < poses.Count; i++)
            {
                float cx = 20 + 160f / poses.Count * (i + 0.5f);
                PanelArt.Lamp(new Vector2(cx, 52), 16, "amber", runPose == poses[i]);
                if (PanelArt.RoundButton(new Vector2(cx, 88), 34)) StartPose(poses[i]);
                PanelArt.Text(cx, 120, (Ru ? poses[i].ru : poses[i].pl).ToUpperInvariant(), 9, PanelArt.Ink, 1, 1.4f);
            }
            // ---- СТОП
            if (PanelArt.RoundButton(new Vector2(225, 88), 40, true)) StopAll();
            // ---- СХВАТ
            bool na = PanelArt.Lever(new Vector2(306, 90), armed, grapple != null && arm != null && !caught);
            if (na != armed && arm != null) arm.Toggle();
            PanelArt.Lamp(new Vector2(370, 80), 24, "green", caught);
            if (PanelArt.RoundButton(new Vector2(430, 90), 30, false, caught))
            {
                if (st.Contains("same vessel")) grapple.ReleaseSameVessel(); else grapple.Release();
            }
            // ---- ШАРНИР
            bool nl = PanelArt.Lever(new Vector2(515, 90), loose, caught);
            if (nl != loose) { if (nl) grapple.SetLoose(); else grapple.LockPivot(); }
            // ---- ЗАМКИ
            bool nz = PanelArt.Lever(new Vector2(603, 90), allLocked);
            if (nz != allLocked) { runPose = null; foreach (Joint j in joints) if (nz) Lock(j); else Unlock(j); }
            PanelArt.Lamp(new Vector2(657, 80), 16, "amber", allLocked);

            // ---- КАМЕРА СХВАТА
            Rect tvr = new Rect(34, 193, 282, 180);
            if (tvOn && grapple != null && tv != null && tv.Ok)
            {
                Color oc = GUI.color; GUI.color = new Color(0.80f, 0.93f, 0.82f, 1f);
                GUI.DrawTexture(tvr, tv.Texture, ScaleMode.StretchToFill, false);
                GUI.color = oc;
            }
            else PanelArt.Fill(tvr, new Color(0.027f, 0.063f, 0.035f));
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, tvr.width, tvr.height);
            DockingScreen.Reticle(px, lr, Fovs[zoom], GD, sTvC);
            PanelArt.Text(8, 12, "КАМЕРА СХВАТА", 10, G);
            PanelArt.Text(lr.width - 8, 12, "Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " М"), 11, G, 2);
            if (grapple == null) PanelArt.Text(lr.width / 2, lr.height / 2 + 26, "НЕТ СХВАТА", 11, GD, 1);
            else if (!tvOn || tv == null || !tv.Ok) PanelArt.Text(lr.width - 8, lr.height - 12, tv != null && tv.Error != null ? "ТВ: " + tv.Error : "ТВ ОТКЛ", 10, GD, 2);
            GUI.EndGroup();
            PanelArt.Sprite("glass_tv2", tvr);
            int z2 = PanelArt.Knob(new Vector2(120, 428), 16, 2, zoom, px);
            if (z2 != zoom) { zoom = z2; Save(); }
            tvOn = PanelArt.Lever(new Vector2(250, 428), tvOn);

            // ---- ЗВЕНЬЯ
            float gx = 350;
            for (int i = 0; i < joints.Count; i++)
            {
                Joint j = joints[i];
                if (j.servo == null) continue;
                float y = 196 + i * 36;
                PanelArt.Text(gx + 14, y + 13, (Ru ? j.ru : j.pl).ToUpperInvariant(), 10, PanelArt.Ink, 0, 1.2f);
                string ang = Mathf.Clamp(Mathf.Round(j.servo.currentAngle), -999f, 999f).ToString("+000;-000", Inv);
                PanelArt.Counter(gx + 106, y, ang, false);
                PanelArt.Text(gx + 210, y + 13, j.servo.targetAngle.ToString("+0;-0", Inv), 11, PanelArt.Amber, 2);
                if (Ap28Skin.Rock(new Rect(gx + 216, y + 4, 22, 18), "◄", true)) j.hold = -1;
                if (Ap28Skin.Rock(new Rect(gx + 240, y + 4, 22, 18), "■", false)) { runPose = null; SetTarget(j, j.servo.currentAngle); }
                if (Ap28Skin.Rock(new Rect(gx + 264, y + 4, 22, 18), "►", true)) j.hold = 1;
                bool locked = j.servo.servoIsLocked;
                if (PanelArt.Lamp(new Vector2(gx + 308, y + 13), 16, "amber", locked, true))
                { if (locked) Unlock(j); else { runPose = null; Lock(j); } }
            }
            int ns = PanelArt.Knob(new Vector2(520, 432), 16, 3, speed, px);
            if (ns != speed) { speed = ns; Save(); }

            // ---- wyświetlacz
            string l1 = string.IsNullOrEmpty(seqMsg) ? L("ГОТОВ К РАБОТЕ", "GOTOWY DO PRACY") : seqMsg;
            string gs = grapple == null ? L("НЕТ СХВАТА", "BRAK CHWYTAKA") : caught ? (loose ? L("ЗАХВАТ · СВОБОДНО", "CHWYCONY · LUŹNY") : L("ЗАХВАТ", "CHWYCONY")) : armed ? L("ВЗВЕДЁН", "UZBROJONY") : L("НЕ ВЗВЕДЁН", "ROZBROJONY");
            string l2 = L("СХВАТ ", "CHWYTAK ") + gs + "   Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " М") + "   " + L("ЗАМКИ ", "ZAMKI ") + (allLocked ? L("ВКЛ", "WŁ") : L("СНЯТЫ", "ZDJĘTE"));
            PanelArt.Status(new Rect(32, 510, 636, 44), l1.ToUpperInvariant(), l2.ToUpperInvariant());
            GUI.DragWindow(new Rect(0, 0, W, 12));
        }

        private void DrawWindowFallback(int id)
        {
            float H = WinH;
            An28Skin.Background(new Rect(0, 0, W, H));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim;
            ModuleAnimateGeneric arm = ArmAnim();
            bool armed = arm == null || arm.animTime > 0.99f;
            string st = grapple != null ? grapple.state ?? "" : "";
            bool caught = st.StartsWith("Grappled");
            bool loose = caught && grapple.IsLoose();
            bool allLocked = AllLocked();

            // ---- płyta 1: sekcje jak w An-28 (АВТОТРИМ | ПИТАНИЕ | …): położenia, stop, chwytak, przegub, zamki
            An28Skin.Panel(new Rect(10, 10, 680, 124), null);
            if (Ap28Skin.Rock(new Rect(672, 4, 16, 14), "X", false)) Show = false;
            float top = 20, bot = 126;
            // ПОЛОЖЕНИЕ: lampka nad każdym przyciskiem (świeci, gdy to położenie jest wykonywane)
            float secW = Math.Max(160f, poses.Count * 80f);
            An28Skin.Label(new Rect(20, top, secW, 14), L("ПОЛОЖЕНИЕ", "POŁOŻENIE"), 11);
            for (int i = 0; i < poses.Count; i++)
            {
                float cx = 20 + secW / poses.Count * (i + 0.5f);
                An28Skin.Lamp(new Vector2(cx, 50), 8, An28Skin.LampAmber, runPose == poses[i], null);
                if (An28Skin.RoundButton(new Vector2(cx, 84), 16, Ru ? poses[i].ru : poses[i].pl)) StartPose(poses[i]);
            }
            float x0 = 20 + secW;
            An28Skin.Divider(x0, top, bot);
            // СТОП
            An28Skin.Label(new Rect(x0, top, 90, 14), L("СТОП", "STOP"), 11);
            if (An28Skin.RoundButton(new Vector2(x0 + 45, 74), 20, null, new Color(0.55f, 0.12f, 0.08f))) StopAll();
            x0 += 90; An28Skin.Divider(x0, top, bot);
            // СХВАТ: przełącznik uzbrojenia + lampka ЗАХВАТ + przycisk РАСЦЕП
            An28Skin.Label(new Rect(x0, top, 200, 14), L("СХВАТ", "CHWYTAK"), 11);
            bool na = An28Skin.Toggle(new Vector2(x0 + 36, 78), armed, L("ВЗВЕД.", "UZBR."), L("СНЯТ", "ROZBR."), null, grapple != null && arm != null && !caught);
            if (na != armed && arm != null) arm.Toggle();
            An28Skin.Lamp(new Vector2(x0 + 100, 62), 11, An28Skin.LampGreen, caught, L("ЗАХВАТ", "CHWYT"));
            if (An28Skin.RoundButton(new Vector2(x0 + 160, 72), 15, L("РАСЦЕП", "PUŚĆ"), null, caught))
            {
                if (st.Contains("same vessel")) grapple.ReleaseSameVessel(); else grapple.Release();
            }
            x0 += 200; An28Skin.Divider(x0, top, bot);
            // ШАРНИР
            An28Skin.Label(new Rect(x0, top, 90, 14), L("ШАРНИР", "PRZEGUB"), 11);
            bool nl = An28Skin.Toggle(new Vector2(x0 + 45, 78), loose, L("СВОБОД.", "LUŹNY"), L("ЖЁСТКО", "SZTYWNY"), null, caught);
            if (nl != loose) { if (nl) grapple.SetLoose(); else grapple.LockPivot(); }
            x0 += 90; An28Skin.Divider(x0, top, bot);
            // ЗАМКИ
            float zw = 680 - (x0 - 10) - 6;
            An28Skin.Label(new Rect(x0, top, zw, 14), L("ЗАМКИ", "ZAMKI"), 11);
            bool nz = An28Skin.Toggle(new Vector2(x0 + zw * 0.35f, 78), allLocked, L("ВКЛ", "WŁ"), L("ОТКЛ", "WYŁ"));
            if (nz != allLocked) { runPose = null; foreach (Joint j in joints) if (nz) Lock(j); else Unlock(j); }
            An28Skin.Lamp(new Vector2(x0 + zw * 0.78f, 62), 9, An28Skin.LampAmber, allLocked, null);

            // ---- płyta 2: kamera chwytaka
            float gh = GroupH;
            An28Skin.Panel(new Rect(10, GroupsY, 330, gh), L("КАМЕРА СХВАТА", "KAMERA CHWYTAKA"), true);
            Rect tvr = new Rect(31, GroupsY + 30, TvW, TvH);
            DockingScreen.Tube(px, tvr, tv, tvOn && grapple != null);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, TvW, TvH);
            DockingScreen.Reticle(px, lr, Fovs[zoom], GD, sTvC);
            sTv.normal.textColor = G; sTvR.normal.textColor = G;
            GUI.Label(new Rect(TvW - 160, 5, 152, 14), "Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " м"), sTvR);
            if (grapple == null) { sTvC.normal.textColor = GD; GUI.Label(new Rect(0, TvH / 2 + 20, TvW, 14), L("НЕТ СХВАТА", "BRAK CHWYTAKA"), sTvC); }
            else if (!tvOn || tv == null || !tv.Ok) { sTvR.normal.textColor = GD; GUI.Label(new Rect(TvW - 168, TvH - 18, 160, 14), tv != null && tv.Error != null ? "ТВ: " + tv.Error : L("ТВ ВЫКЛ", "TV WYŁ."), sTvR); }
            GUI.EndGroup();
            float ky = tvr.yMax + 50;
            int z2 = An28Skin.Knob(new Vector2(120, ky), 18, new[] { "60°", "25°" }, zoom, L("ПОЛЕ ЗРЕНИЯ", "POLE WIDZENIA"));
            if (z2 != zoom) { zoom = z2; Save(); }
            bool nt = An28Skin.Toggle(new Vector2(250, ky - 2), tvOn, L("ВКЛ", "WŁ"), L("ОТКЛ", "WYŁ"), "ТВ");
            if (nt != tvOn) tvOn = nt;

            // ---- płyta 3: przeguby + pokrętło prędkości
            float gx = 350, gw = 340;
            An28Skin.Panel(new Rect(gx, GroupsY, gw, gh), L("ЗВЕНЬЯ · УГОЛ / ЗАДАН.", "PRZEGUBY · KĄT / ZADANY"), true);
            GUIStyle sn = Ap28Skin.Text(10, An28Skin.Ink, TextAnchor.MiddleLeft);
            GUIStyle stg = Ap28Skin.Text(11, Ap28Skin.StatusText, TextAnchor.MiddleRight, true);
            for (int i = 0; i < joints.Count; i++)
            {
                Joint j = joints[i];
                if (j.servo == null) continue;
                float y = GroupsY + 36 + i * 36;
                GUI.Label(new Rect(gx + 14, y + 4, 92, 20), Ru ? j.ru : j.pl, sn);
                string ang = Mathf.Clamp(Mathf.Round(j.servo.currentAngle), -999f, 999f).ToString("+000;-000", Inv);
                Ap28Skin.Counter(gx + 106, y, ang, 12f, 20f);
                GUI.Label(new Rect(gx + 168, y + 4, 42, 20), j.servo.targetAngle.ToString("+0;-0", Inv), stg);
                if (Ap28Skin.Rock(new Rect(gx + 216, y + 5, 22, 18), "◄", true)) j.hold = -1;
                if (Ap28Skin.Rock(new Rect(gx + 240, y + 5, 22, 18), "■", false)) { runPose = null; SetTarget(j, j.servo.currentAngle); }
                if (Ap28Skin.Rock(new Rect(gx + 264, y + 5, 22, 18), "►", true)) j.hold = 1;
                bool locked = j.servo.servoIsLocked;
                if (An28Skin.Lamp(new Vector2(gx + 308, y + 14), 8, An28Skin.LampAmber, locked, null, true))
                { if (locked) Unlock(j); else { runPose = null; Lock(j); } }
            }
            float sy = GroupsY + gh - 58;
            An28Skin.HDivider(gx + 14, gx + gw - 14, sy - 56);
            int ns = An28Skin.Knob(new Vector2(gx + gw / 2, sy), 18, new[] { "2", "10", "30" }, speed, L("СКОРОСТЬ ПРИВОДОВ, °/С", "PRĘDKOŚĆ NAPĘDÓW, °/S"));
            if (ns != speed) { speed = ns; Save(); }

            // ---- płyta 4: bursztynowy wyświetlacz stanu
            float py = GroupsY + gh + 10;
            An28Skin.Panel(new Rect(10, py, 680, 64), null);
            string l1 = string.IsNullOrEmpty(seqMsg) ? L("ГОТОВ К РАБОТЕ", "GOTOWY DO PRACY") : seqMsg;
            string gs = grapple == null ? L("НЕТ СХВАТА", "BRAK CHWYTAKA") : caught ? (loose ? L("ЗАХВАТ · СВОБОДНО", "CHWYCONY · LUŹNY") : L("ЗАХВАТ", "CHWYCONY")) : armed ? L("ВЗВЕДЁН", "UZBROJONY") : L("НЕ ВЗВЕДЁН", "ROZBROJONY");
            string l2 = L("СХВАТ ", "CHWYTAK ") + gs + "   Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " М") + "   " + L("ЗАМКИ ", "ZAMKI ") + (allLocked ? L("ВКЛ", "WŁ") : L("СНЯТЫ", "ZDJĘTE"));
            Ap28Skin.Status(new Rect(26, py + 10, 648, 44), (l1 + "\n" + l2).ToUpperInvariant());
            GUI.DragWindow(new Rect(0, 0, W, 10));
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
