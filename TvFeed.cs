using System;
using System.Collections.Generic;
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
}
