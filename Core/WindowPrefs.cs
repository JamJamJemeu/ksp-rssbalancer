using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Wspólne zachowanie okien moda w locie: włącznik i położenie zapisywane w PluginData/&lt;plik&gt;.cfg
    /// (te same pliki i klucze co wcześniej: show, x, y + własne klucze okna), utrzymanie okna na ekranie,
    /// zapis po przeciągnięciu i lista okien dla „Ułóż okna” (WindowLayout).
    /// </summary>
    public sealed class WindowPrefs
    {
        public static readonly List<WindowPrefs> All = new List<WindowPrefs>();
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly string Title;
        private readonly string file;
        private readonly bool defaultShow;
        private bool loaded, show, dirty;   // dirty: okno przesunięte, zapis przy puszczeniu myszy
        private bool min;                   // 1.71: zminimalizowane do paska okien (WindowTray)
        /// <summary>1.71: dla okien z własnym włącznikiem (nie Show) – czy okno jest otwarte (pasek pokazuje tylko otwarte).</summary>
        public Func<bool> IsOpen;
        private ConfigNode node;
        private readonly List<KeyValuePair<string, string>> extra = new List<KeyValuePair<string, string>>();

        /// <summary>Położenie i rozmiar okna (współrzędne przed skalowaniem Scale).</summary>
        public Rect Rect;
        /// <summary>Skala rysowania okna (GUI.matrix) – dla układania okien na ekranie.</summary>
        public float Scale = 1f;
        /// <summary>Klatka, w której okno było ostatnio narysowane (czy jest teraz na ekranie).</summary>
        public int LastFrame = -100;

        /// <param name="defaultShow">Stan, gdy pliku nie ma; zapis „show” w pliku zawsze wygrywa.</param>
        public WindowPrefs(string title, string fileName, Rect defaultRect, bool defaultShow)
        {
            Title = title; file = fileName; Rect = defaultRect; this.defaultShow = defaultShow; show = defaultShow;
            All.Add(this);
        }

        private string FilePath { get { return Paths.InPluginData(file); } }

        public bool Show
        {
            get { Load(); return show; }
            set { Load(); show = value; Save(); }
        }

        /// <summary>1.71: okno zwinięte do paska okien u góry ekranu (przycisk „_” w rogu okna, przywrócenie z paska).</summary>
        public bool Minimized
        {
            get { Load(); return min; }
            set { Load(); if (min == value) return; min = value; Save(); }
        }

        /// <summary>Czy okno jest otwarte (włączone), niezależnie od zwinięcia.</summary>
        public bool Open { get { return IsOpen != null ? IsOpen() : Show; } }

        private static GUIStyle minStyle;
        /// <summary>1.71: przycisk „_” w prawym górnym rogu okna o szerokości w (współrzędne okna) – zwija okno do paska.</summary>
        public void MinButton(float w, float y = 3f)
        {
            if (minStyle == null)
            {
                minStyle = new GUIStyle(GUI.skin.button) { fontSize = 11, fontStyle = FontStyle.Bold, padding = new RectOffset(0, 0, 0, 2), alignment = TextAnchor.MiddleCenter };
            }
            if (GUI.Button(new Rect(w - 22f, y, 18f, 15f), new GUIContent("_", "Zwiń do paska okien"), minStyle)) Minimized = true;
        }

        /// <summary>Czy okno jest teraz na ekranie (narysowane w ostatnich klatkach).</summary>
        public bool OnScreen { get { return Time.frameCount - LastFrame <= 2; } }

        /// <summary>Wczytuje plik raz. Zwraca true tylko przy pierwszym wywołaniu (okno może wtedy odczytać własne klucze).</summary>
        public bool Load()
        {
            if (loaded) return false;
            loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return true;
                node = ConfigNode.Load(FilePath);
                if (node == null) return true;
                min = node.GetValue("min") == "True";
                string s = node.GetValue("show");
                show = defaultShow ? s != "False" : s == "True";
                float x, y;
                if (float.TryParse(node.GetValue("x"), NumberStyles.Float, Inv, out x) && float.TryParse(node.GetValue("y"), NumberStyles.Float, Inv, out y))
                { Rect.x = x; Rect.y = y; }
            }
            catch { }
            return true;
        }

        /// <summary>Własny klucz okna z pliku (po Load), null gdy brak.</summary>
        public string Get(string key) { return node != null ? node.GetValue(key) : null; }

        /// <summary>Własny klucz okna do zapisania przy następnym Save.</summary>
        public void Set(string key, string value)
        {
            for (int i = 0; i < extra.Count; i++)
                if (extra[i].Key == key) { extra[i] = new KeyValuePair<string, string>(key, value); return; }
            extra.Add(new KeyValuePair<string, string>(key, value));
        }

        public void Save()
        {
            dirty = false;
            try
            {
                ConfigNode n = new ConfigNode();
                n.AddValue("show", show ? "True" : "False");
                if (min) n.AddValue("min", "True");
                foreach (KeyValuePair<string, string> kv in extra) n.AddValue(kv.Key, kv.Value);
                n.AddValue("x", Rect.x.ToString(Inv)); n.AddValue("y", Rect.y.ToString(Inv));
                Directory.CreateDirectory(Paths.PluginData);
                n.Save(FilePath);
            }
            catch { }
        }

        /// <summary>Prostokąt okna o rozmiarze w × h, przesunięty tak, by dało się go chwycić (zostaje na ekranie).</summary>
        public Rect Place(float w, float h)
        {
            Rect.width = w; Rect.height = h;
            float sw = Screen.width / Scale, sh = Screen.height / Scale;
            Rect.x = Mathf.Clamp(Rect.x, -w + 80, sw - 80);
            Rect.y = Mathf.Clamp(Rect.y, 0, sh - 40);
            LastFrame = Time.frameCount;
            return Rect;
        }

        /// <summary>Dla GUILayout.Window (rozmiar liczy samo okno): zapamiętuje cały prostokąt i zapisuje położenie po przeciągnięciu.</summary>
        public Rect Track(Rect r)
        {
            Load();
            LastFrame = Time.frameCount;
            if (r.x != Rect.x || r.y != Rect.y) dirty = true;
            Rect = r;
            SaveIfReleased();
            return Rect;
        }

        /// <summary>Po GUI.Window: przyjmuje nowe położenie i zapisuje je po puszczeniu myszy.</summary>
        public void Moved(Rect r)
        {
            if (r.x != Rect.x || r.y != Rect.y) { Rect.x = r.x; Rect.y = r.y; dirty = true; }
            SaveIfReleased();
        }

        // Przesunięcie kończy się zwykle w zdarzeniu bez zmiany prostokąta (ostatni MouseDrag już go ustawił),
        // więc pamiętamy „przesunięte” i zapisujemy przy pierwszym MouseUp – nie przy każdym ruchu myszy.
        private void SaveIfReleased()
        {
            if (dirty && Event.current != null && Event.current.type == EventType.MouseUp) { dirty = false; Save(); }
        }
    }

    /// <summary>„Ułóż okna”: okna moda, które są teraz na ekranie, w kolumnach od prawej krawędzi, bez nachodzenia.</summary>
    public static class WindowLayout
    {
        private const float Margin = 8f, Top = 36f;

        public static int Arrange()
        {
            List<WindowPrefs> list = WindowPrefs.All.FindAll(p => p.OnScreen);
            // najwyższe najpierw – długie okna (telemetria) dostają własną kolumnę przy krawędzi
            list.Sort((a, b) => (b.Rect.height * b.Scale).CompareTo(a.Rect.height * a.Scale));
            float colRight = Screen.width - Margin, y = Top, colW = 0;
            foreach (WindowPrefs p in list)
            {
                float w = p.Rect.width * p.Scale, h = p.Rect.height * p.Scale;
                if (y > Top && y + h > Screen.height - Margin)
                {   // nowa kolumna na lewo od poprzedniej
                    colRight -= colW + Margin; y = Top; colW = 0;
                }
                p.Rect.x = (colRight - w) / p.Scale;
                p.Rect.y = y / p.Scale;
                y += h + Margin;
                colW = Math.Max(colW, w);
                p.Save();
            }
            return list.Count;
        }
    }
}
