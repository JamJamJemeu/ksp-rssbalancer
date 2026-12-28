using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.74: reflektory wyrzutni Bajkonuru (Katniss Baikonur, Kerbal Konstructs) świecą naprawdę – na masztach light_mast_* modele
    /// mają banki lamp light_N_t / light_N_b (Site 110, 250) albo light_NN (Site 200), z osią +Z skierowaną na rakietę (sprawdzone na
    /// plikach .mu: tools/mu_drzewo.py). KK sam zapala tylko ich świecenie (animacja „LightAnim”, AnimateOnSunRise), ale nie oświetla
    /// otoczenia. Tu: przy każdym banku lamp reflektor Unity (spot) wzdłuż jego +Z, włączany po zachodzie Słońca nad miejscem
    /// (płynnie między sunOn a sunOff stopni nad horyzontem). Ustawienia w PluginData/Reflektory.cfg (bez restartu: wczytywane co 10 s).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class PadFloodlights : MonoBehaviour
    {
        class Lamp { public Light light; public Transform at; }
        readonly List<Lamp> lamps = new List<Lamp>();
        readonly HashSet<int> done = new HashSet<int>();
        float nextScan, nextCfg;

        // ustawienia (Reflektory.cfg)
        bool enabledCfg = true, shadows = false;
        string mode = "auto";   // 1.77: auto = nocą, on = zawsze (także w dzień), off = wyłączone
        float intensity = 1.5f, range = 300f, angle = 70f, sunOn = 4f, sunOff = -2f;
        Color color = new Color(1f, 0.94f, 0.82f);
        string clip = "LightAnim";
        System.Text.RegularExpressions.Regex lampRx = new System.Text.RegularExpressions.Regex(@"^light_(\d+_[tb]|\d\d)$");
        DateTime cfgTime;

        static PadFloodlights inst;
        void Awake() { inst = this; }

        /// <summary>1.76: suwaki jasności i zasięgu (zakładka Ustawienia RSSBalancera i okienko F8 w Centrum Kosmicznym). Zapis do Reflektory.cfg.</summary>
        public static void DrawControls()
        {
            PadFloodlights f = inst;
            GUILayout.Label("Reflektory wyrzutni (zapis do PluginData/Reflektory.cfg):");
            if (f == null) { GUILayout.Label("  (działają w locie i w Centrum Kosmicznym)"); return; }
            bool ch = false;
            GUILayout.BeginHorizontal();
            // 1.77: tryb – samo nocą, zawsze (też w dzień) albo wyłączone
            string[] mk = { "auto", "on", "off" }, ml = { "Nocą (auto)", "Zawsze (też w dzień)", "Wyłączone" };
            string cur = !f.enabledCfg ? "off" : f.mode;
            for (int i = 0; i < 3; i++)
            {
                bool sel = cur == mk[i];
                if (GUILayout.Toggle(sel, ml[i], GUI.skin.button, GUILayout.Width(i == 1 ? 150f : 100f)) && !sel)
                { f.mode = mk[i]; f.enabledCfg = mk[i] != "off"; ch = true; }
            }
            GUILayout.Label("  reflektorów: " + f.lamps.Count);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Jasność: " + f.intensity.ToString("F2"), GUILayout.Width(110f));
            float v = GUILayout.HorizontalSlider(f.intensity, 0f, 8f, GUILayout.Width(200f));
            v = Mathf.Round(v * 20f) / 20f;
            if (Math.Abs(v - f.intensity) > 0.001f) { f.intensity = v; ch = true; }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Zasięg: " + f.range.ToString("F0") + " m", GUILayout.Width(110f));
            float r = Mathf.Round(GUILayout.HorizontalSlider(f.range, 50f, 800f, GUILayout.Width(200f)) / 10f) * 10f;
            if (Math.Abs(r - f.range) > 0.5f) { f.range = r; ch = true; }
            GUILayout.EndHorizontal();
            if (ch) { f.dirty = true; f.saveAt = Time.realtimeSinceStartup + 1.5f; }
        }

        bool dirty; float saveAt;
        /// <summary>Zapisuje enabled / intensity / range w Reflektory.cfg – podmienia same wartości, komentarze zostają.</summary>
        void SaveCfg()
        {
            dirty = false;
            try
            {
                string f = Paths.InPluginData("Reflektory.cfg");
                if (!File.Exists(f)) return;
                string s = File.ReadAllText(f);
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                s = SetVal(s, "enabled", enabledCfg ? "true" : "false");
                s = SetVal(s, "mode", mode);
                s = SetVal(s, "intensity", intensity.ToString("0.##", inv));
                s = SetVal(s, "range", range.ToString("0", inv));
                File.WriteAllText(f, s);
                cfgTime = File.GetLastWriteTimeUtc(f);
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] Reflektory.cfg (zapis): " + e.Message); }
        }
        static string SetVal(string s, string key, string val)
        {
            var rx = new System.Text.RegularExpressions.Regex(@"(?m)^(\s*" + key + @"\s*=\s*)[^/\r\n]*?(\s*(//.*)?)$");
            return rx.IsMatch(s) ? rx.Replace(s, m => m.Groups[1].Value + val + (m.Groups[2].Value.Length > 0 ? "          " + m.Groups[2].Value.TrimStart() : ""), 1) : s;
        }

        bool Scene { get { return HighLogic.LoadedScene == GameScenes.FLIGHT || HighLogic.LoadedScene == GameScenes.SPACECENTER; } }

        void Update()
        {
            if (!Scene) return;
            float now = Time.realtimeSinceStartup;
            if (dirty && now > saveAt) SaveCfg();
            if (now > nextCfg && !dirty) { nextCfg = now + 10f; LoadCfg(); }
            if (now > nextScan) { nextScan = now + 5f; Scan(); }
            UpdateLights();
        }

        void LoadCfg()
        {
            try
            {
                string f = Paths.InPluginData("Reflektory.cfg");
                if (!File.Exists(f)) return;
                DateTime t = File.GetLastWriteTimeUtc(f);
                if (t == cfgTime) return;
                cfgTime = t;
                ConfigNode root = ConfigNode.Load(f);
                ConfigNode n = root != null ? (root.GetNode("REFLEKTORY") ?? root) : null;
                if (n == null) return;
                enabledCfg = Val(n, "enabled", "true").ToLowerInvariant() != "false";
                mode = Val(n, "mode", "auto").ToLowerInvariant();
                if (mode != "on" && mode != "off") mode = "auto";
                if (mode == "off") enabledCfg = false;
                shadows = Val(n, "shadows", "false").ToLowerInvariant() == "true";
                intensity = F(n, "intensity", intensity); range = F(n, "range", range); angle = F(n, "spotAngle", angle);
                sunOn = F(n, "sunOn", sunOn); sunOff = F(n, "sunOff", sunOff);
                clip = Val(n, "animation", clip);
                string rx = n.GetValue("lamps");
                if (!string.IsNullOrEmpty(rx)) lampRx = new System.Text.RegularExpressions.Regex(rx.Trim());
                string c = n.GetValue("color");
                if (!string.IsNullOrEmpty(c))
                {
                    string[] w = c.Split(',');
                    if (w.Length >= 3) color = new Color(Fl(w[0], 1), Fl(w[1], 1), Fl(w[2], 1));
                }
                foreach (Lamp l in lamps) if (l.light != null) Setup(l.light);
                Debug.Log("[RSSBalancer] Reflektory: ustawienia wczytane (moc " + intensity + ", zasięg " + range + " m, kąt " + angle + "°, cienie " + shadows + ")");
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] Reflektory.cfg: " + e.Message); }
        }

        static string Val(ConfigNode n, string k, string d) { string v = n.GetValue(k); return v == null ? d : v.Split(new[] { "//" }, StringSplitOptions.None)[0].Trim(); }
        static float F(ConfigNode n, string k, float d) { return Fl(Val(n, k, null), d); }
        static float Fl(string s, float d)
        {
            float v;
            return s != null && float.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : d;
        }

        void Setup(Light L)
        {
            L.type = LightType.Spot;
            L.color = color;
            L.range = range;
            L.spotAngle = angle;
            L.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            L.renderMode = LightRenderMode.ForcePixel;     // wierzchołkowe oświetlenie przy wielu lampach wygląda źle
        }

        /// <summary>Szuka obiektów Kerbal Konstructs z animacją świateł i dokłada reflektory do ich banków lamp.</summary>
        void Scan()
        {
            lamps.RemoveAll(l => l.light == null || l.at == null);
            if (!enabledCfg && mode != "on") return;
            int added = 0;
            foreach (Animation a in FindObjectsOfType<Animation>())
            {
                if (a == null || a.GetClip(clip) == null) continue;
                Transform root = a.transform.root != null ? a.transform.root : a.transform;
                int id = root.GetInstanceID();
                if (done.Contains(id) && lamps.Exists(l => l.at != null && l.at.root == root)) continue;
                done.Add(id);
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!lampRx.IsMatch(t.name)) continue;
                    if (lamps.Exists(l => l.at == t)) continue;
                    GameObject go = new GameObject("RSSB_reflektor_" + t.name);
                    go.transform.SetParent(t, false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;   // +Z banku lamp = kierunek świecenia (na rakietę)
                    go.layer = t.gameObject.layer;
                    Light L = go.AddComponent<Light>();
                    Setup(L);
                    L.intensity = 0f;
                    lamps.Add(new Lamp { light = L, at = t });
                    added++;
                }
            }
            if (added > 0) Debug.Log("[RSSBalancer] Reflektory: dodano " + added + " (razem " + lamps.Count + ")");
        }

        void UpdateLights()
        {
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            foreach (Lamp l in lamps)
            {
                if (l.light == null || l.at == null) continue;
                if (!enabledCfg || sun == null) { l.light.enabled = false; continue; }
                Vector3d p = l.at.position;
                CelestialBody b = FlightGlobals.getMainBody(p) ?? FlightGlobals.GetHomeBody();
                Vector3d up = (p - b.position).normalized;
                double elev = 90.0 - Vector3d.Angle(up, (sun.position - p).normalized);
                float k = mode == "on" ? 1f : Mathf.Clamp01((float)((sunOn - elev) / Math.Max(0.1, sunOn - sunOff)));
                l.light.enabled = k > 0.01f;
                l.light.intensity = intensity * k;
                l.light.range = range;
            }
        }

        void OnDestroy()
        {
            foreach (Lamp l in lamps) if (l.light != null) Destroy(l.light.gameObject);
            lamps.Clear(); done.Clear();
        }
    }
}
