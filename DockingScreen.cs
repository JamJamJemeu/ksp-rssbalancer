using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Pulpit zbliżenia i dokowania „КУРС / ТОРУ” w stylu radzieckim – na wzór konsoli Neptun Sojuza
    /// i telewizyjnego trybu ТОРУ: kineskop z obrazem z kamery portu (albo ze statku) i celownikiem
    /// jak w peryskopie ВСК (krzyż + kręgi kątowe), na nim znak tarczy dokowania celu – romb w miejscu portu
    /// i krzyż na wysięgniku przesunięty o błąd ustawienia (jak prawdziwa tarcza z krzyżem nad krążkiem).
    /// Obok liczniki: Д (odległość), Д' (prędkość zbliżania), przesunięcia boczne i ich prędkości,
    /// kąty niewspółosiowości φ/ψ/γ, prędkości kątowe ω oraz wykres fazowy Д–Д' z korytarzem prędkości.
    /// Lampki: ЦЕЛЬ, ПРИЧАЛ (&lt; 50 m), КАСАНИЕ (&lt; 1 m), СЦЕПКА (zadokowany), СКОРОСТЬ (za szybko).
    /// Okno pokazuje się samo, gdy jest wybrany cel bliżej niż 20 km (i pulpit jest włączony w ustawieniach).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class DockingScreen : MonoBehaviour
    {
        private const int WindowId = 0x52535357;
        private const float W = 700f, H = 466f;
        private const float TvW = 288f, TvH = 216f;
        private const double MaxRange = 20000;
        private static bool show = true, loaded;
        private static int zoom = 0;            // 0: 60°, 1: 20°, 2: 6°
        private static readonly float[] Fovs = { 60f, 20f, 6f };
        private static Rect win = new Rect(760, 80, W, H);
        private static string CfgFile { get { return Path.Combine(Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), "RSSBalancer"), Path.Combine("PluginData", "docking.cfg")); } }
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private GUIStyle sWin, sPlate, sPlateR, sCap, sDrum, sUnit, sLamp, sBtn, sTv, sTvC, sTvR;
        private bool styled;
        private Texture2D px;
        private TvFeed tv;
        private bool tvOn = true;
        private readonly List<Vector2> trail = new List<Vector2>();
        private double trailT;

        // wyliczone dane
        private bool has;
        private string tgtName = "";
        private double D, Dr, closing, x, y, vx, vy, az, el, phi, psi, gam, wx, wy, wz;
        private bool tgtIsPort, docked;
        private Vector3 camPos, camFwd, camUp, tPos, tFwd;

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
                if (int.TryParse(n.GetValue("zoom"), out z)) zoom = Mathf.Clamp(z, 0, 2);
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
                n.AddValue("zoom", zoom.ToString(Inv));
                n.Save(CfgFile);
            }
            catch { }
        }

        private static bool Ru { get { return BalancerSettings.TelemetryRussian; } }
        private static string L(string ru, string pl) { return Ru ? ru : pl; }

        private void OnDestroy() { if (tv != null) tv.Dispose(); }

        // ------------------------------------------------------------------ geometria

        /// <summary>Wylicza układ odniesienia i dane względne. Zwraca false, gdy nie ma celu w zasięgu.</summary>
        private bool Compute(Vessel v)
        {
            has = false;
            ITargetable t = v.targetObject;
            if (t == null) return false;
            Transform tt = t.GetTransform();
            if (tt == null) return false;

            // nasz punkt odniesienia: port dokowania „Steruj stąd” albo część sterująca
            Part rp = v.GetReferenceTransformPart();
            ModuleDockingNode ourPort = rp != null ? rp.FindModuleImplementing<ModuleDockingNode>() : null;
            Vector3 org, axis, up;
            if (ourPort != null && ourPort.nodeTransform != null)
            {
                org = ourPort.nodeTransform.position; axis = ourPort.nodeTransform.forward; up = ourPort.nodeTransform.up;
                docked = ourPort.state != null && ourPort.state.StartsWith("Docked");
            }
            else
            {
                Transform r = v.ReferenceTransform;
                org = r.position; axis = r.up; up = -r.forward;
                docked = false;
            }

            ModuleDockingNode tp = t as ModuleDockingNode;
            tgtIsPort = tp != null && tp.nodeTransform != null;
            if (tgtIsPort) { tPos = tp.nodeTransform.position; tFwd = tp.nodeTransform.forward; }
            else { tPos = tt.position; tFwd = -axis; }
            tgtName = t.GetDisplayName();
            if (tgtName != null) tgtName = tgtName.Replace("<b>", "").Replace("</b>", "");

            Quaternion q = Quaternion.LookRotation(axis, up);
            Vector3 right = q * Vector3.right, upv = q * Vector3.up;
            Vector3 r3 = tPos - org;
            Dr = r3.magnitude;
            if (Dr > MaxRange) return false;
            Vector3d vrel = t.GetObtVelocity() - v.obt_velocity;
            Vector3 vr = (Vector3)vrel;
            D = Vector3.Dot(r3, axis);
            x = Vector3.Dot(r3, right); y = Vector3.Dot(r3, upv);
            closing = Dr > 1e-3 ? -Vector3.Dot(vr, r3 / (float)Dr) : 0;
            vx = Vector3.Dot(vr, right); vy = Vector3.Dot(vr, upv);
            az = Math.Atan2(x, Math.Max(1e-3, D)) * Mathf.Rad2Deg;
            el = Math.Atan2(y, Math.Max(1e-3, D)) * Mathf.Rad2Deg;
            // niewspółosiowość: oś naszego portu powinna być przeciwna do osi portu celu
            Vector3 want = -tFwd;
            phi = Math.Atan2(Vector3.Dot(want, upv), Vector3.Dot(want, axis)) * Mathf.Rad2Deg;      // tangaż
            psi = Math.Atan2(Vector3.Dot(want, right), Vector3.Dot(want, axis)) * Mathf.Rad2Deg;    // odchylenie
            gam = 0;
            if (tgtIsPort)
            {
                Vector3 tu = Vector3.ProjectOnPlane(tp.nodeTransform.up, axis);
                if (tu.sqrMagnitude > 1e-6) gam = Vector3.SignedAngle(upv, tu, axis);
            }
            Vector3 w = v.angularVelocity * Mathf.Rad2Deg;   // x tangaż, y przechylenie, z odchylenie
            wx = w.x; wy = w.y; wz = w.z;
            camPos = org + axis * 0.05f; camFwd = axis; camUp = upv;
            has = true;
            return true;
        }

        /// <summary>Korytarz prędkości zbliżania (m/s) dla odległości d: dolna i górna granica.</summary>
        private static double VLo(double d) { return 0.03 + d / 500.0; }
        private static double VHi(double d) { return 0.15 + d / 100.0; }

        // ------------------------------------------------------------------ Unity

        private void LateUpdate()
        {
            Load();
            Vessel v = FlightGlobals.ActiveVessel;
            if (!show || v == null || !Compute(v)) return;
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            if (tvOn)
            {
                if (tv == null) tv = new TvFeed((int)TvW, (int)TvH) { Near = 0.05f };
                tv.Fov = Fovs[zoom];
                tv.Render(camPos, camFwd, camUp);
            }
            if (Time.time - trailT > 0.5)
            {
                trailT = Time.time;
                trail.Add(new Vector2((float)Dr, (float)closing));
                if (trail.Count > 240) trail.RemoveAt(0);
            }
        }

        private void OnGUI()
        {
            Load();
            Vessel v = FlightGlobals.ActiveVessel;
            if (!show || v == null || !has) return;
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            TelemetryWindow.EnsureSkin();
            if (!styled) MakeStyles();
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
            sDrum = SovietSkin.Style(14, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sUnit = SovietSkin.Style(10, SovietSkin.Brass, TextAnchor.MiddleLeft);
            sLamp = SovietSkin.Style(10, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sBtn = SovietSkin.Style(10, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sBtn.normal.background = SovietSkin.Button; sBtn.hover.background = SovietSkin.Button;
            sBtn.active.background = SovietSkin.ButtonOn; sBtn.border = new RectOffset(3, 3, 3, 3);
            sTv = SovietSkin.Style(11, SovietSkin.Phosphor, TextAnchor.MiddleLeft);
            sTvC = SovietSkin.Style(10, SovietSkin.Phosphor, TextAnchor.MiddleCenter);
            sTvR = SovietSkin.Style(11, SovietSkin.Phosphor, TextAnchor.MiddleRight);
        }

        // ------------------------------------------------------------------ rysowanie (wspólne z pulpitem ramienia)

        internal static void Line(Texture2D px, Vector2 a, Vector2 b, Color c, float w = 1.5f)
        {
            Vector2 d = b - a; float len = d.magnitude; if (len < 0.1f) return;
            float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            Matrix4x4 m = GUI.matrix; Color oc = GUI.color;
            GUI.color = c;
            GUIUtility.RotateAroundPivot(ang, a);
            GUI.DrawTexture(new Rect(a.x, a.y - w / 2, len, w), px);
            GUI.matrix = m; GUI.color = oc;
        }
        internal static void Circle(Texture2D px, Vector2 c, float r, Color col, float w = 1.2f, int n = 36)
        {
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2 / n, a1 = (i + 1) * Mathf.PI * 2 / n;
                Line(px, c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, col, w);
            }
        }
        internal static void Fill(Texture2D px, Rect r, Color c) { Color oc = GUI.color; GUI.color = c; GUI.DrawTexture(r, px); GUI.color = oc; }

        /// <summary>Kineskop: czarne tło, obraz z kamery (lekko zielony, jak monochromatyczny TV), maska i odblask.</summary>
        internal static void Tube(Texture2D px, Rect r, TvFeed tv, bool on)
        {
            Ap28Skin.TvBezel(r);
            Fill(px, r, new Color(0.027f, 0.063f, 0.035f));
            if (on && tv != null && tv.Ok)
            {
                Color oc = GUI.color;
                GUI.color = new Color(0.80f, 0.93f, 0.82f, 1f);
                GUI.DrawTexture(r, tv.Texture, ScaleMode.StretchToFill, false);
                GUI.color = oc;
            }
        }
        internal static void TubeGlass(Rect r) { }

        /// <summary>Celownik peryskopu ВСК: krzyż z podziałką i kręgi co 2°/5°/10° (dla bieżącego pola widzenia).</summary>
        internal static void Reticle(Texture2D px, Rect r, float fov, Color c, GUIStyle lbl)
        {
            Vector2 ctr = r.center;
            float k = (r.height / 2) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            Line(px, new Vector2(r.xMin + 8, ctr.y), new Vector2(ctr.x - 10, ctr.y), c, 1.2f);
            Line(px, new Vector2(ctr.x + 10, ctr.y), new Vector2(r.xMax - 8, ctr.y), c, 1.2f);
            Line(px, new Vector2(ctr.x, r.yMin + 8), new Vector2(ctr.x, ctr.y - 10), c, 1.2f);
            Line(px, new Vector2(ctr.x, ctr.y + 10), new Vector2(ctr.x, r.yMax - 8), c, 1.2f);
            float[] rings = fov > 30 ? new[] { 5f, 10f, 20f } : fov > 10 ? new[] { 2f, 5f } : new[] { 0.5f, 1f, 2f };
            foreach (float a in rings)
            {
                float rr = k * Mathf.Tan(a * Mathf.Deg2Rad);
                if (rr > r.height / 2 - 4) continue;
                Circle(px, ctr, rr, new Color(c.r, c.g, c.b, 0.55f), 1f, 48);
                lbl.normal.textColor = new Color(c.r, c.g, c.b, 0.8f);
                GUI.Label(new Rect(ctr.x + rr * 0.72f + 2, ctr.y - rr * 0.72f - 14, 40, 12), a.ToString("0.#", Inv) + "°", lbl);
            }
            // podziałka na krzyżu co 1° (wąskie pole) albo co 5°
            float step = fov > 30 ? 5f : fov > 10 ? 1f : 0.5f;
            for (float a = step; a < fov / 2; a += step)
            {
                float d = k * Mathf.Tan(a * Mathf.Deg2Rad);
                if (d > r.width / 2 - 8) break;
                foreach (float s in new[] { -1f, 1f })
                {
                    Line(px, new Vector2(ctr.x + s * d, ctr.y - 3), new Vector2(ctr.x + s * d, ctr.y + 3), c, 1f);
                    if (d < r.height / 2 - 8) Line(px, new Vector2(ctr.x - 3, ctr.y + s * d), new Vector2(ctr.x + 3, ctr.y + s * d), c, 1f);
                }
            }
        }

        /// <summary>Rzutuje kierunek (kąty od osi, °) na ekran o polu widzenia fov (pionowym).</summary>
        internal static Vector2 Project(Rect r, float fov, double azDeg, double elDeg)
        {
            float k = (r.height / 2) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            return new Vector2(r.center.x + k * Mathf.Tan((float)azDeg * Mathf.Deg2Rad), r.center.y - k * Mathf.Tan((float)elDeg * Mathf.Deg2Rad));
        }

        private void DrawWindow(int id)
        {
            if (!PanelArt.Ok) { DrawWindowFallback(id); return; }
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !has) return;
            PanelArt.Sprite("bg_dock", new Rect(0, 0, W, H));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim, Y = new Color(1f, 0.84f, 0.25f), R = new Color(1f, 0.35f, 0.3f);
            float fov = Fovs[zoom];
            bool tooFast = closing > VHi(Dr);
            bool blink = (Time.realtimeSinceStartup % 1f) < 0.5f;

            // ---- TV ВСК
            Rect tvr = new Rect(34, 41, 282, 210);
            if (tvOn && tv != null && tv.Ok)
            {
                Color oc = GUI.color; GUI.color = new Color(0.80f, 0.93f, 0.82f, 1f);
                GUI.DrawTexture(tvr, tv.Texture, ScaleMode.StretchToFill, false);
                GUI.color = oc;
            }
            else Fill(px, tvr, new Color(0.027f, 0.063f, 0.035f));
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, tvr.width, tvr.height);
            Reticle(px, lr, fov, GD, sTvC);
            Vector2 p0 = Project(lr, fov, az, el);
            float rr = Mathf.Clamp((float)(Math.Atan2(Math.Max(0.6, 0.05 * Dr), Math.Max(Dr, 0.1)) * (lr.height / 2) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad)), 9f, 70f);
            Vector2 off = new Vector2((float)-psi, (float)phi) * (rr / 5f);
            if (off.magnitude > rr * 2f) off = off.normalized * rr * 2f;
            Vector2 p1 = p0 + off;
            if (D > 0)
            {
                Line(px, p0 + new Vector2(0, -rr), p0 + new Vector2(rr, 0), G, 1.6f); Line(px, p0 + new Vector2(rr, 0), p0 + new Vector2(0, rr), G, 1.6f);
                Line(px, p0 + new Vector2(0, rr), p0 + new Vector2(-rr, 0), G, 1.6f); Line(px, p0 + new Vector2(-rr, 0), p0 + new Vector2(0, -rr), G, 1.6f);
                float cr = rr * 0.6f;
                Line(px, p1 + new Vector2(-cr, 0), p1 + new Vector2(cr, 0), Y, 2f); Line(px, p1 + new Vector2(0, -cr), p1 + new Vector2(0, cr), Y, 2f);
            }
            else PanelArt.Text(lr.width / 2, lr.height / 2 - 30, "ЦЕЛЬ ПОЗАДИ", 11, R, 1);
            PanelArt.Text(8, 12, "Д " + Dist(Dr).ToUpperInvariant(), 11, G);
            PanelArt.Text(lr.width - 8, 12, "Д' " + closing.ToString("+0.00;-0.00", Inv), 11, G, 2);
            if (!tvOn || tv == null || !tv.Ok)
                PanelArt.Text(lr.width - 8, lr.height - 12, tv != null && tv.Error != null ? "ТВ: " + tv.Error : "ТВ ОТКЛ", 10, GD, 2);
            GUI.EndGroup();
            PanelArt.Sprite("glass_tv", tvr);
            int nz = PanelArt.Knob(new Vector2(120, 318), 16, 3, zoom, px);
            if (nz != zoom) { zoom = nz; Save(); }
            tvOn = PanelArt.Lever(new Vector2(250, 318), tvOn);

            // ---- КУРС: lampki, sygnalizacja, odległość i prędkość
            PanelArt.Ann("СКОРОСТЬ", 534, 18, tooFast && blink);
            PanelArt.Ann("РАССОГЛ", 602, 18, Math.Abs(phi) > 5 || Math.Abs(psi) > 5);
            if (Ap28Skin.Rock(new Rect(672, 2, 16, 14), "X", false)) Show = false;
            string[] lcol = { "green", "green", "amber", "green" };
            bool[] lo = { true, Dr < 50, Dr < 1.0 || docked, docked };
            for (int i = 0; i < 4; i++) PanelArt.Lamp(new Vector2(392 + i * 85, 58), 28, lcol[i], lo[i]);
            ArtCounters(350, 106, 340, new[] { Dist5(Dr), Signed(closing, 2) }, new[] { Dr < 1000 ? "Д, М" : "Д, КМ", "Д', М/С" }, true);

            // ---- СМЕЩ. · РАССОГЛ.
            ArtCounters(350, 226, 340, new[] { Signed(x, 1), Signed(y, 1), Signed(vx, 2), Signed(vy, 2) }, new[] { "X, М", "Y, М", "VX, М/С", "VY, М/С" }, false);
            ArtCounters(350, 304, 340, new[] { Signed(phi, 1), Signed(psi, 1), tgtIsPort ? Signed(gam, 0) : "+000" }, new[] { "φ, °", "ψ, °", "γ, °" }, false);

            // ---- wykres i wyświetlacz
            Phase(new Rect(35, 403, 218, 38), G, GD, Y, false);
            PanelArt.Sprite("glass_plot", new Rect(35, 403, 218, 38));
            string corr = closing > VHi(Dr) ? "ВЫШЕ КОРИДОРА" : closing < VLo(Dr) ? "НИЖЕ КОРИДОРА" : "КОРИДОР НОРМА";
            PanelArt.Status(new Rect(272, 400, 396, 44),
                ((tgtIsPort ? "УЗЕЛ " : "ЦЕЛЬ ") + Trunc(tgtName, 18) + "  Д " + Dist(Dr)).ToUpperInvariant(),
                ("ω " + Signed(wx, 2) + " " + Signed(wy, 2) + " " + Signed(wz, 2) + "  " + corr).ToUpperInvariant());
            GUI.DragWindow(new Rect(0, 0, W, 30));
        }

        private static void ArtCounters(float x0, float y0, float width, string[] vals, string[] caps, bool big)
        {
            float slot = width / vals.Length, h = big ? 26 : 20;
            for (int i = 0; i < vals.Length; i++)
            {
                float w = PanelArt.CounterWidth(vals[i], big);
                PanelArt.Counter(x0 + i * slot + (slot - w) / 2f, y0, vals[i], big);
                PanelArt.Text(x0 + i * slot + slot / 2f, y0 + h + 16, caps[i], 9, PanelArt.Ink, 1, 1.6f);
            }
        }

        private void DrawWindowFallback(int id)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !has) return;
            An28Skin.Background(new Rect(0, 0, W, H));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim, Y = new Color(1f, 0.84f, 0.25f), R = new Color(1f, 0.35f, 0.3f);
            float fov = Fovs[zoom];
            bool tooFast = closing > VHi(Dr);
            bool blink = (Time.realtimeSinceStartup % 1f) < 0.5f;

            // ---- płyta 1: telewizor ВСК, pokrętło pola widzenia, przełącznik TV
            An28Skin.Panel(new Rect(10, 10, 330, 368), L("ТВ · ВСК", "TV · ВСК"), true);
            Rect tvr = new Rect(31, 38, TvW, TvH);
            Tube(px, tvr, tv, tvOn);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, TvW, TvH);
            Reticle(px, lr, fov, GD, sTvC);
            Vector2 p0 = Project(lr, fov, az, el);
            float rr = Mathf.Clamp((float)(Math.Atan2(Math.Max(0.6, 0.05 * Dr), Math.Max(Dr, 0.1)) * (TvH / 2) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad)), 9f, 70f);
            Vector2 off = new Vector2((float)-psi, (float)phi) * (rr / 5f);
            if (off.magnitude > rr * 2f) off = off.normalized * rr * 2f;
            Vector2 p1 = p0 + off;
            if (D > 0)
            {
                Line(px, p0 + new Vector2(0, -rr), p0 + new Vector2(rr, 0), G, 1.6f); Line(px, p0 + new Vector2(rr, 0), p0 + new Vector2(0, rr), G, 1.6f);
                Line(px, p0 + new Vector2(0, rr), p0 + new Vector2(-rr, 0), G, 1.6f); Line(px, p0 + new Vector2(-rr, 0), p0 + new Vector2(0, -rr), G, 1.6f);
                float cr = rr * 0.6f;
                Line(px, p1 + new Vector2(-cr, 0), p1 + new Vector2(cr, 0), Y, 2f); Line(px, p1 + new Vector2(0, -cr), p1 + new Vector2(0, cr), Y, 2f);
            }
            else
            {
                sTvC.normal.textColor = R;
                GUI.Label(new Rect(0, TvH / 2 - 30, TvW, 14), L("ЦЕЛЬ ПОЗАДИ", "CEL Z TYŁU"), sTvC);
            }
            sTv.normal.textColor = G; sTvR.normal.textColor = G;
            GUI.Label(new Rect(8, 5, 140, 14), "Д " + Dist(Dr), sTv);
            GUI.Label(new Rect(TvW - 148, 5, 140, 14), "Д' " + closing.ToString("+0.00;-0.00", Inv), sTvR);
            if (!tvOn || tv == null || !tv.Ok)
            {
                sTvR.normal.textColor = GD;
                GUI.Label(new Rect(TvW - 168, TvH - 18, 160, 14), tv != null && tv.Error != null ? "ТВ: " + tv.Error : L("ТВ ВЫКЛ", "TV WYŁ."), sTvR);
            }
            GUI.EndGroup();
            An28Skin.HDivider(24, 326, 266);
            int nz = An28Skin.Knob(new Vector2(120, 318), 18, new[] { "60°", "20°", "6°" }, zoom, L("ПОЛЕ ЗРЕНИЯ", "POLE WIDZENIA"));
            if (nz != zoom) { zoom = nz; Save(); }
            bool nt = An28Skin.Toggle(new Vector2(250, 316), tvOn, L("ВКЛ", "WŁ"), L("ОТКЛ", "WYŁ"), "ТВ");
            if (nt != tvOn) tvOn = nt;

            // ---- płyta 2: lampki stanu i odległość / prędkość
            An28Skin.Panel(new Rect(350, 10, 340, 176), "КУРС");
            Ap28Skin.Ann(new Rect(560, 18, 50, 16), "СКОРОСТЬ", Ap28Skin.Lens.Red, tooFast && blink);
            Ap28Skin.Ann(new Rect(616, 18, 50, 16), "РАССОГЛ.", Ap28Skin.Lens.Red, Math.Abs(phi) > 5 || Math.Abs(psi) > 5);
            if (Ap28Skin.Rock(new Rect(672, 4, 16, 14), "X", false)) Show = false;
            string[] ln = { "ЦЕЛЬ", "ПРИЧАЛ", "КАСАНИЕ", "СЦЕПКА" };
            Color[] lc = { An28Skin.LampGreen, An28Skin.LampGreen, An28Skin.LampAmber, An28Skin.LampGreen };
            bool[] lo = { true, Dr < 50, Dr < 1.0 || docked, docked };
            for (int i = 0; i < 4; i++) An28Skin.Lamp(new Vector2(392 + i * 85, 60), 12, lc[i], lo[i], ln[i]);
            Counters(350, 106, 340, new[] { Dist5(Dr), Signed(closing, 2) }, new[] { Dr < 1000 ? "Д, М" : "Д, КМ", "Д', М/С" }, 14f, 26f);

            // ---- płyta 3: przesunięcia boczne i niewspółosiowość
            An28Skin.Panel(new Rect(350, 196, 340, 182), L("СМЕЩ. · РАССОГЛ.", "PRZESUN. · OŚ"));
            Counters(350, 228, 340, new[] { Signed(x, 1), Signed(y, 1), Signed(vx, 2), Signed(vy, 2) }, new[] { "X, М", "Y, М", "VX, М/С", "VY, М/С" }, 11f, 20f);
            An28Skin.HDivider(364, 676, 290);
            Counters(350, 304, 340, new[] { Signed(phi, 1), Signed(psi, 1), tgtIsPort ? Signed(gam, 0) : "----" }, new[] { "φ, °", "ψ, °", "γ, °" }, 11f, 20f);

            // ---- płyta 4: wykres fazowy i bursztynowy wyświetlacz
            An28Skin.Panel(new Rect(10, 388, 680, 68), null);
            Rect ph = new Rect(26, 400, 236, 44);
            Phase(ph, G, GD, Y);
            string corr = closing > VHi(Dr) ? L("ВЫШЕ КОРИДОРА", "ZA SZYBKO") : closing < VLo(Dr) ? L("НИЖЕ КОРИДОРА", "ZA WOLNO") : L("КОРИДОР НОРМА", "KORYTARZ OK");
            string st = (tgtIsPort ? L("УЗЕЛ ", "PORT ") : L("ЦЕЛЬ ", "CEL ")) + Trunc(tgtName, 18) + "  Д " + Dist(Dr) + "\n"
                      + "ω " + Signed(wx, 2) + " " + Signed(wy, 2) + " " + Signed(wz, 2) + "  " + corr;
            Ap28Skin.Status(new Rect(278, 400, 396, 44), st.ToUpperInvariant());

            GUI.DragWindow(new Rect(0, 0, W, 34));
        }

        private static string Trunc(string s, int n) { if (string.IsNullOrEmpty(s)) return ""; return s.Length > n ? s.Substring(0, n - 1) + "…" : s; }

        /// <summary>Rząd liczników bębenkowych rozłożonych równo w szerokości grupy, z podpisami pod spodem.</summary>
        private static void Counters(float x0, float y0, float width, string[] vals, string[] caps, float cw, float ch)
        {
            float slot = width / vals.Length;
            GUIStyle sc = Ap28Skin.Text(9, new Color(Ap28Skin.Ink.r, Ap28Skin.Ink.g, Ap28Skin.Ink.b, 0.8f), TextAnchor.MiddleCenter);
            for (int i = 0; i < vals.Length; i++)
            {
                float w = Ap28Skin.CounterWidth(vals[i], cw);
                float xs = x0 + i * slot + (slot - w) / 2f;
                Ap28Skin.Counter(xs, y0, vals[i], cw, ch);
                GUI.Label(new Rect(x0 + i * slot, y0 + ch + 10, slot, 12), Ap28Skin.Spaced(caps[i]), sc);
            }
        }

        private void Phase(Rect r, Color G, Color GD, Color Y, bool bezel = true)
        {
            if (bezel) Ap28Skin.TvBezel(r);
            Fill(px, r, new Color(0.027f, 0.063f, 0.035f));
            // oś X: log10 Д 0..4 (1 m – 10 km), oś Y: log10 Д' −2..1 (0,01 – 10 m/s)
            Func<double, double, Vector2> P = (d, s) =>
            {
                double lx = Math.Log10(Math.Max(1, Math.Min(10000, d))) / 4.0;
                double ly = (Math.Log10(Math.Max(0.01, Math.Min(10, s))) + 2) / 3.0;
                return new Vector2(r.x + (float)(lx * r.width), r.yMax - (float)(ly * r.height));
            };
            for (int e = 0; e <= 4; e++) { Vector2 a = P(Math.Pow(10, e), 0.01), b = P(Math.Pow(10, e), 10); Line(px, a, b, new Color(GD.r, GD.g, GD.b, 0.35f), 1f); }
            Vector2 lo0 = P(1, VLo(1)), hi0 = P(1, VHi(1));
            for (int i = 1; i <= 40; i++)
            {
                double d = Math.Pow(10, i * 0.1);
                Vector2 lo = P(d, VLo(d)), hi = P(d, VHi(d));
                Line(px, lo0, lo, GD, 1.2f); Line(px, hi0, hi, GD, 1.2f);
                lo0 = lo; hi0 = hi;
            }
            for (int i = 1; i < trail.Count; i++) Line(px, P(trail[i - 1].x, trail[i - 1].y), P(trail[i].x, trail[i].y), new Color(G.r, G.g, G.b, 0.5f), 1.2f);
            Vector2 now = P(Dr, closing);
            Fill(px, new Rect(now.x - 3, now.y - 3, 6, 6), Y);
            sTvR.normal.textColor = GD;
            GUI.Label(new Rect(r.x, r.yMax - 13, r.width - 4, 12), "1 М … 10 КМ", sTvR);
        }

        private static string Dist(double d) { return d < 1000 ? d.ToString("0.0", Inv) + " м" : (d / 1000).ToString("0.00", Inv) + " км"; }
        private static string Dist5(double d) { return d < 1000 ? d.ToString("000.0", Inv) : (d / 1000).ToString("00.00", Inv); }
        private static string Signed(double v, int dec)
        {
            string f = dec == 0 ? "+000;-000" : dec == 1 ? "+00.0;-00.0" : "+0.00;-0.00";
            double lim = dec == 0 ? 999 : dec == 1 ? 99.9 : 9.99;
            return Math.Max(-lim, Math.Min(lim, v)).ToString(f, Inv);
        }
    }
}
