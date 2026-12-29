using System;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.77: pulpit „ПРЕРЫВАНИЕ ПОСАДКИ” w stylu radzieckim (blacha, liczniki bębenkowe, lampki, bursztynowa taśma).
    /// Sam się pokazuje, gdy statek schodzi nad ciałem bez atmosfery niżej niż 10 km (albo trwa lądowanie programu);
    /// ręcznie: zakładka Ustawienia → „Pulpit przerwania lądowania”. 1.78.3: okrągły grzybkowy przycisk w stalowej oprawie
    /// pod okrągłą, zawiasową osłoną w żółto-czarne pasy (jak na radzieckich pulpitach), tabliczka z napisem pod spodem. Przycisk awaryjny pod żółto-czarną osłoną:
    /// 1. kliknięcie – podniesienie osłony (opada sama po 5 s), 2. kliknięcie – „АВАРИЙНЫЙ ВЗЛЁТ” (FlightProgramRunner.StartAbort).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class AbortWindow : MonoBehaviour
    {
        private const int WindowId = 0x52535356;
        private const float W = 360f, H = 400f;
        private static readonly WindowPrefs P = new WindowPrefs("Przerwanie lądowania", "abort.cfg", new Rect(760, 90, W, H), false);
        public static bool ManualShow;
        private GUIStyle sWin, sPlate, sCap, sDrum, sUnit, sAmber, sLamp, sBtn, sBig;
        private bool styled;
        private float coverOpenUntil = -1f;
        private static Texture2D red, redOn, stripes, bezel, btnRed, btnRedOn, btnGreen, coverTex, coverUnder, hinge, seal;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static bool Ru { get { return BalancerSettings.TelemetryRussian; } }
        private static string L(string ru, string pl) { return Ru ? ru : pl; }

        /// <summary>Pokazać sam: zejście nad ciałem bez atmosfery poniżej 10 km, lądowanie programu albo trwające przerwanie.</summary>
        public static bool AutoShow(Vessel v, FlightProgramRunner run)
        {
            if (v == null) return false;
            if (run != null && (run.AbortActive || run.AbortPhase == FlightProgramRunner.AbortPh.Done && Time.realtimeSinceStartup < doneUntil)) return true;
            if (v.Landed || v.Splashed || v.mainBody.atmosphere) return false;
            double agl = v.heightFromTerrain >= 0 ? v.heightFromTerrain : v.altitude;
            return agl < 10000 && v.verticalSpeed < -2;
        }
        private static float doneUntil;

        private void OnGUI()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (v == null || run == null) return;
            if (run.AbortPhase == FlightProgramRunner.AbortPh.Done && doneUntil < 1) doneUntil = Time.realtimeSinceStartup + 60f;
            if (!ManualShow && !AutoShow(v, run)) return;
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            TelemetryWindow.EnsureSkin();
            if (!styled) MakeStyles();
            P.Moved(GUI.Window(WindowId, P.Place(W, H), DrawWindow, "", sWin));
        }

        private void MakeStyles()
        {
            styled = true;
            sWin = new GUIStyle();
            sPlate = SovietSkin.Style(12, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sCap = SovietSkin.Style(10, SovietSkin.Paint, TextAnchor.MiddleCenter);
            sDrum = SovietSkin.Style(15, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sUnit = SovietSkin.Style(11, SovietSkin.Brass, TextAnchor.MiddleLeft);
            sAmber = SovietSkin.Style(11, SovietSkin.AmberText, TextAnchor.MiddleLeft);
            sLamp = SovietSkin.Style(10, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sBtn = SovietSkin.Style(10, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sBtn.normal.background = SovietSkin.Button; sBtn.hover.background = SovietSkin.Button;
            sBtn.active.background = SovietSkin.ButtonOn; sBtn.border = new RectOffset(3, 3, 3, 3);
            sBig = SovietSkin.Style(13, Color.white, TextAnchor.MiddleCenter); sBig.fontStyle = FontStyle.Bold; sBig.wordWrap = true;
            red = Solid(new Color(0.62f, 0.07f, 0.05f), new Color(0.38f, 0.03f, 0.02f));
            redOn = Solid(new Color(0.95f, 0.18f, 0.10f), new Color(0.60f, 0.08f, 0.04f));
            stripes = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
                stripes.SetPixel(x, y, ((x + y) / 10) % 2 == 0 ? new Color(0.90f, 0.72f, 0.08f) : new Color(0.08f, 0.08f, 0.07f));
            stripes.Apply();
            // oprawa: stalowy pierścień z rowkiem
            bezel = Disc(128, (r, x, y) =>
            {
                float sh = 0.5f + 0.35f * (-x - y) * 0.7f;           // światło z lewej góry
                Color steel = new Color(0.42f, 0.44f, 0.45f) * (0.75f + 0.5f * sh);
                if (r > 0.93f) steel *= 0.55f;                        // ciemny brzeg
                else if (r > 0.80f && r < 0.84f) steel *= 0.5f;       // rowek
                else if (r < 0.78f) steel = new Color(0.10f, 0.10f, 0.10f);   // gniazdo przycisku
                steel.a = 1f; return steel;
            });
            System.Func<Color, Color, System.Func<float, float, float, Color>> mushroom = (c, edge) => (r, x, y) =>
            {
                float hl = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(x, y), new Vector2(-0.35f, -0.35f)) * 1.6f);
                Color col = Color.Lerp(c, edge, Mathf.Clamp01((r - 0.55f) / 0.45f));
                col = Color.Lerp(col, Color.white, hl * hl * 0.55f);
                if (r > 0.95f) col *= 0.6f;
                col.a = 1f; return col;
            };
            btnRed = Disc(128, mushroom(new Color(0.62f, 0.06f, 0.04f), new Color(0.30f, 0.02f, 0.01f)));
            btnRedOn = Disc(128, mushroom(new Color(1.00f, 0.22f, 0.12f), new Color(0.65f, 0.08f, 0.04f)));
            btnGreen = Disc(128, mushroom(new Color(0.20f, 0.62f, 0.22f), new Color(0.06f, 0.28f, 0.08f)));
            // osłona jak w radzieckich kabinach (колпачок): czerwona blaszana klapka – prostokąt zaokrąglony u dołu,
            // z wytłoczonym obrzeżem, na zawiasie u góry; zamknięta zaplombowana drutem (контровка + пломба)
            coverTex = Tongue(96, 124, new Color(0.70f, 0.07f, 0.05f), false);
            coverUnder = Tongue(96, 124, new Color(0.40f, 0.03f, 0.02f), true);      // spód podniesionej klapki
            seal = Disc(32, (r, x, y) => { Color c = new Color(0.62f, 0.62f, 0.60f) * (0.8f + 0.3f * (-x - y) * 0.5f); if (r > 0.85f) c *= 0.6f; c.a = 1f; return c; });
            hinge = Solid(new Color(0.55f, 0.56f, 0.56f), new Color(0.25f, 0.25f, 0.25f));
        }

        /// <summary>Okrągła tekstura z gładkim brzegiem: f(r, x, y), r = 0..1 od środka, x/y = −1..1 (y w dół).</summary>
        private static Texture2D Disc(int n, System.Func<float, float, float, Color> f)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                float x = (i + 0.5f) / n * 2f - 1f, y = 1f - (j + 0.5f) / n * 2f;   // Unity: j = 0 na dole
                float r = Mathf.Sqrt(x * x + y * y);
                Color c = r <= 1f ? f(r, x, -y) : Color.clear;
                c.a *= Mathf.Clamp01((1f - r) * n * 0.5f);
                t.SetPixel(i, j, c);
            }
            t.Apply(); t.wrapMode = TextureWrapMode.Clamp; return t;
        }

        /// <summary>Klapka osłony: prostokąt z półokrągłym dołem, wytłoczone obrzeże, światło z lewej góry.</summary>
        private static Texture2D Tongue(int w, int h, Color paint, bool under)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            float R = w / 2f;
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++)
            {
                float px = i + 0.5f, py = h - (j + 0.5f);              // py od góry
                // odległość od brzegu kształtu (dodatnia w środku)
                float dEdge;
                if (py < h - R) dEdge = Mathf.Min(Mathf.Min(px, w - px), py);
                else { float dx = px - R, dy = py - (h - R); dEdge = Mathf.Min(R - Mathf.Sqrt(dx * dx + dy * dy), Mathf.Min(px, w - px)); }
                if (dEdge <= -1f) { t.SetPixel(i, j, Color.clear); continue; }
                float nx = px / w * 2f - 1f, ny = py / h * 2f - 1f;
                Color c = paint * (0.82f + 0.28f * (-nx - ny) * 0.5f);
                if (dEdge < 3f) c *= 0.55f;                                   // ciemny brzeg blachy
                else if (dEdge < 6f) c = Color.Lerp(c, Color.white, under ? 0.05f : 0.22f);   // wytłoczenie
                else if (dEdge < 8f) c *= 0.75f;
                if (!under && py > h * 0.30f && py < h * 0.36f && px > w * 0.2f && px < w * 0.8f) c *= 0.8f;   // przetłoczenie poprzeczne
                c.a = Mathf.Clamp01(dEdge + 1f);
                t.SetPixel(i, j, c);
            }
            t.Apply(); t.wrapMode = TextureWrapMode.Clamp; return t;
        }

        private static Texture2D Solid(Color c, Color edge)
        {
            var t = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++)
            {
                float d = Mathf.Max(Mathf.Abs(x - 15.5f), Mathf.Abs(y - 15.5f)) / 16f;
                t.SetPixel(x, y, Color.Lerp(c, edge, Mathf.Clamp01((d - 0.6f) / 0.4f)));
            }
            t.Apply(); return t;
        }

        private void DrawWindow(int id)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (v == null || run == null) return;
            GUI.DrawTexture(new Rect(0, 0, W, H), SovietSkin.Metal);
            Draw.Screw(6, 6); Draw.Screw(W - 18, 6); Draw.Screw(6, H - 18); Draw.Screw(W - 18, H - 18);
            Rect plate = new Rect(16, 12, W - 80, 26);
            GUI.DrawTexture(plate, SovietSkin.Plate);
            GUI.Label(new Rect(plate.x + 10, plate.y, plate.width - 12, plate.height), L("ПРЕРЫВАНИЕ ПОСАДКИ", "PRZERWANIE LĄDOWANIA"), sPlate);
            if (GUI.Button(new Rect(W - 58, 13, 40, 24), "X", sBtn)) { ManualShow = false; doneUntil = Time.realtimeSinceStartup; }

            double agl = v.heightFromTerrain >= 0 ? v.heightFromTerrain : v.altitude;
            Counter(16, 46, (W - 32) / 2, L("ВЫСОТА, М", "WYSOKOŚĆ, M"), Math.Max(0, Math.Min(99999, agl)).ToString("00000"));
            double vs = v.verticalSpeed;
            Counter(16 + (W - 32) / 2, 46, (W - 32) / 2, L("ВЕРТ. СКОРОСТЬ", "PRĘDK. PIONOWA"), (vs < 0 ? "-" : "+") + Math.Min(9999, Math.Abs(vs)).ToString("0000"));

            bool blink = (Time.realtimeSinceStartup % 1f) < 0.5f;
            bool active = run.AbortActive;
            Lamp(20, 108, run.LandingActive, false, L("ПОСАДКА", "LĄDOW."), 62);
            Lamp(104, 108, run.BrakeStageAttached, false, L("БЛОК Д", "BLOK D"), 62);
            Lamp(188, 108, run.AbortBackupOn, true, L("РЕЗЕРВ", "ZAPAS."), 62);
            Lamp(272, 108, active && blink, true, L("АВАРИЯ", "AWARIA"), 62);

            // przycisk awaryjny: okrągły grzybek w stalowej oprawie pod okrągłą osłoną na zawiasie
            const float D = 120f;
            float cx = W / 2f, cy = 214f;
            Rect bez = new Rect(cx - D / 2f, cy - D / 2f, D, D);
            Rect knob = new Rect(cx - D * 0.36f, cy - D * 0.36f, D * 0.72f, D * 0.72f);
            Rect plateR = new Rect(cx - 130f, cy + D / 2f + 8f, 260f, 24f);
            Draw.Screw(bez.x - 18, bez.y + 4); Draw.Screw(bez.xMax + 6, bez.y + 4);
            Draw.Screw(bez.x - 18, bez.yMax - 16); Draw.Screw(bez.xMax + 6, bez.yMax - 16);
            GUI.DrawTexture(bez, bezel);
            bool open = Time.realtimeSinceStartup < coverOpenUntil;
            bool done = run.AbortPhase == FlightProgramRunner.AbortPh.Done;
            GUIStyle plateTxt = sPlate.Clone(TextAnchor.MiddleCenter);
            if (active || done)
            {
                GUI.DrawTexture(knob, done ? btnGreen : (blink ? btnRedOn : btnRed));
                // osłona podniesiona (widok z boku – spłaszczona elipsa nad oprawą) + zawias
                // klapka podniesiona: widać jej spód, skrócony perspektywicznie nad zawiasem
                GUI.DrawTexture(new Rect(cx - 46f, bez.y - 40f, 92f, 32f), coverUnder);
                GUI.DrawTexture(new Rect(cx - 34f, bez.y - 12f, 68f, 9f), hinge);
                GUI.DrawTexture(plateR, SovietSkin.Plate);
                if (active) GUI.Label(plateR, L("АВАРИЙНЫЙ ВЗЛЁТ — ВЫПОЛНЯЕТСЯ", "AWARYJNY START – W TOKU"), plateTxt);
                else
                {
                    GUI.Label(plateR, L("НА ОРБИТЕ — ПЕРЕЙТИ НА ЛОК ▶", "NA ORBICIE – PRZEJDŹ NA LOK ▶"), plateTxt);
                    if (GUI.Button(plateR, "", GUIStyle.none) || GUI.Button(knob, "", GUIStyle.none)) run.AbortInfo = run.SwitchToLok();
                }
            }
            else if (!open)
            {
                GUI.DrawTexture(knob, btnRed);
                // klapka zamknięta: zawias nad oprawą, klapka przykrywa przycisk; drut z plombą do panelu
                Rect flap = new Rect(cx - 46f, bez.y - 6f, 92f, D * 0.98f);
                GUI.DrawTexture(flap, coverTex);
                GUI.DrawTexture(new Rect(cx - 34f, bez.y - 12f, 68f, 9f), hinge);
                Draw.Line(new Vector2(cx + 28f, flap.yMax - 16f), new Vector2(bez.xMax + 14f, flap.yMax + 2f), new Color(0.75f, 0.75f, 0.72f), 1.5f);
                GUI.DrawTexture(new Rect(bez.xMax + 8f, flap.yMax - 4f, 12f, 12f), seal);
                GUI.DrawTexture(plateR, SovietSkin.Plate);
                GUI.Label(plateR, L("ОТКРЫТЬ КРЫШКУ  ·  АВАРИЙНЫЙ ВЗЛЁТ", "PODNIEŚ OSŁONĘ  ·  AWARYJNY START"), plateTxt);
                if (GUI.Button(bez, "", GUIStyle.none)) coverOpenUntil = Time.realtimeSinceStartup + 5f;
            }
            else
            {
                GUI.DrawTexture(knob, blink ? btnRedOn : btnRed);
                // klapka podniesiona: widać jej spód, skrócony perspektywicznie nad zawiasem
                GUI.DrawTexture(new Rect(cx - 46f, bez.y - 40f, 92f, 32f), coverUnder);
                GUI.DrawTexture(new Rect(cx - 34f, bez.y - 12f, 68f, 9f), hinge);
                GUI.DrawTexture(plateR, SovietSkin.Plate);
                GUI.Label(plateR, L("АВАРИЙНЫЙ ВЗЛЁТ", "AWARYJNY START") + "  (" + Mathf.CeilToInt(coverOpenUntil - Time.realtimeSinceStartup) + " s)", plateTxt);
                if (GUI.Button(knob, "", GUIStyle.none)) { coverOpenUntil = -1f; run.StartAbort(); }
            }

            // taśma
            Rect amb = new Rect(16, 312, W - 32, 74);
            GUI.DrawTexture(amb, SovietSkin.Amber);
            string l1 = active || run.AbortPhase == FlightProgramRunner.AbortPh.Done || run.AbortPhase == FlightProgramRunner.AbortPh.Failed ? run.AbortInfo :
                        L("ОРБИТА ПОСЛЕ ПРЕРЫВАНИЯ: ", "ORBITA PO PRZERWANIU: ") + FlightProgramRunner.AbortApKm.ToString("F0", Inv) + " km";
            string l2 = run.LandingActive ? run.RendezvousInfo : (v.Landed ? L("НА ПОВЕРХНОСТИ", "NA POWIERZCHNI") : "");
            GUIStyle wrap = new GUIStyle(sAmber) { wordWrap = true };
            SovietSkin.Glow(new Rect(amb.x + 8, amb.y + 4, amb.width - 14, 44), l1, wrap);
            SovietSkin.Glow(new Rect(amb.x + 8, amb.y + 48, amb.width - 14, 22), l2, sAmber);
            GUI.DrawTexture(amb, SovietSkin.AmberOverlay);
            GUI.DragWindow(new Rect(0, 0, W, 44));
        }

        private void Counter(float x, float y, float boxW, string caption, string digits)
        {
            SovietSkin.Printed(new Rect(x, y, boxW, 14), caption, sCap);
            float cw = 18f, chh = 26f, total = digits.Length * cw + 6;
            float x0 = x + (boxW - total) / 2f;
            GUI.DrawTexture(new Rect(x0 - 3, y + 16, total, chh + 6), SovietSkin.Slot);
            for (int i = 0; i < digits.Length; i++)
            {
                Rect c = new Rect(x0 + i * cw, y + 19, cw, chh);
                GUI.DrawTexture(c, SovietSkin.Drum);
                GUI.Label(c, digits[i].ToString(), sDrum);
            }
        }

        private void Lamp(float x, float y, bool on, bool amber, string label, float lw = 90)
        {
            Texture2D tex = !on ? SovietSkin.LampOff : amber ? SovietSkin.LampAmber : SovietSkin.LampGreen;
            GUI.DrawTexture(new Rect(x - 4, y - 4, 26, 26), tex);
            SovietSkin.Printed(new Rect(x + 22, y, lw, 18), label, sLamp);
        }
    }

    static class GuiStyleExt
    {
        public static GUIStyle Clone(this GUIStyle s, TextAnchor a) { var n = new GUIStyle(s); n.alignment = a; return n; }
    }
}
