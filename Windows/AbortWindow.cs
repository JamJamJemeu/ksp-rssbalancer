using System;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.77: pulpit „ПРЕРЫВАНИЕ ПОСАДКИ” w stylu radzieckim (blacha, liczniki bębenkowe, lampki, bursztynowa taśma).
    /// Sam się pokazuje, gdy statek schodzi nad ciałem bez atmosfery niżej niż 10 km (albo trwa lądowanie programu);
    /// ręcznie: zakładka Program → „Pulpit przerwania lądowania”. Przycisk awaryjny pod żółto-czarną osłoną:
    /// 1. kliknięcie – podniesienie osłony (opada sama po 5 s), 2. kliknięcie – „АВАРИЙНЫЙ ВЗЛЁТ” (FlightProgramRunner.StartAbort).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class AbortWindow : MonoBehaviour
    {
        private const int WindowId = 0x52535356;
        private const float W = 360f, H = 300f;
        private static readonly WindowPrefs P = new WindowPrefs("Przerwanie lądowania", "abort.cfg", new Rect(760, 90, W, H), false);
        public static bool ManualShow;
        private GUIStyle sWin, sPlate, sCap, sDrum, sUnit, sAmber, sLamp, sBtn, sBig;
        private bool styled;
        private float coverOpenUntil = -1f;
        private static Texture2D red, redOn, stripes;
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

            // przycisk awaryjny pod osłoną
            Rect btn = new Rect(16, 136, W - 32, 62);
            bool open = Time.realtimeSinceStartup < coverOpenUntil;
            if (active || run.AbortPhase == FlightProgramRunner.AbortPh.Done)
            {
                GUI.DrawTexture(btn, redOn);
                GUI.Label(btn, active ? L("АВАРИЙНЫЙ ВЗЛЁТ — ВЫПОЛНЯЕТСЯ", "AWARYJNY START – W TOKU")
                                      : L("НА ОРБИТЕ — ПЕРЕЙТИ НА ЛОК", "NA ORBICIE – PRZEJDŹ NA LOK") + "\n" + L("(ЛОК догоняет ЛК: программа «этап 2c»)", "(LOK dogania LK: program „etap 2c”)"), sBig);
                if (!active && GUI.Button(btn, "", GUIStyle.none)) run.AbortInfo = run.SwitchToLok();
            }
            else if (!open)
            {
                GUI.DrawTexture(btn, stripes);
                GUI.DrawTexture(new Rect(btn.x + 50, btn.y + 16, btn.width - 100, 30), SovietSkin.Plate);
                GUI.Label(new Rect(btn.x + 50, btn.y + 16, btn.width - 100, 30), L("ОТКРЫТЬ КРЫШКУ", "PODNIEŚ OSŁONĘ"), sPlate.Clone(TextAnchor.MiddleCenter));
                if (GUI.Button(btn, "", GUIStyle.none)) coverOpenUntil = Time.realtimeSinceStartup + 5f;
            }
            else
            {
                GUI.DrawTexture(btn, blink ? redOn : red);
                GUI.Label(btn, L("АВАРИЙНЫЙ ВЗЛЁТ", "AWARYJNY START NA ORBITĘ") + "\n" + L("(крышка закроется через ", "(osłona opadnie za ") + Mathf.CeilToInt(coverOpenUntil - Time.realtimeSinceStartup) + " s)", sBig);
                if (GUI.Button(btn, "", GUIStyle.none)) { coverOpenUntil = -1f; run.StartAbort(); }
            }

            // taśma
            Rect amb = new Rect(16, 210, W - 32, 74);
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
