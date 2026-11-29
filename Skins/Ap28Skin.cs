using System;
using System.Collections.Generic;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Proceduralne elementy w stylu panelu AP-28 (repo ap28-autopilot-panel), używane przez zapasowy wygląd okien
    /// КУРС/ПУМ, gdy brak grafik w PluginData/Panels: liczniki bębenkowe, przyciski-kołyski, bursztynowy wyświetlacz
    /// stanu, ramka ekranu TV i tekst. Tekstury generowane w kodzie; kolory z CSS AP-28 (sv-cell, sv-rock, sv-status).
    /// </summary>
    public static class Ap28Skin
    {
        public static readonly Color BtnText = C(0xd9d5c2), StatusText = C(0xffae20),
            CellText = C(0xece7d2), Phos = new Color(0.49f, 1f, 0.6f), PhosDim = new Color(0.25f, 0.56f, 0.32f);

        private static Texture2D cell, btn, btnDown, status, white, tvBezel;
        private static Font sans;
        private static readonly Dictionary<string, GUIStyle> styles = new Dictionary<string, GUIStyle>();
        private static GUIStyle clickStyle;

        private static Color C(int rgb, float a = 1f) { return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a); }

        public static Texture2D White { get { Ensure(); return white; } }

        public static void Ensure()
        {
            if (white != null) return;
            white = Solid(Color.white);
            cell = VGradStops(4, 34, new[] { 0f, 0.14f, 0.5f, 0.86f, 1f }, new[] { C(0x000000), C(0x1a1a1a), C(0x2b2b2b), C(0x171717), C(0x000000) });
            btn = Bevel(32, 32, C(0x2c2e30), C(0x151617));
            btnDown = Bevel(32, 32, C(0x151617), C(0x0c0d0d));
            status = Radial(128, 48, C(0x1c1000), C(0x060402));
            tvBezel = Solid(C(0x0c0d0d));
            try { sans = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI Semibold", "Segoe UI", "Arial Bold", "Arial" }, 12); } catch { sans = null; }
        }

        // ------------------------------------------------------------------ tekstury

        private static Texture2D Solid(Color c) { Texture2D t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply(); t.hideFlags = HideFlags.HideAndDontSave; return t; }

        private static Texture2D VGradStops(int w, int h, float[] at, Color[] col)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < h; y++)
            {
                float f = 1f - (y + 0.5f) / h;      // y=0 to dół tekstury
                int k = 0; while (k < at.Length - 2 && f > at[k + 1]) k++;
                float u = Mathf.InverseLerp(at[k], at[k + 1], f);
                Color c = Color.Lerp(col[k], col[k + 1], u);
                for (int x = 0; x < w; x++) t.SetPixel(x, y, c);
            }
            t.Apply(); return t;
        }

        private static Texture2D Bevel(int w, int h, Color top, Color bottom)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float f = 1f - (y + 0.5f) / h;
                    Color c = Color.Lerp(top, bottom, f);
                    if (y == h - 2) c = Color.Lerp(c, Color.white, 0.16f);                 // górny połysk
                    if (y <= 2) c = Color.Lerp(c, Color.black, 0.45f);                     // dolny cień
                    if (x == 0 || y == 0 || x == w - 1 || y == h - 1) c = Color.black;     // obrys
                    t.SetPixel(x, y, c);
                }
            t.Apply(); return t;
        }

        private static Texture2D Radial(int w, int h, Color inner, Color outer)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float dx = (x - w * 0.3f) / (w * 0.7f), dy = (y - h * 0.5f) / (h * 0.7f);
                    t.SetPixel(x, y, Color.Lerp(inner, outer, Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy) / 0.72f)));
                }
            t.Apply(); return t;
        }

        // ------------------------------------------------------------------ style

        public static GUIStyle Text(int size, Color col, TextAnchor a, bool mono = false)
        {
            Ensure();
            string k = size + "|" + col + "|" + a + "|" + mono;
            GUIStyle s;
            if (styles.TryGetValue(k, out s)) return s;
            s = new GUIStyle(GUI.skin.label)
            {
                fontSize = size, alignment = a, wordWrap = false, clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0),
                font = mono ? (SovietSkin.Mono ?? sans) : (sans ?? SovietSkin.Mono)
            };
            s.normal.textColor = col;
            styles[k] = s; return s;
        }

        private static GUIStyle Click
        {
            get
            {
                if (clickStyle == null) clickStyle = new GUIStyle();
                return clickStyle;
            }
        }

        /// <summary>Rozstrzelenie liter jak w nagłówkach AP-28 („А В Т О П И Л О Т”).</summary>
        public static string Spaced(string s, int gaps = 1)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string sep = new string(' ', gaps);
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++) { if (i > 0) b.Append(s[i - 1] == ' ' ? " " : sep); b.Append(s[i]); }
            return b.ToString();
        }

        // ------------------------------------------------------------------ elementy

        public static void Fill(Rect r, Color c) { Ensure(); Color o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }

        /// <summary>Mały przycisk-kołyska (sv-rock) – trzymany zwraca true co klatkę.</summary>
        public static bool Rock(Rect r, string glyph, bool repeat)
        {
            Ensure();
            bool down = r.Contains(Event.current.mousePosition) && Input.GetMouseButton(0);
            GUI.DrawTexture(r, down ? btnDown : btn);
            GUI.Label(r, glyph, Text(10, BtnText, TextAnchor.MiddleCenter, true));
            return repeat ? GUI.RepeatButton(r, GUIContent.none, Click) : GUI.Button(r, GUIContent.none, Click);
        }

        /// <summary>Licznik bębenkowy: czarna ramka, komórki z cyframi. Kropka i znak węższe. Zwraca szerokość.</summary>
        public static float Counter(float x, float y, string digits, float cw = 14f, float ch = 26f, bool dim = false)
        {
            Ensure();
            float w = 0;
            foreach (char c in digits) w += (c == '.' || c == ',') ? cw * 0.45f : cw + 1f;
            Rect outer = new Rect(x, y, w + 8, ch + 8);
            Fill(new Rect(outer.x - 3, outer.y - 3, outer.width + 6, outer.height + 6), C(0x0c0d0d));
            Fill(new Rect(outer.x - 2, outer.y - 2, outer.width + 4, outer.height + 4), C(0x3a3c3e));
            Fill(outer, Color.black);
            float cx = x + 4;
            GUIStyle s = Text(Mathf.RoundToInt(ch * 0.72f), dim ? C(0x8d8a7b) : CellText, TextAnchor.MiddleCenter, true);
            foreach (char c in digits)
            {
                bool narrow = c == '.' || c == ',';
                float ww = narrow ? cw * 0.45f : cw;
                if (!narrow) { GUI.DrawTexture(new Rect(cx, y + 4, ww, ch), cell); Fill(new Rect(cx + ww, y + 4, 1, ch), C(0x050505)); }
                GUI.Label(new Rect(cx, y + 4, ww, ch), c.ToString(), s);
                cx += ww + (narrow ? 0 : 1);
            }
            return outer.width;
        }

        /// <summary>Bursztynowy wyświetlacz stanu (sv-status), wiele linii.</summary>
        public static void Status(Rect r, string text)
        {
            Ensure();
            Fill(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), C(0x0c0d0d));
            Fill(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), C(0x3a3c3e));
            GUI.DrawTexture(r, status);
            GUIStyle s = Text(13, StatusText, TextAnchor.UpperLeft, true);
            Color o = s.normal.textColor;
            s.normal.textColor = new Color(1f, 0.6f, 0.1f, 0.25f);
            GUI.Label(new Rect(r.x + 10, r.y + 7, r.width - 14, r.height - 8), text, s);
            s.normal.textColor = o;
            GUI.Label(new Rect(r.x + 9, r.y + 6, r.width - 14, r.height - 8), text, s);
        }

        /// <summary>Ramka ekranu TV (jak ramka licznika).</summary>
        public static void TvBezel(Rect r)
        {
            Ensure();
            Fill(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), Color.black);
            Fill(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), C(0x3a3c3e));
            GUI.DrawTexture(r, tvBezel);
        }
    }
}
