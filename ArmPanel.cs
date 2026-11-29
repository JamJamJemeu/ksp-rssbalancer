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
        private const float W = 600f;
        private const float TvW = 320f, TvH = 240f;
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

        private float TapeY { get { return Math.Max(332f, 262f + ((poses.Count + 1) / 2) * 28f + 34f); } }
        private float WinH { get { return TapeY + 32f + 14f + joints.Count * 38f + 18f; } }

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
            GUI.DrawTexture(new Rect(0, 0, W, H), SovietSkin.Metal);
            Screw(6, 6); Screw(W - 18, 6); Screw(6, H - 18); Screw(W - 18, H - 18);
            Rect plate = new Rect(16, 12, W - 80, 26);
            GUI.DrawTexture(plate, SovietSkin.Plate);
            GUI.Label(new Rect(plate.x + 10, plate.y, 330, plate.height), L("ПУЛЬТ УПРАВЛЕНИЯ МАНИПУЛЯТОРОМ", "PULPIT MANIPULATORA (ПУМ)"), sPlate);
            GUI.Label(new Rect(plate.x + 320, plate.y, plate.width - 328, plate.height), armName, sPlateR);
            if (GUI.Button(new Rect(W - 58, 13, 40, 24), "X", sBtn)) Show = false;
            Color G = SovietSkin.Phosphor, GD = SovietSkin.PhosphorDim;

            // ---- kineskop: kamera chwytaka
            Rect tvr = new Rect(22, 52, TvW, TvH);
            DockingScreen.Tube(px, tvr, tv, tvOn && grapple != null);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, TvW, TvH);
            DockingScreen.Reticle(px, lr, Fovs[zoom], GD, sTvC);
            sTv.normal.textColor = G; sTvR.normal.textColor = G;
            SovietSkin.Glow(new Rect(8, 6, 200, 14), L("КАМЕРА СХВАТА", "KAMERA CHWYTAKA"), sTv);
            SovietSkin.Glow(new Rect(TvW - 160, 6, 152, 14), "Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " м"), sTvR);
            if (grapple == null) { sTvC.normal.textColor = GD; GUI.Label(new Rect(0, TvH / 2 + 20, TvW, 14), L("НЕТ СХВАТА", "BRAK CHWYTAKA"), sTvC); }
            else if (!tvOn || tv == null || !tv.Ok) { sTvR.normal.textColor = GD; GUI.Label(new Rect(TvW - 168, TvH - 20, 160, 14), tv != null && tv.Error != null ? "ТВ: " + tv.Error : L("ТВ ВЫКЛ", "TV WYŁ."), sTvR); }
            GUI.EndGroup();
            DockingScreen.TubeGlass(tvr);
            float by = tvr.yMax + 10;
            for (int i = 0; i < Fovs.Length; i++)
                if (GUI.Button(new Rect(22 + i * 56, by, 52, 22), zoom == i ? "[" + Fovs[i].ToString("0", Inv) + "°]" : Fovs[i].ToString("0", Inv) + "°", sBtn)) { zoom = i; Save(); }
            if (GUI.Button(new Rect(22 + 2 * 56 + 8, by, 80, 22), tvOn ? L("ТВ ВЫКЛ", "TV WYŁ.") : L("ТВ ВКЛ", "TV WŁ."), sBtn)) tvOn = !tvOn;

            // ---- prawa kolumna: chwytak, prędkość, położenia
            float cx = tvr.xMax + 18, cw = W - cx - 18;
            SovietSkin.Printed(new Rect(cx, 50, cw, 14), L("СХВАТ", "CHWYTAK"), sCap);
            ModuleAnimateGeneric arm = ArmAnim();
            bool armed = arm == null || arm.animTime > 0.99f;
            string st = grapple != null ? grapple.state ?? "" : "";
            bool caught = st.StartsWith("Grappled");
            Lamp(cx + 4, 70, armed && grapple != null, false, L("ВЗВЕДЁН", "UZBROJONY"));
            Lamp(cx + 128, 70, caught, false, L("ЗАХВАТ", "CHWYCONY"));
            Lamp(cx + 4, 94, caught && grapple.IsLoose(), true, L("СВОБОДНО", "LUŹNY"));
            Lamp(cx + 128, 94, st == "Ready" && armed, false, L("ГОТОВ", "GOTOWY"));
            float bw = (cw - 8) / 2;
            GUI.enabled = grapple != null && arm != null && !caught;
            if (GUI.Button(new Rect(cx, 120, bw, 24), armed ? L("СНЯТЬ ВЗВОД", "ROZBRÓJ") : L("ВЗВЕСТИ", "UZBRÓJ"), sBtn)) arm.Toggle();
            GUI.enabled = caught;
            if (GUI.Button(new Rect(cx + bw + 8, 120, bw, 24), L("РАСЦЕПИТЬ", "PUŚĆ"), sBtn))
            {
                if (st.Contains("same vessel")) grapple.ReleaseSameVessel(); else grapple.Release();
            }
            if (GUI.Button(new Rect(cx, 148, bw, 24), L("СВОБОДНО", "LUŹNY"), sBtn)) grapple.SetLoose();
            if (GUI.Button(new Rect(cx + bw + 8, 148, bw, 24), L("ЖЁСТКО", "SZTYWNY"), sBtn)) grapple.LockPivot();
            GUI.enabled = true;

            SovietSkin.Printed(new Rect(cx, 182, cw, 14), L("СКОРОСТЬ ПРИВОДОВ", "PRĘDKOŚĆ NAPĘDÓW"), sCap);
            string[] sp = { L("ТОЧНО", "WOLNO"), L("НОРМ", "NORM."), L("БЫСТРО", "SZYBKO") };
            float sw = (cw - 8) / 3;
            for (int i = 0; i < 3; i++)
                if (GUI.Button(new Rect(cx + i * (sw + 4), 200, sw, 24), (speed == i ? "►" : "") + sp[i], sBtn)) { speed = i; Save(); }
            sUnit.alignment = TextAnchor.MiddleCenter;
            GUI.Label(new Rect(cx, 226, cw, 14), Speeds[speed].ToString("0", Inv) + " °/с", sUnit);
            sUnit.alignment = TextAnchor.MiddleLeft;

            SovietSkin.Printed(new Rect(cx, 244, cw, 14), L("ПОЛОЖЕНИЯ", "POŁOŻENIA"), sCap);
            float py = 262;
            for (int i = 0; i < poses.Count; i++)
            {
                Rect b = new Rect(cx + (i % 2) * (bw + 8), py + (i / 2) * 28, bw, 24);
                if (GUI.Button(b, (runPose == poses[i] ? "►" : "") + (Ru ? poses[i].ru : poses[i].pl), sBtn)) StartPose(poses[i]);
            }
            float py2 = py + ((poses.Count + 1) / 2) * 28;
            if (GUI.Button(new Rect(cx, py2, bw, 24), L("СТОП", "STOP"), sBtn)) StopAll();
            if (GUI.Button(new Rect(cx + bw + 8, py2, bw, 24), L("ЗАМКИ", "ZAMKI") + " " + (AllLocked() ? L("СНЯТЬ", "ZDEJMIJ") : L("ВКЛ", "WŁĄCZ")), sBtn))
            {
                bool lockAll = !AllLocked();
                runPose = null;
                foreach (Joint j in joints) if (lockAll) Lock(j); else Unlock(j);
            }

            // ---- taśma komunikatu
            Rect amb = new Rect(22, TapeY, W - 44, 22);
            GUI.DrawTexture(amb, SovietSkin.Amber);
            GUIStyle sa = SovietSkin.Style(10, SovietSkin.AmberText, TextAnchor.MiddleLeft);
            SovietSkin.Glow(new Rect(amb.x + 6, amb.y + 3, amb.width - 10, 16), string.IsNullOrEmpty(seqMsg) ? L("ГОТОВ К РАБОТЕ", "GOTOWY") : seqMsg, sa);
            GUI.DrawTexture(amb, SovietSkin.AmberOverlay);

            // ---- przeguby
            float jy = TapeY + 36;
            SovietSkin.Printed(new Rect(22, jy - 4, 150, 14), L("ЗВЕНО", "PRZEGUB"), sCap);
            SovietSkin.Printed(new Rect(176, jy - 4, 120, 14), L("УГОЛ", "KĄT"), sCap);
            SovietSkin.Printed(new Rect(300, jy - 4, 70, 14), L("ЗАДАН.", "ZADANY"), sCap);
            SovietSkin.Printed(new Rect(380, jy - 4, 140, 14), L("УПРАВЛЕНИЕ", "STEROWANIE"), sCap);
            SovietSkin.Printed(new Rect(516, jy - 4, 70, 14), L("ЗАМОК", "ZAMEK"), sCap);
            for (int i = 0; i < joints.Count; i++)
            {
                Joint j = joints[i];
                if (j.servo == null) continue;
                float y = jy + 14 + i * 38;
                SovietSkin.Printed(new Rect(22, y + 6, 150, 18), Ru ? j.ru : j.pl, sName);
                DrumAngle(176, y + 2, j.servo.currentAngle);
                sTvR.normal.textColor = SovietSkin.AmberText;
                GUI.DrawTexture(new Rect(300, y + 2, 70, 26), SovietSkin.Slot);
                SovietSkin.Glow(new Rect(300, y + 6, 64, 18), j.servo.targetAngle.ToString("+0.0;-0.0", Inv), sTvR);
                if (GUI.RepeatButton(new Rect(380, y + 2, 32, 26), "◄", sBtnSm)) j.hold = -1;
                if (GUI.Button(new Rect(415, y + 2, 32, 26), "■", sBtnSm)) { runPose = null; SetTarget(j, j.servo.currentAngle); }
                if (GUI.RepeatButton(new Rect(450, y + 2, 32, 26), "►", sBtnSm)) j.hold = 1;
                if (GUI.Button(new Rect(485, y + 2, 26, 26), "0", sBtnSm)) { runPose = null; Unlock(j); SetTarget(j, 0); }
                bool locked = j.servo.servoIsLocked;
                GUI.DrawTexture(new Rect(518, y + 2, 26, 26), locked ? SovietSkin.LampAmber : SovietSkin.LampOff);
                if (GUI.Button(new Rect(546, y + 3, 36, 24), locked ? L("СН.", "ZDJ") : L("ВКЛ", "WŁ"), sBtn)) { if (locked) Unlock(j); else { runPose = null; Lock(j); } }
            }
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
