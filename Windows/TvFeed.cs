using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Kamera telewizyjna do pulpitów (ТОРУ / ВСК / kamera chwytaka): kopie kamer lotu KSP
    /// (galaktyka, przestrzeń skalowana, kamery bliskie) renderowane do jednej tekstury z zadanego punktu.
    /// Rysuje tylko, gdy ktoś woła Render() – zamknięte okno nic nie kosztuje.
    /// </summary>
    public class TvFeed
    {
        private static readonly string[] Names = { "GalaxyCamera", "Camera ScaledSpace", "Camera 01", "Camera 00" };
        private readonly List<Camera> cams = new List<Camera>();
        private readonly List<int> kinds = new List<int>();   // 0 galaktyka, 1 skalowana, 2 bliska
        private readonly List<GameObject> objs = new List<GameObject>();
        public RenderTexture Texture { get; private set; }
        public bool Ok { get { return Texture != null && cams.Count > 0; } }
        public float Fov = 30f;
        public float Near = 0.05f;
        private readonly int w, h;
        private string error;
        private float lastRender = -1f;
        public string Error { get { return error; } }

        public TvFeed(int width, int height) { w = width; h = height; }

        private void Init()
        {
            if (Ok || error != null) return;
            try
            {
                Texture = new RenderTexture(w, h, 24);
                Texture.Create();
                foreach (string n in Names)
                {
                    Camera src = null;
                    foreach (Camera c in Camera.allCameras) if (c.name == n) { src = c; break; }
                    if (src == null) continue;
                    GameObject go = new GameObject("RSSB_TV_" + n);
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    Camera cam = go.AddComponent<Camera>();
                    cam.CopyFrom(src);
                    cam.enabled = false;
                    cam.targetTexture = Texture;
                    int k = n.StartsWith("Galaxy") ? 0 : n.Contains("Scaled") ? 1 : 2;
                    if (k == 2 && n == "Camera 00") cam.nearClipPlane = Near;
                    cams.Add(cam); kinds.Add(k); objs.Add(go);
                }
                if (cams.Count == 0) error = "brak kamer lotu";
            }
            catch (Exception e) { error = e.Message; Debug.LogException(e); }
        }

        /// <summary>Renderuje widok z pozycji pos (świat), patrząc wzdłuż fwd, z górą up.</summary>
        public void Render(Vector3 pos, Vector3 fwd, Vector3 up)
        {
            Init();
            if (!Ok) return;
            // telewizor jak prawdziwy: ~25 klatek/s (tv.fps) – kopie kamer lotu kosztują tyle co drugi widok gry
            double fps = Tun.D("tv.fps");
            if (fps > 0 && Time.unscaledTime - lastRender < 1.0 / fps - 0.002) return;
            lastRender = Time.unscaledTime;
            try
            {
                Quaternion rot = Quaternion.LookRotation(fwd, up);
                RenderTexture.active = Texture;
                GL.Clear(true, true, Color.black);
                RenderTexture.active = null;
                for (int i = 0; i < cams.Count; i++)
                {
                    Camera c = cams[i];
                    if (c == null) continue;
                    c.fieldOfView = Fov;
                    c.transform.rotation = rot;
                    if (kinds[i] == 1) c.transform.position = ScaledSpace.LocalToScaledSpace(pos);
                    else if (kinds[i] == 2) c.transform.position = pos;
                    c.Render();
                }
            }
            catch (Exception e) { error = e.Message; Debug.LogException(e); Dispose(); }
        }

        public void Dispose()
        {
            foreach (GameObject go in objs) if (go != null) UnityEngine.Object.Destroy(go);
            objs.Clear(); cams.Clear(); kinds.Clear();
            if (Texture != null) { Texture.Release(); UnityEngine.Object.Destroy(Texture); Texture = null; }
        }
    }

    /// <summary>Ekran telewizyjny pulpitów (КУРС, ПУМ): kineskop, celownik peryskopu ВСК i rzutowanie kierunków.</summary>
    public static class TvScreen
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly float[] RingsWide = { 5f, 10f, 20f }, RingsMid = { 2f, 5f }, RingsNarrow = { 0.5f, 1f, 2f };
        public static readonly Color Dark = new Color(0.027f, 0.063f, 0.035f);

        /// <summary>Kineskop: ramka, ciemne tło, obraz z kamery (lekko zielony, jak monochromatyczny TV).</summary>
        public static void Tube(Rect r, TvFeed tv, bool on)
        {
            Ap28Skin.TvBezel(r);
            Image(r, tv, on);
        }

        /// <summary>Obraz z kamery albo ciemny ekran, bez ramki (ramka jest w grafice pulpitu).</summary>
        public static void Image(Rect r, TvFeed tv, bool on)
        {
            if (on && tv != null && tv.Ok)
            {
                Color oc = GUI.color;
                GUI.color = new Color(0.80f, 0.93f, 0.82f, 1f);
                GUI.DrawTexture(r, tv.Texture, ScaleMode.StretchToFill, false);
                GUI.color = oc;
            }
            else Draw.Fill(r, Dark);
        }

        /// <summary>Celownik peryskopu ВСК: krzyż z podziałką i kręgi co 2°/5°/10° (dla bieżącego pola widzenia).</summary>
        public static void Reticle(Rect r, float fov, Color c, GUIStyle lbl)
        {
            Vector2 ctr = r.center;
            float k = (r.height / 2) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            Draw.Line(new Vector2(r.xMin + 8, ctr.y), new Vector2(ctr.x - 10, ctr.y), c, 1.2f);
            Draw.Line(new Vector2(ctr.x + 10, ctr.y), new Vector2(r.xMax - 8, ctr.y), c, 1.2f);
            Draw.Line(new Vector2(ctr.x, r.yMin + 8), new Vector2(ctr.x, ctr.y - 10), c, 1.2f);
            Draw.Line(new Vector2(ctr.x, ctr.y + 10), new Vector2(ctr.x, r.yMax - 8), c, 1.2f);
            float[] rings = fov > 30 ? RingsWide : fov > 10 ? RingsMid : RingsNarrow;
            Color ringCol = new Color(c.r, c.g, c.b, 0.55f), textCol = new Color(c.r, c.g, c.b, 0.8f);
            foreach (float a in rings)
            {
                float rr = k * Mathf.Tan(a * Mathf.Deg2Rad);
                if (rr > r.height / 2 - 4) continue;
                Draw.Circle(ctr, rr, ringCol, 1f, 48);
                lbl.normal.textColor = textCol;
                GUI.Label(new Rect(ctr.x + rr * 0.72f + 2, ctr.y - rr * 0.72f - 14, 40, 12), a.ToString("0.#", Inv) + "°", lbl);
            }
            // podziałka na krzyżu co 5° (szerokie pole), 1° albo 0,5°
            float step = fov > 30 ? 5f : fov > 10 ? 1f : 0.5f;
            for (float a = step; a < fov / 2; a += step)
            {
                float d = k * Mathf.Tan(a * Mathf.Deg2Rad);
                if (d > r.width / 2 - 8) break;
                for (int s = -1; s <= 1; s += 2)
                {
                    Draw.Line(new Vector2(ctr.x + s * d, ctr.y - 3), new Vector2(ctr.x + s * d, ctr.y + 3), c, 1f);
                    if (d < r.height / 2 - 8) Draw.Line(new Vector2(ctr.x - 3, ctr.y + s * d), new Vector2(ctr.x + 3, ctr.y + s * d), c, 1f);
                }
            }
        }

        /// <summary>Rzutuje kierunek (kąty od osi, °) na ekran o polu widzenia fov (pionowym).</summary>
        public static Vector2 Project(Rect r, float fov, double azDeg, double elDeg)
        {
            float k = (r.height / 2) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            return new Vector2(r.center.x + k * Mathf.Tan((float)azDeg * Mathf.Deg2Rad), r.center.y - k * Mathf.Tan((float)elDeg * Mathf.Deg2Rad));
        }
    }
}
