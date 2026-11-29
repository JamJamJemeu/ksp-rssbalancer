using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Grafika pulpitów КУРС i ПУМ wypieczona z CSS i tekstur panelu AP-28 (skórka An-28) – tła okien, lampki,
    /// przyciski, dźwignie, pokrętło, lampki sygnalizacji, komórki liczników i atlas liter (wektorowe litery AP-28).
    /// Pliki PNG w GameData/RSSBalancer/PluginData/Panels (PluginData – GameDatabase ich nie ładuje drugi raz).
    /// Wszystkie PNG są w skali 2x – rysowane w połowie rozmiaru dają ostre krawędzie.
    /// </summary>
    public static class PanelArt
    {
        private static bool tried;
        private static readonly Dictionary<string, Texture2D> tex = new Dictionary<string, Texture2D>();
        private static Texture2D atlas;
        private static readonly Dictionary<char, Vector3> glyphs = new Dictionary<char, Vector3>();   // x, y, advance (px atlasu w skali 1x)
        private static float em = 32f, scale = 2f;
        private static GUIStyle click;
        public static string Error;

        private static string Dir { get { return Path.Combine(Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), "RSSBalancer"), Path.Combine("PluginData", "Panels")); } }

        public static bool Ok { get { Load(); return Error == null && atlas != null; } }

        private static void Load()
        {
            if (tried) return; tried = true;
            try
            {
                if (!Directory.Exists(Dir)) { Error = "brak " + Dir; return; }
                foreach (string f in Directory.GetFiles(Dir, "*.png"))
                {
                    string n = Path.GetFileNameWithoutExtension(f);
                    bool mips = n == "glyphs";
                    Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, mips) { hideFlags = HideFlags.HideAndDontSave };
                    t.LoadImage(File.ReadAllBytes(f));
                    t.wrapMode = TextureWrapMode.Clamp; t.filterMode = mips ? FilterMode.Trilinear : FilterMode.Bilinear;
                    if (mips) t.mipMapBias = -0.4f;
                    if (n == "status_lines") t.wrapMode = TextureWrapMode.Repeat;
                    tex[n] = t;
                }
                tex.TryGetValue("glyphs", out atlas);
                string cf = Path.Combine(Dir, "glyphs.cfg");
                ConfigNode root = ConfigNode.Load(cf);
                ConfigNode g = root != null ? (root.GetNode("RSSB_GLYPHS") ?? root) : null;
                if (g == null || atlas == null) { Error = "brak atlasu liter"; return; }
                float.TryParse(g.GetValue("em"), NumberStyles.Float, CultureInfo.InvariantCulture, out em);
                float.TryParse(g.GetValue("scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
                foreach (string v in g.GetValues("g"))
                {
                    string[] p = v.Split(',');
                    if (p.Length < 4) continue;
                    int code; float x, y, a;
                    if (!int.TryParse(p[0].Trim(), out code)) continue;
                    float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x);
                    float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
                    float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out a);
                    glyphs[(char)code] = new Vector3(x, y, a);
                }
                click = new GUIStyle();
            }
            catch (Exception e) { Error = e.Message; Debug.LogException(e); }
        }

        public static Texture2D Tex(string name) { Load(); Texture2D t; return tex.TryGetValue(name, out t) ? t : null; }

        /// <summary>Rysuje sprite w prostokącie (rozmiar 1x = połowa pikseli PNG).</summary>
        public static void Sprite(string name, Rect r)
        {
            Texture2D t = Tex(name);
            if (t != null) GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true);
        }
        /// <summary>Sprite wycentrowany w punkcie, w naturalnym rozmiarze (PNG/2) albo przeskalowany.</summary>
        public static Rect SpriteAt(string name, Vector2 c, float k = 1f)
        {
            Texture2D t = Tex(name);
            if (t == null) return new Rect(c.x, c.y, 0, 0);
            float w = t.width / scale * k, h = t.height / scale * k;
            Rect r = new Rect(c.x - w / 2, c.y - h / 2, w, h);
            GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true);
            return r;
        }

        public static bool Hit(Rect r) { Load(); return GUI.Button(r, GUIContent.none, click); }

        // ------------------------------------------------------------------ tekst literami AP-28

        public static float TextWidth(string s, float size, float gap = 1f)
        {
            Load();
            float k = size / em, w = 0;
            foreach (char c in s)
            {
                Vector3 g;
                if (c == ' ') w += size * 0.32f;
                else if (glyphs.TryGetValue(c, out g) || glyphs.TryGetValue(char.ToUpperInvariant(c), out g)) w += g.z * k + gap;
                else w += size * 0.6f;
            }
            return w;
        }

        /// <summary>Tekst: x,y = lewy brzeg i środek wysokości wersalików; align 0 lewo, 1 środek (x = środek), 2 prawo (x = prawy brzeg).</summary>
        public static void Text(float x, float y, string s, float size, Color col, int align = 0, float gap = 1f)
        {
            Load();
            if (atlas == null || string.IsNullOrEmpty(s)) return;
            float wTot = TextWidth(s, size, gap);
            if (align == 1) x -= wTot / 2; else if (align == 2) x -= wTot;
            float k = size / em;
            float top = y - 0.44f * size;               // linia bazowa na 0,8 em, wersaliki ~0,73 em
            Color o = GUI.color; GUI.color = new Color(col.r, col.g, col.b, col.a * o.a);
            float aw = atlas.width, ah = atlas.height;
            foreach (char c in s)
            {
                Vector3 g;
                if (c == ' ') { x += size * 0.32f; continue; }
                if (!glyphs.TryGetValue(c, out g) && !glyphs.TryGetValue(char.ToUpperInvariant(c), out g)) { x += size * 0.6f; continue; }
                float cw = g.z;
                Rect uv = new Rect(g.x * scale / aw, 1f - (g.y + em) * scale / ah, cw * scale / aw, em * scale / ah);
                GUI.DrawTextureWithTexCoords(new Rect(x, top, cw * k, em * k), atlas, uv, true);
                x += cw * k + gap;
            }
            GUI.color = o;
        }

        // ------------------------------------------------------------------ elementy

        public static readonly Color Ink = new Color(0.902f, 0.890f, 0.839f, 0.92f), Amber = new Color(1f, 0.682f, 0.125f), CellInk = new Color(0.925f, 0.906f, 0.824f);

        /// <summary>Licznik bębenkowy z komórek AP-28 (cell14 / cell11) w ramce sv-ctr. Zwraca szerokość.</summary>
        public static float Counter(float x, float y, string s, bool big)
        {
            string pre = big ? "cell14_" : "cell11_";
            float h = big ? 26 : 20, cw = big ? 14 : 11, dw = big ? 7 : 5;
            float w = 6;
            foreach (char c in s) w += (c == '.' ? dw : cw) + 1;
            // ramka jak .sv-ctr: 1px czarna, 2px #3a3c3e, 1px #0c0d0d
            Fill(new Rect(x - 4, y - 4, w + 8, h + 14), new Color(0.047f, 0.051f, 0.051f));
            Fill(new Rect(x - 3, y - 3, w + 6, h + 12), new Color(0.227f, 0.235f, 0.243f));
            Fill(new Rect(x - 1, y - 1, w + 2, h + 8), Color.black);
            float cx = x + 3;
            foreach (char c in s)
            {
                string n = c == '+' ? "plus" : c == '-' ? "minus" : c == '.' ? "dot" : c.ToString();
                float ww = c == '.' ? dw : cw;
                Texture2D t = Tex(pre + n);
                if (t != null) GUI.DrawTexture(new Rect(cx, y + 3, ww, h), t);
                else Fill(new Rect(cx, y + 3, ww, h), new Color(0.1f, 0.1f, 0.1f));
                cx += ww + 1;
            }
            // szybka jak .sv-ctr::after: ukośny odblask z ostrą krawędzią + cień wewnętrzny
            Sprite("glass_ctr", new Rect(x - 1, y - 1, w + 2, h + 8));
            return w;
        }
        public static float CounterWidth(string s, bool big)
        {
            float cw = big ? 14 : 11, dw = big ? 7 : 5, w = 6;
            foreach (char c in s) w += (c == '.' ? dw : cw) + 1;
            return w;
        }

        public static void Fill(Rect r, Color c) { Color o = GUI.color; GUI.color = c; GUI.DrawTexture(r, Ap28Skin.White); GUI.color = o; }

        /// <summary>Kopułkowa lampka An-28 (amber / green) o średnicy d.</summary>
        public static bool Lamp(Vector2 c, float d, string col, bool on, bool clickable = false)
        {
            SpriteAt("lamp_" + col + "_" + (on ? "1" : "0"), c, d / 30f);
            return clickable && Hit(new Rect(c.x - d / 2, c.y - d / 2, d, d));
        }

        /// <summary>Okrągły przycisk An-28 o średnicy d; wciśnięty schodzi o 1 px.</summary>
        public static bool RoundButton(Vector2 c, float d, bool red = false, bool enabled = true)
        {
            Rect r = new Rect(c.x - d / 2, c.y - d / 2, d, d);
            bool down = enabled && r.Contains(Event.current.mousePosition) && Input.GetMouseButton(0);
            Color o = GUI.color; if (!enabled) GUI.color = new Color(0.6f, 0.6f, 0.6f, 1f);
            SpriteAt(red ? "rbtn_red" : "rbtn", c + new Vector2(0, down ? 1 : 0), d / 36f);
            GUI.color = o;
            return enabled && Hit(r);
        }

        /// <summary>Przełącznik dźwigienkowy An-28 (nakrętka w punkcie c). Zwraca nowy stan.</summary>
        public static bool Lever(Vector2 c, bool up, bool enabled = true)
        {
            Texture2D t = Tex(up ? "lever_up" : "lever_down");
            if (t != null)
            {
                float w = t.width / scale, h = t.height / scale;
                Color o = GUI.color; if (!enabled) GUI.color = new Color(0.7f, 0.7f, 0.7f, 1f);
                GUI.DrawTexture(new Rect(c.x - w / 2, c.y - 37, w, h), t);
                GUI.color = o;
            }
            if (enabled && Hit(new Rect(c.x - 16, c.y - 38, 32, 76))) return !up;
            return up;
        }

        /// <summary>Pokrętło An-28 (żebrowane) z białym wskaźnikiem; podziałka i opisy są w tle. Klik = następna pozycja.</summary>
        public static int Knob(Vector2 c, float r, int n, int sel, Texture2D px)
        {
            float span = n <= 2 ? 70f : 100f;
            float ang = -span / 2 + span * sel / Math.Max(1, n - 1);
            float k = (2 * r) / 46f;                         // żebrowany pierścień zajmuje ~46 z 60 px sprite'a
            Matrix4x4 m = GUI.matrix;
            GUIUtility.RotateAroundPivot(ang, c);
            SpriteAt("knob", c, k);
            Vector2 d = new Vector2(0, -1);
            DockingScreen.Line(px, c + d * r * 0.15f, c + d * r * 0.85f, new Color(0.95f, 0.94f, 0.9f), 2.5f);
            GUI.matrix = m;
            SpriteAt("knob_spec", c, k);
            // klik w opis pozycji albo w pokrętło
            for (int i = 0; i < n; i++)
            {
                float a = (-span / 2 + span * i / Math.Max(1, n - 1)) * Mathf.Deg2Rad;
                Vector2 lp = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * (r + 22);
                if (Hit(new Rect(lp.x - 18, lp.y - 9, 36, 18))) return i;
            }
            if (Hit(new Rect(c.x - r, c.y - r, 2 * r, 2 * r))) return (sel + 1) % n;
            return sel;
        }

        /// <summary>Lampka sygnalizacji AP-28 z wypieczonym napisem (sprite ann_NAZWA_0/1, wnętrze 50x16).</summary>
        public static void Ann(string name, float x, float y, bool on)
        {
            Texture2D t = Tex("ann_" + name + "_" + (on ? "1" : "0"));
            if (t != null) GUI.DrawTexture(new Rect(x - 8, y - 8, t.width / scale, t.height / scale), t);
        }

        /// <summary>Tekst na bursztynowym wyświetlaczu (tło w tle okna) + prążki.</summary>
        public static void Status(Rect r, string l1, string l2)
        {
            float sz = 13f;
            Color glow = new Color(1f, 0.6f, 0.1f, 0.25f);
            Text(r.x + 11, r.y + 13, l1, sz, glow, 0, 1.2f); Text(r.x + 11, r.y + 31, l2, sz, glow, 0, 1.2f);
            Text(r.x + 10, r.y + 12, l1, sz, Amber, 0, 1.2f); Text(r.x + 10, r.y + 30, l2, sz, Amber, 0, 1.2f);
            Sprite(r.width > 500 ? "glass_st2" : "glass_st1", r);
            Texture2D t = Tex("status_lines");
            if (t != null) GUI.DrawTextureWithTexCoords(r, t, new Rect(0, 0, r.width / (t.width / scale), r.height / (t.height / scale)), true);
        }
    }
}
