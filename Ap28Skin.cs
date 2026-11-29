using System;
using System.Collections.Generic;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Wygląd jak panel AP-28 (repo ap28-autopilot-panel): wytarta turkusowa rama, czarna płyta ze śrubami,
    /// grupy w cienkich kremowych ramkach z opisem w przerwie linii, podświetlane klawisze z kolorowymi soczewkami
    /// (bursztyn, zieleń, czerwień, błękit), czarne liczniki bębenkowe w ramce, ciemne przyciski, lampki sygnalizacji
    /// i bursztynowy wyświetlacz stanu. Wszystkie tekstury generowane w kodzie (bez plików).
    /// Kolory wzięte z CSS panelu AP-28 (sv-body, sv-plate, sv-key, sv-lens, sv-ctr, sv-cell, sv-btn, sv-ann, sv-status).
    /// </summary>
    public static class Ap28Skin
    {
        public enum Lens { Amber, Green, Red, Cyan, Orange }

        public static readonly Color Ink = C(0xe1ddc9), Line = new Color(214 / 255f, 210 / 255f, 190 / 255f, 0.5f),
            PlateCol = C(0x111314), BtnText = C(0xd9d5c2), BtnLit = C(0xffc95a), StatusText = C(0xffae20),
            CellText = C(0xece7d2), Phos = new Color(0.49f, 1f, 0.6f), PhosDim = new Color(0.25f, 0.56f, 0.32f);

        private static Texture2D body, plate, keyHouse, ctrBezel, cell, btn, btnDown, btnLit, status, screw, white, tvBezel;
        private static readonly Dictionary<string, Texture2D> lens = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, Texture2D> anns = new Dictionary<string, Texture2D>();
        private static Font sans;
        private static readonly Dictionary<string, GUIStyle> styles = new Dictionary<string, GUIStyle>();
        private static GUIStyle clickStyle;

        private static Color C(int rgb, float a = 1f) { return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a); }

        public static Texture2D White { get { Ensure(); return white; } }

        public static void Ensure()
        {
            if (body != null) return;
            white = Solid(Color.white);
            body = Noise(256, 256, C(0x17625c), 0.06f, true, 11);
            plate = Noise(256, 256, PlateCol, 0.025f, false, 12);
            keyHouse = VGrad(4, 32, C(0x030303), C(0x171818));
            ctrBezel = Solid(C(0x3a3c3e));
            cell = VGradStops(4, 34, new[] { 0f, 0.14f, 0.5f, 0.86f, 1f }, new[] { C(0x000000), C(0x1a1a1a), C(0x2b2b2b), C(0x171717), C(0x000000) });
            btn = Bevel(32, 32, C(0x2c2e30), C(0x151617));
            btnDown = Bevel(32, 32, C(0x151617), C(0x0c0d0d));
            btnLit = Bevel(32, 32, C(0x3a3324), C(0x1d1a12));
            status = Radial(128, 48, C(0x1c1000), C(0x060402));
            tvBezel = Solid(C(0x0c0d0d));
            screw = Screw();
            try { sans = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI Semibold", "Segoe UI", "Arial Bold", "Arial" }, 12); } catch { sans = null; }
        }

        // ------------------------------------------------------------------ tekstury

        private static Texture2D Solid(Color c) { Texture2D t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply(); t.hideFlags = HideFlags.HideAndDontSave; return t; }

        private static Texture2D VGrad(int w, int h, Color top, Color bottom)
        {
            return VGradStops(w, h, new[] { 0f, 1f }, new[] { top, bottom });
        }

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

        private static Texture2D Noise(int w, int h, Color baseC, float amp, bool wear, int seed)
        {
            System.Random r = new System.Random(seed);
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave };
            Color[] px = new Color[w * h];
            for (int i = 0; i < px.Length; i++)
            {
                float n = ((float)r.NextDouble() - 0.5f) * 2f * amp;
                px[i] = new Color(baseC.r + n, baseC.g + n, baseC.b + n, 1f);
            }
            if (wear)
            {
                // przetarcia farby: jasne/ciemne plamki i rysy
                for (int k = 0; k < 90; k++)
                {
                    int cx = r.Next(w), cy = r.Next(h), rad = 1 + r.Next(4);
                    bool light = r.NextDouble() < 0.6;
                    for (int dy = -rad; dy <= rad; dy++)
                        for (int dx = -rad; dx <= rad; dx++)
                        {
                            if (dx * dx + dy * dy > rad * rad) continue;
                            int x = (cx + dx + w) % w, y = (cy + dy + h) % h;
                            Color c = px[y * w + x];
                            px[y * w + x] = light ? Color.Lerp(c, C(0x9fb8b0), 0.45f) : Color.Lerp(c, C(0x062a27), 0.5f);
                        }
                }
                for (int k = 0; k < 25; k++)
                {
                    float x = r.Next(w), y = r.Next(h), a = (float)(r.NextDouble() * Math.PI * 2); int len = 6 + r.Next(18);
                    for (int s = 0; s < len; s++)
                    {
                        int xi = ((int)(x + Math.Cos(a) * s) % w + w) % w, yi = ((int)(y + Math.Sin(a) * s) % h + h) % h;
                        px[yi * w + xi] = Color.Lerp(px[yi * w + xi], C(0x8fa9a2), 0.35f);
                    }
                }
            }
            t.SetPixels(px); t.Apply(); return t;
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

        private static Texture2D Screw()
        {
            int n = 16; Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - 7.5f, dy = y - 7.5f, d = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = new Color(0, 0, 0, 0);
                    if (d < 7.5f)
                    {
                        float hl = Mathf.Clamp01(1f - Mathf.Sqrt((x - 5.5f) * (x - 5.5f) + (y - 10.5f) * (y - 10.5f)) / 9f);
                        c = Color.Lerp(C(0x3a3b36), C(0xd6d7d2), hl);
                        if (d > 6.6f) c = C(0x121210);
                        if (Mathf.Abs(dx * 0.7f + dy * 0.7f) < 0.8f && d < 5.5f) c = C(0x2a2b27);   // nacięcie
                    }
                    t.SetPixel(x, y, c);
                }
            t.Apply(); return t;
        }

        /// <summary>Soczewka klawisza: świecąca (jasny środek, połysk u góry) albo zgaszona (ciemna w kolorze barwnika).</summary>
        private static Texture2D LensTex(Lens l, bool lit)
        {
            string key = l + (lit ? "1" : "0");
            Texture2D t;
            if (lens.TryGetValue(key, out t) && t != null) return t;
            Color mid, edge;
            switch (l)
            {
                case Lens.Green: mid = C(0x9ff5c4); edge = C(0x2f9a63); break;
                case Lens.Red: mid = C(0xff6a4a); edge = C(0xa02a18); break;
                case Lens.Cyan: mid = C(0xa8fbfd); edge = C(0x2aa6ad); break;
                case Lens.Orange: mid = C(0xd8783e); edge = C(0x8a3a1a); break;
                default: mid = C(0xffd77a); edge = C(0xb08b36); break;
            }
            if (!lit) { mid = Color.Lerp(mid, Color.black, 0.62f); edge = Color.Lerp(edge, Color.black, 0.7f); }
            int w = 48, h = 32;
            t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float dx = (x - w / 2f) / (w / 2f), dy = (y - h * 0.45f) / (h / 2f);
                    Color c = Color.Lerp(mid, edge, Mathf.Clamp01(Mathf.Sqrt(dx * dx * 0.6f + dy * dy) * 0.85f));
                    float top = (y + 0.5f) / h;                          // 1 = góra
                    if (top > 0.58f) c = Color.Lerp(c, Color.white, (top - 0.58f) * (lit ? 0.42f : 0.18f));
                    if (top < 0.15f) c = Color.Lerp(c, Color.black, 0.3f);
                    if (x == 0 || x == w - 1 || y == 0 || y == h - 1) c = Color.Lerp(c, Color.black, 0.4f);
                    t.SetPixel(x, y, c);
                }
            t.Apply(); lens[key] = t; return t;
        }

        private static Texture2D AnnTex(Lens l, bool on)
        {
            string key = l + (on ? "1" : "0");
            Texture2D t;
            if (anns.TryGetValue(key, out t) && t != null) return t;
            Color a, b;
            switch (l)
            {
                case Lens.Green: a = on ? C(0x2f8a45) : C(0x12301a); b = on ? C(0x165a27) : C(0x0a1c0f); break;
                case Lens.Red: a = on ? C(0xc84a2a) : C(0x3a1a12); b = on ? C(0x8a2410) : C(0x22100b); break;
                case Lens.Cyan: a = on ? C(0x3ab8be) : C(0x123234); b = on ? C(0x1a7a80) : C(0x0a1c1d); break;
                default: a = on ? C(0xd49a2a) : C(0x3a2c10); b = on ? C(0x9a6a14) : C(0x221a08); break;
            }
            t = Bevel(24, 16, a, b);
            anns[key] = t; return t;
        }

        private static Color AnnText(Lens l, bool on)
        {
            if (on) switch (l) { case Lens.Green: return C(0xd8ffe0); case Lens.Red: return C(0xfff0e0); case Lens.Cyan: return C(0xe8fffe); default: return C(0x2a1a04); }
            switch (l) { case Lens.Green: return C(0x2f5a38); case Lens.Red: return C(0x5a2a18); case Lens.Cyan: return C(0x2a5a5c); default: return C(0x5a4212); }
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

        /// <summary>Rama i płyta z czterema śrubami. Zwraca prostokąt wnętrza płyty.</summary>
        public static Rect Frame(Rect r)
        {
            Ensure();
            GUI.DrawTextureWithTexCoords(r, body, new Rect(0, 0, r.width / 256f, r.height / 256f));
            Rect p = new Rect(r.x + 12, r.y + 12, r.width - 24, r.height - 24);
            Fill(new Rect(p.x - 1, p.y - 1, p.width + 2, p.height + 2), Color.black);
            GUI.DrawTextureWithTexCoords(p, plate, new Rect(0, 0, p.width / 256f, p.height / 256f));
            GUI.DrawTexture(new Rect(p.x + 4, p.y + 4, 13, 13), screw);
            GUI.DrawTexture(new Rect(p.xMax - 17, p.y + 4, 13, 13), screw);
            GUI.DrawTexture(new Rect(p.x + 4, p.yMax - 17, 13, 13), screw);
            GUI.DrawTexture(new Rect(p.xMax - 17, p.yMax - 17, 13, 13), screw);
            return p;
        }

        /// <summary>Ramka grupy z opisem wpisanym w przerwę górnej linii.</summary>
        public static void Group(Rect r, string label)
        {
            Ensure();
            Fill(new Rect(r.x, r.y, 1, r.height), Line); Fill(new Rect(r.xMax - 1, r.y, 1, r.height), Line);
            Fill(new Rect(r.x, r.yMax - 1, r.width, 1), Line);
            GUIStyle s = Text(10, Ink, TextAnchor.MiddleLeft);
            string t = Spaced(label);
            float lw = string.IsNullOrEmpty(label) ? 0 : s.CalcSize(new GUIContent(t)).x + 10;
            Fill(new Rect(r.x, r.y, 8, 1), Line);
            Fill(new Rect(r.x + 8 + lw, r.y, Math.Max(0, r.width - 8 - lw), 1), Line);
            if (lw > 0) GUI.Label(new Rect(r.x + 13, r.y - 7, lw, 14), t, s);
        }

        /// <summary>Podświetlany klawisz (obudowa + soczewka). Zwraca true po kliknięciu.</summary>
        public static bool Key(Rect r, string label, Lens l, bool lit, bool enabled = true, string caption = null)
        {
            Ensure();
            GUI.DrawTexture(r, keyHouse);
            Fill(new Rect(r.x, r.y, r.width, 1), Color.black); Fill(new Rect(r.x, r.yMax - 1, r.width, 1), C(0x333333));
            Rect lr = new Rect(r.x + 3, r.y + 3, r.width - 6, r.height - 6);
            GUI.DrawTexture(lr, LensTex(l, lit));
            Color tc = lit ? C(0x16120a) : Color.Lerp(LensTex(l, false).GetPixel(24, 16), Color.black, 0.45f);
            if (l == Lens.Cyan && lit) tc = C(0x0a2a2c);
            int fs = label != null && label.Length > 8 ? 9 : 11;
            GUI.Label(lr, label, Text(fs, tc, TextAnchor.MiddleCenter));
            if (caption != null) GUI.Label(new Rect(r.x - 6, r.yMax + 2, r.width + 12, 12), Spaced(caption), Text(9, new Color(Ink.r, Ink.g, Ink.b, 0.8f), TextAnchor.MiddleCenter));
            bool en = GUI.enabled; GUI.enabled = en && enabled;
            bool hit = GUI.Button(r, GUIContent.none, Click);
            GUI.enabled = en;
            return hit;
        }

        /// <summary>Ciemny przycisk (sv-btn); lit = bursztynowy napis jak wybrana pozycja.</summary>
        public static bool Btn(Rect r, string label, bool lit = false, bool enabled = true)
        {
            Ensure();
            bool en = GUI.enabled; GUI.enabled = en && enabled;
            bool down = r.Contains(Event.current.mousePosition) && Input.GetMouseButton(0) && GUI.enabled;
            GUI.DrawTexture(r, down ? btnDown : lit ? btnLit : btn);
            Color tc = !GUI.enabled ? new Color(BtnText.r, BtnText.g, BtnText.b, 0.35f) : lit ? BtnLit : BtnText;
            GUI.Label(r, Spaced(label), Text(r.height < 22 ? 9 : 10, tc, TextAnchor.MiddleCenter));
            bool hit = GUI.Button(r, GUIContent.none, Click);
            GUI.enabled = en;
            return hit;
        }

        /// <summary>Mały przycisk-kołyska (sv-rock) – trzymany zwraca true co klatkę.</summary>
        public static bool Rock(Rect r, string glyph, bool repeat)
        {
            Ensure();
            bool down = r.Contains(Event.current.mousePosition) && Input.GetMouseButton(0);
            GUI.DrawTexture(r, down ? btnDown : btn);
            GUI.Label(r, glyph, Text(10, BtnText, TextAnchor.MiddleCenter, true));
            return repeat ? GUI.RepeatButton(r, GUIContent.none, Click) : GUI.Button(r, GUIContent.none, Click);
        }

        /// <summary>Lampka sygnalizacji (sv-ann) z napisem; klikalna, gdy podano onClick.</summary>
        public static bool Ann(Rect r, string label, Lens l, bool on, bool clickable = false)
        {
            Ensure();
            Fill(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), C(0x2c2e30));
            Fill(new Rect(r.x - 3, r.y - 3, r.width + 6, 1), C(0x0b0c0d));
            GUI.DrawTexture(r, AnnTex(l, on));
            GUI.Label(r, label, Text(r.width < 64 ? 8 : 9, AnnText(l, on), TextAnchor.MiddleCenter));
            return clickable && GUI.Button(r, GUIContent.none, Click);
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

        public static float CounterWidth(string digits, float cw = 14f)
        {
            float w = 0;
            foreach (char c in digits) w += (c == '.' || c == ',') ? cw * 0.45f : cw + 1f;
            return w + 8;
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
