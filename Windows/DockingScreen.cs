using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using static RSSBalancer.Draw;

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
        private static int zoom = 0;            // 0: 60°, 1: 20°, 2: 6°
        private static readonly float[] Fovs = { 60f, 20f, 6f };
        private static readonly WindowPrefs P = new WindowPrefs("Pulpit zbliżenia КУРС", "docking.cfg", new Rect(760, 80, W, H), true);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private GUIStyle sWin, sTvC, sTvR;
        private bool styled;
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

        public static bool Show { get { Load(); return P.Show; } set { Load(); P.Show = value; } }

        private static void Load()
        {
            if (!P.Load()) return;
            int z; if (int.TryParse(P.Get("zoom"), out z)) zoom = Mathf.Clamp(z, 0, 2);
            Save(false);
        }

        private static void Save(bool write = true)
        {
            P.Set("zoom", zoom.ToString(Inv));
            if (write) P.Save();
        }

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
            if (!P.Show || v == null || !Compute(v)) return;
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
            if (!P.Show || v == null || !has) return;
            if (P.Minimized) return;                     // 1.71: zwinięte do paska (WindowTray)
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            TelemetryWindow.EnsureSkin();
            if (!styled) MakeStyles();
            P.Moved(GUI.Window(WindowId, P.Place(W, H), DrawWindow, "", sWin));
        }

        private void MakeStyles()
        {
            styled = true;
            sWin = new GUIStyle();
            sTvC = SovietSkin.Style(10, SovietSkin.Phosphor, TextAnchor.MiddleCenter);
            sTvR = SovietSkin.Style(11, SovietSkin.Phosphor, TextAnchor.MiddleRight);
        }

        private void DrawWindow(int id)
        {
            if (!PanelArt.Ok)
            {
                Fill(new Rect(0, 0, W, 60), new Color(0.07f, 0.08f, 0.08f));
                GUI.Label(new Rect(10, 8, W - 20, 44), "Brak grafiki pulpitu (" + PanelArt.Error + "). Zainstaluj ponownie GameData/RSSBalancer/PluginData/Panels.");
                GUI.DragWindow(); return;
            }
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !has) return;
            PanelArt.Sprite("bg_dock", new Rect(0, 0, W, H));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim, Y = new Color(1f, 0.84f, 0.25f), R = new Color(1f, 0.35f, 0.3f);
            float fov = Fovs[zoom];
            bool tooFast = closing > VHi(Dr);
            bool blink = (Time.realtimeSinceStartup % 1f) < 0.5f;

            // ---- TV ВСК
            Rect tvr = new Rect(34, 41, 282, 210);
            TvScreen.Image(tvr, tv, tvOn);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, tvr.width, tvr.height);
            TvScreen.Reticle(lr, fov, GD, sTvC);
            Vector2 p0 = TvScreen.Project(lr, fov, az, el);
            float rr = Mathf.Clamp((float)(Math.Atan2(Math.Max(0.6, 0.05 * Dr), Math.Max(Dr, 0.1)) * (lr.height / 2) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad)), 9f, 70f);
            Vector2 off = new Vector2((float)-psi, (float)phi) * (rr / 5f);
            if (off.magnitude > rr * 2f) off = off.normalized * rr * 2f;
            Vector2 p1 = p0 + off;
            if (D > 0)
            {
                Line(p0 + new Vector2(0, -rr), p0 + new Vector2(rr, 0), G, 1.6f); Line(p0 + new Vector2(rr, 0), p0 + new Vector2(0, rr), G, 1.6f);
                Line(p0 + new Vector2(0, rr), p0 + new Vector2(-rr, 0), G, 1.6f); Line(p0 + new Vector2(-rr, 0), p0 + new Vector2(0, -rr), G, 1.6f);
                float cr = rr * 0.6f;
                Line(p1 + new Vector2(-cr, 0), p1 + new Vector2(cr, 0), Y, 2f); Line(p1 + new Vector2(0, -cr), p1 + new Vector2(0, cr), Y, 2f);
            }
            else PanelArt.Text(lr.width / 2, lr.height / 2 - 30, "ЦЕЛЬ ПОЗАДИ", 11, R, 1);
            PanelArt.Text(8, 12, "Д " + Dist(Dr).ToUpperInvariant(), 11, G);
            PanelArt.Text(lr.width - 8, 12, "Д' " + closing.ToString("+0.00;-0.00", Inv), 11, G, 2);
            if (!tvOn || tv == null || !tv.Ok)
                PanelArt.Text(lr.width - 8, lr.height - 12, tv != null && tv.Error != null ? "ТВ: " + tv.Error : "ТВ ОТКЛ", 10, GD, 2);
            GUI.EndGroup();
            PanelArt.Sprite("glass_tv", tvr);
            int nz = PanelArt.Knob(new Vector2(120, 318), 16, 3, zoom);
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
            Phase(new Rect(35, 403, 218, 38), G, GD, Y);
            PanelArt.Sprite("glass_plot", new Rect(35, 403, 218, 38));
            string corr = closing > VHi(Dr) ? "ВЫШЕ КОРИДОРА" : closing < VLo(Dr) ? "НИЖЕ КОРИДОРА" : "КОРИДОР НОРМА";
            PanelArt.Status(new Rect(272, 400, 396, 44),
                ((tgtIsPort ? "УЗЕЛ " : "ЦЕЛЬ ") + Trunc(tgtName, 18) + "  Д " + Dist(Dr)).ToUpperInvariant(),
                ("ω " + Signed(wx, 2) + " " + Signed(wy, 2) + " " + Signed(wz, 2) + "  " + corr).ToUpperInvariant());
            P.MinButton(W);                  // 1.71: zwinięcie do paska okien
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

        private static string Trunc(string s, int n) { if (string.IsNullOrEmpty(s)) return ""; return s.Length > n ? s.Substring(0, n - 1) + "…" : s; }

        private void Phase(Rect r, Color G, Color GD, Color Y)
        {
            Fill(r, new Color(0.027f, 0.063f, 0.035f));
            // oś X: log10 Д 0..4 (1 m – 10 km), oś Y: log10 Д' −2..1 (0,01 – 10 m/s)
            Func<double, double, Vector2> P = (d, s) =>
            {
                double lx = Math.Log10(Math.Max(1, Math.Min(10000, d))) / 4.0;
                double ly = (Math.Log10(Math.Max(0.01, Math.Min(10, s))) + 2) / 3.0;
                return new Vector2(r.x + (float)(lx * r.width), r.yMax - (float)(ly * r.height));
            };
            for (int e = 0; e <= 4; e++) { Vector2 a = P(Math.Pow(10, e), 0.01), b = P(Math.Pow(10, e), 10); Line(a, b, new Color(GD.r, GD.g, GD.b, 0.35f), 1f); }
            Vector2 lo0 = P(1, VLo(1)), hi0 = P(1, VHi(1));
            for (int i = 1; i <= 40; i++)
            {
                double d = Math.Pow(10, i * 0.1);
                Vector2 lo = P(d, VLo(d)), hi = P(d, VHi(d));
                Line(lo0, lo, GD, 1.2f); Line(hi0, hi, GD, 1.2f);
                lo0 = lo; hi0 = hi;
            }
            for (int i = 1; i < trail.Count; i++) Line(P(trail[i - 1].x, trail[i - 1].y), P(trail[i].x, trail[i].y), new Color(G.r, G.g, G.b, 0.5f), 1.2f);
            Vector2 now = P(Dr, closing);
            Fill(new Rect(now.x - 3, now.y - 3, 6, 6), Y);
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
