using System;
using System.Collections.Generic;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Wygląd „wypukły” jak skórka An-28 panelu AP-28: osobne płyty z czarnego lakieru młotkowego (marszczonego)
    /// wystające nad turkusową blachę (cień, jasna krawędź u góry, ciemna u dołu, odpryski farby na rogach, śruby),
    /// kopułkowe lampki z poświatą, okrągłe przyciski z chromowanym pierścieniem, przełączniki dźwigienkowe,
    /// pokrętło z podziałką. Liczniki, lampki sygnalizacji i wyświetlacz stanu – z Ap28Skin.
    /// Tekstury generowane w kodzie i zapamiętywane według rozmiaru.
    /// </summary>
    public static class An28Skin
    {
        private static Texture2D teal, crinkle, shadow, glow, nut, knob, white;
        private static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();
        private static GUIStyle click;
        private static Texture2D px;

        private static Color C(int rgb, float a = 1f) { return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a); }
        public static readonly Color Ink = C(0xe6e3d6), InkDim = C(0xb6b8b7);

        public static void Ensure()
        {
            if (teal != null) return;
            Ap28Skin.Ensure();
            white = Ap28Skin.White;
            px = white;
            teal = TealTex();
            crinkle = Crinkle(256, 7);
            shadow = SoftRect(64, 64, 10);
            glow = Halo(64);
            nut = Chrome(32, false);
            knob = KnobTex(64);
            click = new GUIStyle();
        }

        // ------------------------------------------------------------------ generowanie tekstur

        private static Texture2D New(int w, int h, TextureWrapMode wrap = TextureWrapMode.Clamp)
        { return new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = wrap, hideFlags = HideFlags.HideAndDontSave }; }

        private static float[,] Smooth(int n, int cells, System.Random r)
        {
            float[,] g = new float[cells + 1, cells + 1];
            for (int i = 0; i <= cells; i++) for (int j = 0; j <= cells; j++) g[i, j] = (float)r.NextDouble();
            for (int i = 0; i <= cells; i++) { g[i, cells] = g[i, 0]; g[cells, i] = g[0, i]; }
            float[,] o = new float[n, n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float fx = x * (float)cells / n, fy = y * (float)cells / n;
                    int ix = (int)fx, iy = (int)fy; float u = fx - ix, v = fy - iy;
                    u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v);
                    o[x, y] = Mathf.Lerp(Mathf.Lerp(g[ix, iy], g[ix + 1, iy], u), Mathf.Lerp(g[ix, iy + 1], g[ix + 1, iy + 1], u), v);
                }
            return o;
        }

        /// <summary>Czarny lakier młotkowy: wypukłe zmarszczki (emboss szumu) + drobne ziarno.</summary>
        private static Texture2D Crinkle(int n, int seed)
        {
            System.Random r = new System.Random(seed);
            float[,] a = Smooth(n, 32, r), b = Smooth(n, 64, r);
            Texture2D t = New(n, n, TextureWrapMode.Repeat);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float h0 = a[x, y] * 0.6f + b[x, y] * 0.4f;
                    float h1 = a[(x + 1) % n, (y + 1) % n] * 0.6f + b[(x + 1) % n, (y + 1) % n] * 0.4f;
                    float sh = (h0 - h1) * 3.2f;                       // światło z lewej-góry
                    float g = 0.085f + sh * 0.09f + ((float)r.NextDouble() - 0.5f) * 0.022f;
                    t.SetPixel(x, y, new Color(g, g * 1.02f, g * 1.05f, 1f));
                }
            t.Apply(); return t;
        }

        private static Texture2D TealTex()
        {
            System.Random r = new System.Random(3);
            int n = 256; float[,] a = Smooth(n, 16, r);
            Texture2D t = New(n, n, TextureWrapMode.Repeat);
            Color b = C(0x1f8f87);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float k = (a[x, y] - 0.5f) * 0.10f + ((float)r.NextDouble() - 0.5f) * 0.03f;
                    t.SetPixel(x, y, new Color(b.r + k, b.g + k, b.b + k, 1f));
                }
            for (int s = 0; s < 40; s++)
            {
                int cx = r.Next(n), cy = r.Next(n), rad = 1 + r.Next(3);
                for (int dy = -rad; dy <= rad; dy++) for (int dx = -rad; dx <= rad; dx++)
                    if (dx * dx + dy * dy <= rad * rad) t.SetPixel((cx + dx + n) % n, (cy + dy + n) % n, C(0x0d4a46));
            }
            t.Apply(); return t;
        }

        private static Texture2D SoftRect(int w, int h, int blur)
        {
            Texture2D t = New(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Max(0, Mathf.Max(blur - x, x - (w - 1 - blur))), dy = Mathf.Max(0, Mathf.Max(blur - y, y - (h - 1 - blur)));
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / blur;
                    t.SetPixel(x, y, new Color(0, 0, 0, Mathf.Clamp01(1 - d) * 0.55f));
                }
            t.Apply(); return t;
        }

        private static Texture2D Halo(int n)
        {
            Texture2D t = New(n, n);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                    float a = Mathf.Clamp01(1 - d); a = a * a;
                    t.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            t.Apply(); return t;
        }

        /// <summary>Chromowany pierścień/nakrętka: gradient jasny u góry, ciemny u dołu.</summary>
        private static Texture2D Chrome(int n, bool ring)
        {
            Texture2D t = New(n, n);
            float R = n / 2f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - R, dy = y + 0.5f - R, d = Mathf.Sqrt(dx * dx + dy * dy) / R;
                    Color c = new Color(0, 0, 0, 0);
                    if (d <= 1f)
                    {
                        float f = (dy / R + 1) / 2f;            // 1 = góra (y rośnie w górę w teksturze)
                        float ang = Mathf.Atan2(dy, dx);
                        float g = 0.35f + 0.5f * f + 0.12f * Mathf.Sin(ang * 6);
                        c = new Color(g, g, g * 1.02f, 1f);
                        if (d > 0.93f) c = Color.Lerp(c, Color.black, 0.6f);
                    }
                    t.SetPixel(x, y, c);
                }
            t.Apply(); return t;
        }

        private static Texture2D KnobTex(int n)
        {
            Texture2D t = New(n, n);
            float R = n / 2f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - R, dy = y + 0.5f - R, d = Mathf.Sqrt(dx * dx + dy * dy) / R;
                    float ang = Mathf.Atan2(dy, dx);
                    Color c = new Color(0, 0, 0, 0);
                    float rib = 0.93f + 0.07f * Mathf.Cos(ang * 24);
                    if (d <= rib)
                    {
                        float f = (dy / R + 1) / 2f;
                        float g = d < 0.62f ? 0.10f + 0.10f * f : 0.06f + 0.16f * f * (0.6f + 0.4f * Mathf.Cos(ang * 24));
                        if (d < 0.62f && d > 0.58f) g = 0.2f;
                        c = new Color(g, g, g, 1f);
                        if (d > rib - 0.04f) c = Color.Lerp(c, Color.black, 0.6f);
                    }
                    t.SetPixel(x, y, c);
                }
            t.Apply(); return t;
        }

        /// <summary>Wypukła płyta danego rozmiaru: lakier młotkowy, fazka, zaokrąglone rogi, odpryski farby, śruby.</summary>
        private static Texture2D PanelTex(int w, int h)
        {
            string key = "P" + w + "x" + h;
            Texture2D t;
            if (cache.TryGetValue(key, out t) && t != null) return t;
            System.Random r = new System.Random(w * 31 + h);
            t = New(w, h);
            Color[] cr = crinkle.GetPixels();
            int n = crinkle.width;
            float rad = 7f;
            Color[] o = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // zaokrąglone rogi
                    float cx = Mathf.Clamp(x + 0.5f, rad, w - rad), cy = Mathf.Clamp(y + 0.5f, rad, h - rad);
                    float dc = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                    if (dc > rad) { o[y * w + x] = new Color(0, 0, 0, 0); continue; }
                    Color c = cr[(y % n) * n + (x % n)];
                    float edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    // fazka: góra/lewo jaśniej, dół/prawo ciemniej (y=0 to dół tekstury)
                    if (edge < 4)
                    {
                        float k = (4 - edge) / 4f;
                        bool lit = (y > h - 5) || (x < 4 && y > 4);
                        c = lit ? Color.Lerp(c, C(0x6a6e70), 0.55f * k) : Color.Lerp(c, Color.black, 0.65f * k);
                    }
                    if (dc > rad - 1.2f || edge < 1) c = Color.Lerp(c, Color.black, 0.7f);
                    o[y * w + x] = c;
                }
            // odpryski farby na krawędziach (jasny podkład), gęściej przy rogach
            for (int s = 0; s < (w + h) / 9; s++)
            {
                int side = r.Next(4);
                int px0 = side < 2 ? r.Next(w) : (side == 2 ? r.Next(6) : w - 1 - r.Next(6));
                int py0 = side >= 2 ? r.Next(h) : (side == 0 ? r.Next(6) : h - 1 - r.Next(6));
                bool corner = (px0 < 30 || px0 > w - 30) && (py0 < 30 || py0 > h - 30);
                if (!corner && r.NextDouble() < 0.6) continue;
                int sr = 1 + r.Next(corner ? 4 : 2);
                for (int dy = -sr; dy <= sr; dy++) for (int dx = -sr; dx <= sr; dx++)
                {
                    int xx = px0 + dx, yy = py0 + dy;
                    if (xx < 0 || yy < 0 || xx >= w || yy >= h || dx * dx + dy * dy > sr * sr + r.Next(2)) continue;
                    if (o[yy * w + xx].a < 0.5f) continue;
                    o[yy * w + xx] = Color.Lerp(C(0xcfcfc6), C(0x8a8c88), (float)r.NextDouble() * 0.5f);
                }
            }
            t.SetPixels(o); t.Apply();
            cache[key] = t; return t;
        }

        private static Texture2D LampTex(Color col, bool on, int n)
        {
            string key = "L" + col + on + n;
            Texture2D t;
            if (cache.TryGetValue(key, out t) && t != null) return t;
            t = New(n, n);
            float R = n / 2f;
            Color mid = on ? Color.Lerp(col, Color.white, 0.55f) : Color.Lerp(col, Color.black, 0.55f);
            Color edge = on ? col : Color.Lerp(col, Color.black, 0.8f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - R, dy = y + 0.5f - R, d = Mathf.Sqrt(dx * dx + dy * dy) / R;
                    Color c = new Color(0, 0, 0, 0);
                    if (d <= 1f)
                    {
                        if (d > 0.78f)
                        {   // ciemny pierścień oprawy
                            float f = (dy / R + 1) / 2f; float g = 0.08f + 0.22f * f;
                            c = new Color(g, g, g, 1f);
                        }
                        else
                        {
                            float dd = d / 0.78f;
                            c = Color.Lerp(mid, edge, Mathf.Clamp01(dd * dd));
                            // odblask kopułki (lewa-góra)
                            float hx = dx / R + 0.28f, hy = dy / R - 0.32f;
                            float hl = Mathf.Clamp01(1 - Mathf.Sqrt(hx * hx + hy * hy) / 0.28f);
                            c = Color.Lerp(c, Color.white, hl * (on ? 0.75f : 0.35f));
                        }
                        c.a = 1f;
                    }
                    t.SetPixel(x, y, c);
                }
            t.Apply(); cache[key] = t; return t;
        }

        private static Texture2D ButtonTex(int n, bool down, Color cap)
        {
            string key = "B" + n + down + cap;
            Texture2D t;
            if (cache.TryGetValue(key, out t) && t != null) return t;
            t = New(n, n);
            float R = n / 2f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - R, dy = y + 0.5f - R, d = Mathf.Sqrt(dx * dx + dy * dy) / R;
                    float f = (dy / R + 1) / 2f;
                    Color c = new Color(0, 0, 0, 0);
                    if (d <= 1f)
                    {
                        if (d > 0.62f)
                        {   // chromowany pierścień
                            float g = down ? 0.25f + 0.35f * (1 - f) : 0.3f + 0.55f * f;
                            float ringPos = (d - 0.62f) / 0.38f;
                            g *= 0.75f + 0.25f * Mathf.Sin(ringPos * Mathf.PI);
                            c = new Color(g, g, g * 1.02f, 1f);
                            if (d > 0.95f) c = Color.Lerp(c, Color.black, 0.6f);
                        }
                        else
                        {   // nasadka
                            float g = down ? 0.75f : 1f;
                            float sh = down ? (1 - f) * 0.25f : f * 0.35f;
                            c = new Color(cap.r * g + sh * 0.5f, cap.g * g + sh * 0.5f, cap.b * g + sh * 0.5f, 1f);
                            if (d > 0.58f) c = Color.Lerp(c, Color.black, 0.5f);
                        }
                    }
                    t.SetPixel(x, y, c);
                }
            t.Apply(); cache[key] = t; return t;
        }

        // ------------------------------------------------------------------ rysowanie

        private static void Fill(Rect r, Color c) { Color o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }

        /// <summary>Tło okna: turkusowa blacha.</summary>
        public static void Background(Rect r)
        {
            Ensure();
            GUI.DrawTextureWithTexCoords(r, teal, new Rect(0, 0, r.width / 256f, r.height / 256f));
        }

        /// <summary>Wypukła płyta z tytułem (wyśrodkowanym albo z lewej) i śrubami. Zwraca wnętrze.</summary>
        public static Rect Panel(Rect r, string title, bool centerTitle = false)
        {
            Ensure();
            GUI.DrawTexture(new Rect(r.x - 3, r.y + 1, r.width + 9, r.height + 8), shadow);
            GUI.DrawTexture(r, PanelTex((int)r.width, (int)r.height));
            Texture2D sc = SovietSkin.Screw;
            if (sc != null)
            {
                GUI.DrawTexture(new Rect(r.x + 5, r.y + 5, 10, 10), sc); GUI.DrawTexture(new Rect(r.xMax - 15, r.y + 5, 10, 10), sc);
                GUI.DrawTexture(new Rect(r.x + 5, r.yMax - 15, 10, 10), sc); GUI.DrawTexture(new Rect(r.xMax - 15, r.yMax - 15, 10, 10), sc);
            }
            if (!string.IsNullOrEmpty(title))
                GUI.Label(new Rect(r.x + (centerTitle ? 0 : 22), r.y + 8, centerTitle ? r.width : r.width - 44, 18), Ap28Skin.Spaced(title),
                    Ap28Skin.Text(12, Ink, centerTitle ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft));
            return new Rect(r.x + 10, r.y + 28, r.width - 20, r.height - 36);
        }

        /// <summary>Wygrawerowana pionowa linia podziału sekcji (jak między АВТОТРИМ / ПИТАНИЕ).</summary>
        public static void Divider(float x, float y0, float y1)
        {
            Ensure();
            Fill(new Rect(x, y0, 1, y1 - y0), C(0x000000, 0.8f));
            Fill(new Rect(x + 1, y0, 2, y1 - y0), C(0xc4c6c4, 0.55f));
        }
        public static void HDivider(float x0, float x1, float y)
        {
            Ensure();
            Fill(new Rect(x0, y, x1 - x0, 1), C(0x000000, 0.8f));
            Fill(new Rect(x0, y + 1, x1 - x0, 2), C(0xc4c6c4, 0.55f));
        }

        public static void Label(Rect r, string s, int size = 10, TextAnchor a = TextAnchor.MiddleCenter, bool dim = false)
        {
            GUI.Label(r, Ap28Skin.Spaced(s), Ap28Skin.Text(size, dim ? InkDim : Ink, a));
        }

        public static readonly Color LampAmber = C(0xe0951c), LampGreen = C(0x35e08a), LampRed = C(0xff4a2a), LampWhite = C(0xf4f0d8);

        /// <summary>Kopułkowa lampka z poświatą; podpis pod spodem. Klikalna, gdy clickable.</summary>
        public static bool Lamp(Vector2 c, float radius, Color col, bool on, string label, bool clickable = false)
        {
            Ensure();
            if (on)
            {
                Color o = GUI.color; GUI.color = new Color(col.r, col.g, col.b, 0.55f);
                float g = radius * 2.6f;
                GUI.DrawTexture(new Rect(c.x - g, c.y - g, g * 2, g * 2), glow);
                GUI.color = o;
            }
            Rect r = new Rect(c.x - radius, c.y - radius, radius * 2, radius * 2);
            GUI.DrawTexture(r, LampTex(col, on, 48));
            if (!string.IsNullOrEmpty(label)) Label(new Rect(c.x - 60, r.yMax + 4, 120, 14), label, 9);
            return clickable && GUI.Button(r, GUIContent.none, click);
        }

        /// <summary>Okrągły przycisk z chromowanym pierścieniem; podpis pod spodem.</summary>
        public static bool RoundButton(Vector2 c, float radius, string label, Color? capColor = null, bool enabled = true)
        {
            Ensure();
            Rect r = new Rect(c.x - radius, c.y - radius, radius * 2, radius * 2);
            bool en = GUI.enabled; GUI.enabled = en && enabled;
            bool down = GUI.enabled && r.Contains(Event.current.mousePosition) && Input.GetMouseButton(0);
            GUI.DrawTexture(new Rect(r.x - 2, r.y + 1, r.width + 5, r.height + 5), shadow);
            Color cap = capColor ?? C(0x161718);
            Color o = GUI.color; if (!GUI.enabled) GUI.color = new Color(1, 1, 1, 0.55f);
            GUI.DrawTexture(r, ButtonTex(64, down, cap));
            GUI.color = o;
            if (!string.IsNullOrEmpty(label)) Label(new Rect(c.x - 60, r.yMax + 5, 120, 14), label, 9, TextAnchor.MiddleCenter, !GUI.enabled);
            bool hit = GUI.Button(r, GUIContent.none, click);
            GUI.enabled = en;
            return hit;
        }

        /// <summary>Przełącznik dźwigienkowy: górny/dolny opis, dźwignia w górę = on. Zwraca nowy stan.</summary>
        public static bool Toggle(Vector2 c, bool on, string upLabel, string downLabel, string caption = null, bool enabled = true)
        {
            Ensure();
            Rect hit = new Rect(c.x - 16, c.y - 26, 32, 52);
            Label(new Rect(c.x - 60, c.y - 40, 120, 12), upLabel, 9, TextAnchor.MiddleCenter, !on);
            Label(new Rect(c.x - 60, c.y + 28, 120, 12), downLabel, 9, TextAnchor.MiddleCenter, on);
            // nakrętka
            GUI.DrawTexture(new Rect(c.x - 9, c.y - 9, 18, 18), nut);
            Fill(new Rect(c.x - 4, c.y - 4, 8, 8), C(0x202122));
            // dźwignia (chrom) z kulką
            float len = 20f, w = 6f;
            Rect lev = on ? new Rect(c.x - w / 2, c.y - len, w, len) : new Rect(c.x - w / 2, c.y, w, len);
            Fill(new Rect(lev.x + 1, lev.y + 1, lev.width, lev.height), new Color(0, 0, 0, 0.5f));
            Fill(lev, C(0x9a9c9a));
            Fill(new Rect(lev.x, lev.y, 2, lev.height), C(0xe9ebe8));
            Fill(new Rect(lev.xMax - 1.5f, lev.y, 1.5f, lev.height), C(0x4a4d50));
            Vector2 tip = on ? new Vector2(c.x, c.y - len) : new Vector2(c.x, c.y + len);
            GUI.DrawTexture(new Rect(tip.x - 5, tip.y - 5, 10, 10), nut);
            if (caption != null) Label(new Rect(c.x - 60, c.y + 44, 120, 14), caption, 10);
            bool en = GUI.enabled; GUI.enabled = en && enabled;
            bool clicked = GUI.Button(hit, GUIContent.none, click);
            GUI.enabled = en;
            return clicked ? !on : on;
        }

        /// <summary>Pokrętło z podziałką i opisami pozycji wokół (jak ОГРАНИЧЕНИЕ КРЕНА). Klik w opis albo w pokrętło (następna pozycja).</summary>
        public static int Knob(Vector2 c, float radius, string[] pos, int sel, string caption = null)
        {
            Ensure();
            int n = pos.Length;
            float span = n <= 2 ? 70f : 100f;
            int res = sel;
            GUIStyle s = Ap28Skin.Text(10, Ink, TextAnchor.MiddleCenter);
            for (int i = 0; i < n; i++)
            {
                float ang = (-span / 2 + span * i / Math.Max(1, n - 1)) * Mathf.Deg2Rad;     // 0 = do góry
                Vector2 d = new Vector2(Mathf.Sin(ang), -Mathf.Cos(ang));
                DockingScreen.Line(px, c + d * (radius + 3), c + d * (radius + 9), i == sel ? Ink : InkDim, 2f);
                Vector2 lp = c + d * (radius + 22);
                Rect lr = new Rect(lp.x - 30, lp.y - 8, 60, 16);
                s.normal.textColor = i == sel ? Ink : InkDim;
                GUI.Label(lr, pos[i], s);
                if (GUI.Button(lr, GUIContent.none, click)) res = i;
            }
            s.normal.textColor = Ink;
            Rect kr = new Rect(c.x - radius, c.y - radius, radius * 2, radius * 2);
            GUI.DrawTexture(new Rect(kr.x - 2, kr.y + 2, kr.width + 5, kr.height + 5), shadow);
            GUI.DrawTexture(kr, knob);
            float a = (-span / 2 + span * sel / Math.Max(1, n - 1)) * Mathf.Deg2Rad;
            Vector2 dd = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
            DockingScreen.Line(px, c + dd * radius * 0.15f, c + dd * radius * 0.9f, C(0xf2f0e6), 2.5f);
            if (GUI.Button(kr, GUIContent.none, click)) res = (sel + 1) % n;
            if (caption != null) Label(new Rect(c.x - 80, c.y + radius + 8, 160, 14), caption, 9);
            return res;
        }
    }
}
