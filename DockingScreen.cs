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
        private const float W = 600f, H = 440f;
        private const float TvW = 320f, TvH = 240f;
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
            GUI.DrawTexture(new Rect(r.x - 6, r.y - 6, r.width + 12, r.height + 12), SovietSkin.Slot);
            Fill(px, r, Color.black);
            if (on && tv != null && tv.Ok)
            {
                Color oc = GUI.color;
                GUI.color = new Color(0.78f, 0.92f, 0.80f, 1f);
                GUI.DrawTexture(r, tv.Texture, ScaleMode.StretchToFill, false);
                GUI.color = oc;
            }
        }
        internal static void TubeGlass(Rect r)
        {
            if (SovietSkin.CrtOverlay != null) GUI.DrawTexture(r, SovietSkin.CrtOverlay);
            if (SovietSkin.Glare != null) GUI.DrawTexture(new Rect(r.x + 4, r.y + 4, r.width - 8, r.height - 8), SovietSkin.Glare);
        }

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
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !has) return;
            GUI.DrawTexture(new Rect(0, 0, W, H), SovietSkin.Metal);
            Screw(6, 6); Screw(W - 18, 6); Screw(6, H - 18); Screw(W - 18, H - 18);
            Rect plate = new Rect(16, 12, W - 80, 26);
            GUI.DrawTexture(plate, SovietSkin.Plate);
            GUI.Label(new Rect(plate.x + 10, plate.y, 260, plate.height), L("ПУЛЬТ СБЛИЖЕНИЯ «КУРС»", "ZBLIŻENIE I DOKOWANIE «КУРС»"), sPlate);
            GUI.Label(new Rect(plate.x + 250, plate.y, plate.width - 258, plate.height), (tgtIsPort ? L("СТЫК. УЗЕЛ: ", "PORT: ") : L("ЦЕЛЬ: ", "CEL: ")) + tgtName, sPlateR);
            if (GUI.Button(new Rect(W - 58, 13, 40, 24), "X", sBtn)) Show = false;

            Color G = SovietSkin.Phosphor, GD = SovietSkin.PhosphorDim, Y = new Color(1f, 0.85f, 0.2f), R = new Color(1f, 0.35f, 0.3f);
            float fov = Fovs[zoom];

            // ---- kineskop TV z celownikiem ВСК
            Rect tvr = new Rect(22, 52, TvW, TvH);
            Tube(px, tvr, tv, tvOn);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, TvW, TvH);
            Reticle(px, lr, fov, GD, sTvC);
            // znak tarczy: romb w miejscu portu celu, krzyż na „wysięgniku” wzdłuż osi portu (przesunięty o błąd ustawienia)
            Vector2 p0 = Project(lr, fov, az, el);
            // krzyż na „wysięgniku” tarczy: przesunięty tak, jak przesunąłby się krzyż prawdziwej tarczy (w stronę, w którą
            // wskazuje oś portu celu), ale w skali kątowej – krawędź rombu = 5° niewspółosiowości (inaczej przy 60° pola nie byłoby widać)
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
            // nadruki na ekranie (jak w ТОРУ): odległość i prędkość
            sTv.normal.textColor = G; sTvR.normal.textColor = G;
            SovietSkin.Glow(new Rect(8, 6, 140, 14), "Д " + Dist(Dr), sTv);
            SovietSkin.Glow(new Rect(TvW - 148, 6, 140, 14), "Д' " + closing.ToString("+0.00;-0.00", Inv) + " м/с", sTvR);
            SovietSkin.Glow(new Rect(8, TvH - 20, 160, 14), L("ПОЛЕ ", "POLE ") + fov.ToString("0", Inv) + "°", sTv);
            if (!tvOn || tv == null || !tv.Ok)
            {
                sTvR.normal.textColor = GD;
                GUI.Label(new Rect(TvW - 168, TvH - 20, 160, 14), tv != null && tv.Error != null ? "ТВ: " + tv.Error : L("ТВ ВЫКЛ", "TV WYŁ."), sTvR);
            }
            GUI.EndGroup();
            TubeGlass(tvr);

            // przyciski kamery
            float by = tvr.yMax + 10;
            for (int i = 0; i < 3; i++)
                if (GUI.Button(new Rect(22 + i * 56, by, 52, 22), zoom == i ? "[" + Fovs[i].ToString("0", Inv) + "°]" : Fovs[i].ToString("0", Inv) + "°", sBtn)) { zoom = i; Save(); }
            if (GUI.Button(new Rect(22 + 3 * 56 + 8, by, 80, 22), tvOn ? L("ТВ ВЫКЛ", "TV WYŁ.") : L("ТВ ВКЛ", "TV WŁ."), sBtn)) tvOn = !tvOn;

            // ---- liczniki
            float cx = tvr.xMax + 18, cw = W - cx - 18;
            Drum(cx, 50, cw, L("ДАЛЬНОСТЬ Д", "ODLEGŁOŚĆ Д"), Dist5(Dr), Dr < 1000 ? "м" : "км");
            Drum(cx, 96, cw, L("СКОРОСТЬ СБЛИЖЕНИЯ Д'", "PRĘDK. ZBLIŻANIA Д'"), Signed(closing, 2), "м/с");
            Pair(cx, 142, cw, L("БОК. СМЕЩ. X / Y", "PRZESUN. BOK. X / Y"), Signed(x, 1), Signed(y, 1), "м");
            Pair(cx, 188, cw, L("БОК. СКОР. Vx / Vy", "PRĘDK. BOK. Vx / Vy"), Signed(vx, 2), Signed(vy, 2), "м/с");
            Triple(cx, 234, cw, L("РАССОГЛ. φ ψ γ", "NIEWSPÓŁOSIOWOŚĆ φ ψ γ"), Signed(phi, 1), Signed(psi, 1), tgtIsPort ? Signed(gam, 0) : "  —", "°");
            Triple(cx, 280, cw, L("УГЛ. СКОР. ωx ωy ωz", "PRĘDK. KĄT. ωx ωy ωz"), Signed(wx, 2), Signed(wy, 2), Signed(wz, 2), "°/с");

            // ---- wykres fazowy Д–Д'
            Rect ph = new Rect(cx, 330, cw, 92);
            Phase(ph, G, GD, Y);

            // ---- lampki
            bool tooFast = closing > VHi(Dr);
            bool blink = (Time.realtimeSinceStartup % 1f) < 0.5f;
            float ly = by + 34;
            Lamp(26, ly, true, false, L("ЦЕЛЬ", "CEL"));
            Lamp(126, ly, Dr < 50, false, L("ПРИЧАЛ", "CUMOWANIE"));
            Lamp(236, ly, Dr < 1.0 || docked, false, L("КАСАНИЕ", "KONTAKT"));
            Lamp(26, ly + 26, docked, false, L("СЦЕПКА", "SPRZĘG"));
            Lamp(126, ly + 26, tooFast && blink, true, L("СКОРОСТЬ!", "ZA SZYBKO!"));
            Lamp(236, ly + 26, Math.Abs(phi) > 5 || Math.Abs(psi) > 5, true, L("РАССОГЛ.", "OŚ > 5°"));

            GUI.DragWindow(new Rect(0, 0, W, 44));
        }

        private void Phase(Rect r, Color G, Color GD, Color Y)
        {
            GUI.DrawTexture(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), SovietSkin.Slot);
            Fill(px, r, Color.black);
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
            sTv.normal.textColor = GD;
            GUI.Label(new Rect(r.x + 4, r.y + 2, r.width, 12), L("Д'(Д): КОРИДОР", "Д'(Д): KORYTARZ"), sTv);
            sTvR.normal.textColor = GD;
            GUI.Label(new Rect(r.x, r.yMax - 14, r.width - 4, 12), "1 м … 10 км", sTvR);
        }

        private static string Dist(double d) { return d < 1000 ? d.ToString("0.0", Inv) + " м" : (d / 1000).ToString("0.00", Inv) + " км"; }
        private static string Dist5(double d) { return d < 1000 ? d.ToString("000.0", Inv) : (d / 1000).ToString("00.00", Inv); }
        private static string Signed(double v, int dec)
        {
            string f = dec == 0 ? "+000;-000" : dec == 1 ? "+00.0;-00.0" : "+0.00;-0.00";
            double lim = dec == 0 ? 999 : dec == 1 ? 99.9 : 9.99;
            return Math.Max(-lim, Math.Min(lim, v)).ToString(f, Inv);
        }

        private void Drum(float x0, float y0, float boxW, string cap, string digits, string unit)
        {
            SovietSkin.Printed(new Rect(x0, y0, boxW, 14), cap, sCap);
            float cw = 15f, chh = 22f, total = digits.Length * cw + 6;
            float xs = x0 + (boxW - total - 34) / 2f;
            GUI.DrawTexture(new Rect(xs - 3, y0 + 16, total, chh + 6), SovietSkin.Slot);
            for (int i = 0; i < digits.Length; i++)
            {
                Rect c = new Rect(xs + i * cw, y0 + 19, cw, chh);
                if (digits[i] == '.' || digits[i] == '+' || digits[i] == '-') { GUI.Label(c, digits[i].ToString(), sUnit); continue; }
                GUI.DrawTexture(c, SovietSkin.Drum);
                GUI.Label(c, digits[i].ToString(), sDrum);
            }
            GUI.Label(new Rect(xs + total + 2, y0 + 19, 40, chh), unit, sUnit);
        }
        private void Pair(float x0, float y0, float boxW, string cap, string a, string b, string unit) { Multi(x0, y0, boxW, cap, new[] { a, b }, unit); }
        private void Triple(float x0, float y0, float boxW, string cap, string a, string b, string c, string unit) { Multi(x0, y0, boxW, cap, new[] { a, b, c }, unit); }
        private void Multi(float x0, float y0, float boxW, string cap, string[] vals, string unit)
        {
            SovietSkin.Printed(new Rect(x0, y0, boxW, 14), cap, sCap);
            float cell = (boxW - 30) / vals.Length;
            sTvR.normal.textColor = SovietSkin.Phosphor;
            for (int k = 0; k < vals.Length; k++)
            {
                Rect s = new Rect(x0 + k * cell + 2, y0 + 16, cell - 4, 26);
                GUI.DrawTexture(s, SovietSkin.Slot);
                SovietSkin.Glow(new Rect(s.x, s.y + 4, s.width - 4, 18), vals[k], sTvR);
            }
            GUI.Label(new Rect(x0 + boxW - 28, y0 + 20, 30, 20), unit, sUnit);
        }

        private void Lamp(float lx, float ly, bool on, bool amber, string label)
        {
            Texture2D tex = !on ? SovietSkin.LampOff : amber ? SovietSkin.LampAmber : SovietSkin.LampGreen;
            GUI.DrawTexture(new Rect(lx - 4, ly - 4, 26, 26), tex);
            SovietSkin.Printed(new Rect(lx + 22, ly, 90, 18), label, sLamp);
        }

        private static void Screw(float sx, float sy) { GUI.DrawTexture(new Rect(sx, sy, 12, 12), SovietSkin.Screw); }
    }
}
