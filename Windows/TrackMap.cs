using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using static RSSBalancer.Draw;

namespace RSSBalancer
{
    /// <summary>
    /// „КАРТА ЦУП” – mapa trasy lotu w stylu ściany Centrum Kierowania Lotem (ЦУП, Kaliningrad pod Moskwą):
    /// ciemna mapa świata (lądy z mapy biomów ciała – bez zewnętrznych obrazków), siatka co 30°, dzień i noc,
    /// trasa celu na 3 okrążenia (cel teraz – romb), nasz statek, wyrzutnia, a na wyrzutni także okno startowe:
    /// trasa celu w chwili startu, łuk wynoszenia do punktu wstawienia i miejsce celu w chwili wstawienia (faza).
    /// Na Ziemi – radzieckie naziemne punkty kontrolne (НИП) z zasięgiem widoczności celu.
    /// Okno startowe to ten sam rachunek co program „Spotkanie na orbicie”; przycisk „УСКОР. К ОКНУ” – sam warp
    /// (do rdv.windowLeadMin minut przed oknem), bez programu.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class TrackMap : MonoBehaviour
    {
        private const int WindowId = 0x52535358;
        private const float W = 940f, H = 664f;   // 1.60.1: +24 px na uchwyt skalowania pod przyciskami
        private const int TexW = 720, TexH = 360, NightW = 180, NightH = 90;
        private static readonly WindowPrefs P = new WindowPrefs("Mapa ЦУП", "trackmap.cfg", new Rect(120, 60, W, H), false);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static float lonC = 60f;          // środek mapy (Bajkonur i ZSRR na środku – jak na ścianie ЦУП)
        // 1.60.1: skala okna (uchwyt w prawym dolnym rogu, jak w telemetrii); zapisywana w trackmap.cfg
        private const float MinScale = 0.5f, MaxScale = 2.0f;
        private static float scale = 1f;
        private bool resizing;

        public static bool Show { get { Load(); return P.Show; } set { Load(); P.Show = value; } }

        private static void Load()
        {
            if (!P.Load()) return;
            float c; if (float.TryParse(P.Get("center") ?? "", NumberStyles.Float, Inv, out c)) lonC = Mathf.Clamp(c, -180, 180);
            P.Set("center", lonC.ToString("F0", Inv));
            float k; if (float.TryParse(P.Get("scale") ?? "", NumberStyles.Float, Inv, out k)) scale = Mathf.Clamp(k, MinScale, MaxScale);
            P.Set("scale", scale.ToString("F3", Inv));
            P.Scale = scale;
        }

        // ---- tekstury
        private Texture2D land, night;
        private CelestialBody landBody;
        private int landRow = -1;          // wiersz w budowie; -1 = gotowe / nie zaczęte
        private Color32[] landPx;
        private bool[] water;
        private bool hasBiomes;
        private float nightT;

        // ---- dane
        private Vessel tgt;
        private int tgtIdx;
        private List<Vessel> cands = new List<Vessel>();
        private float candsT;
        private WindowPlan plan;
        private string planMsg = "";
        private float trackT;
        private readonly List<Vector2> tgtTrack = new List<Vector2>(), tgtPast = new List<Vector2>(), myTrack = new List<Vector2>(), winTrack = new List<Vector2>();
        private Vector2 tgtNow, myNow, tgtAtIns;
        private bool tgtNowOk, myNowOk, tgtAtInsOk;
        private string warpMsg = "";

        private GUIStyle sWin, sPlate, sPlateR, sCap, sDrum, sUnit, sAmber, sMap, sMapR, sMapC, sBtn, sLamp;
        private bool styled;

        // Radzieckie naziemne punkty kontrolne (КИК, lata 80.) – w przybliżeniu
        private static readonly string[] NipName = { "НИП-1 ТЮРА-ТАМ", "НИП-2 САРЫ-ШАГАН", "НИП-3 КОЛПАШЕВО", "НИП-4 ЕНИСЕЙСК", "НИП-6 ЕЛИЗОВО", "НИП-7 УЛАН-УДЭ",
                                                     "НИП-10 СИМФЕРОПОЛЬ", "НИП-14 ЩЁЛКОВО", "НИП-15 УССУРИЙСК", "НИП-16 ЕВПАТОРИЯ" };
        private static readonly double[] NipLat = { 45.92, 46.02, 58.31, 58.45, 53.19, 51.83, 44.95, 55.92, 43.80, 45.19 };
        private static readonly double[] NipLon = { 63.34, 73.65, 82.90, 92.17, 158.38, 107.60, 34.10, 38.00, 131.95, 33.37 };

        // ================================================================== Unity

        private void Update()
        {
            Load();
            Resize();
            Vessel v = FlightGlobals.ActiveVessel;
            if (!P.Show || v == null) return;
            CelestialBody b = v.mainBody;
            if (landBody != b) StartLand(b);
            if (landRow >= 0) BuildLandRows(24);
            if (Time.realtimeSinceStartup > nightT) { nightT = Time.realtimeSinceStartup + 2f; BuildNight(b); }
            if (Time.realtimeSinceStartup > candsT) { candsT = Time.realtimeSinceStartup + 5f; RefreshTarget(v); }
            if (Time.realtimeSinceStartup > trackT) { trackT = Time.realtimeSinceStartup + 1f; Tracks(v); }
        }

        private void OnDestroy()
        {
            if (land != null) Destroy(land);
            if (night != null) Destroy(night);
        }

        private void OnGUI()
        {
            Load();
            if (!P.Show || FlightGlobals.ActiveVessel == null) return;
            if (P.Minimized) return;                     // 1.71: zwinięte do paska (WindowTray)
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            TelemetryWindow.EnsureSkin();
            if (!styled) MakeStyles();
            P.Scale = scale;
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            P.Moved(GUI.Window(WindowId, P.Place(W, H), DrawWindow, "", sWin));   // Place: okno nie ucieka za ekran
            GUI.matrix = old;
        }

        /// <summary>Przeciąganie uchwytu w prawym dolnym rogu zmienia skalę okna (lewy górny róg zostaje w miejscu) – jak w telemetrii.</summary>
        private void Resize()
        {
            if (!resizing) return;
            if (!Input.GetMouseButton(0))
            {
                resizing = false;
                P.Set("scale", scale.ToString("F3", Inv));
                P.Save();
                return;
            }
            float left = P.Rect.x * scale, top = P.Rect.y * scale;
            float mx = Input.mousePosition.x, my = Screen.height - Input.mousePosition.y;
            float ns = Mathf.Clamp(Math.Max((mx - left) / W, (my - top) / H), MinScale, MaxScale);
            scale = ns; P.Scale = ns;
            P.Rect.x = left / ns;
            P.Rect.y = top / ns;
        }

        private void MakeStyles()
        {
            styled = true;
            sWin = new GUIStyle();
            sPlate = SovietSkin.Style(13, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sPlateR = SovietSkin.Style(11, SovietSkin.Brass, TextAnchor.MiddleRight);
            sCap = SovietSkin.Style(10, SovietSkin.Paint, TextAnchor.MiddleCenter);
            sDrum = SovietSkin.Style(17, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sUnit = SovietSkin.Style(11, SovietSkin.Brass, TextAnchor.MiddleLeft);
            sAmber = SovietSkin.Style(11, SovietSkin.AmberText, TextAnchor.MiddleLeft);
            sMap = SovietSkin.Style(10, new Color(0.75f, 0.92f, 1f), TextAnchor.MiddleLeft);
            sMapR = SovietSkin.Style(10, new Color(0.75f, 0.92f, 1f), TextAnchor.MiddleRight);
            sMapC = SovietSkin.Style(10, new Color(0.75f, 0.92f, 1f), TextAnchor.MiddleCenter);
            sLamp = SovietSkin.Style(10, SovietSkin.Paint, TextAnchor.MiddleLeft);
            sBtn = SovietSkin.Style(10, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sBtn.normal.background = SovietSkin.Button; sBtn.hover.background = SovietSkin.Button;
            sBtn.active.background = SovietSkin.ButtonOn; sBtn.border = new RectOffset(3, 3, 3, 3);
        }

        // ================================================================== mapa lądów

        private static bool IsWater(string biome)
        {
            if (string.IsNullOrEmpty(biome)) return false;
            string s = biome.ToLowerInvariant();
            return s.Contains("ocean") || s.Contains("water") || s.Contains("sea") || s.Contains("lake");
        }

        private void StartLand(CelestialBody b)
        {
            landBody = b;
            hasBiomes = b.BiomeMap != null;
            landPx = new Color32[TexW * TexH];
            water = new bool[TexW * TexH];
            landRow = 0;
            if (land == null) land = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>Kilka wierszy na klatkę (720 × 360 próbek mapy biomów razem ok. pół sekundy – bez zacięcia gry).</summary>
        private void BuildLandRows(int rows)
        {
            CelestialBody b = landBody;
            var cache = new Dictionary<string, bool>();
            for (int k = 0; k < rows && landRow < TexH; k++, landRow++)
            {
                int y = landRow;                                   // y = 0 – dół tekstury (południe)
                double lat = -90 + (y + 0.5) * 180.0 / TexH;
                for (int x = 0; x < TexW; x++)
                {
                    double lon = -180 + (x + 0.5) * 360.0 / TexW;
                    bool w;
                    if (hasBiomes)
                    {
                        string bn = null;
                        try { bn = ScienceUtil.GetExperimentBiome(b, lat, lon); } catch { }
                        if (bn == null) bn = "";
                        if (!cache.TryGetValue(bn, out w)) { w = IsWater(bn); cache[bn] = w; }
                    }
                    else w = b.ocean && b.TerrainAltitude(lat, lon, true) < 0;
                    water[y * TexW + x] = w;
                }
            }
            if (landRow < TexH) return;
            // kolory: ocean granatowy, ląd stalowo-zielony, linia brzegowa jasna (jak podświetlany planszet)
            Color32 sea = new Color32(8, 22, 44, 255), sea2 = new Color32(11, 30, 58, 255), gnd = new Color32(30, 58, 62, 255), coast = new Color32(120, 200, 210, 255);
            bool anyWater = false;
            for (int i = 0; i < water.Length; i++) if (water[i]) { anyWater = true; break; }
            for (int y = 0; y < TexH; y++)
                for (int x = 0; x < TexW; x++)
                {
                    int i = y * TexW + x;
                    bool w = water[i];
                    if (!anyWater) { landPx[i] = gnd; continue; }
                    bool edge = false;
                    if (!w)
                    {
                        int xl = (x + TexW - 1) % TexW, xr = (x + 1) % TexW;
                        edge = water[y * TexW + xl] || water[y * TexW + xr] || (y > 0 && water[i - TexW]) || (y < TexH - 1 && water[i + TexW]);
                    }
                    landPx[i] = edge ? coast : w ? (((x / 3 + y / 3) & 1) == 0 ? sea : sea2) : gnd;
                }
            land.SetPixels32(landPx);
            land.Apply(false);
            landRow = -1;
            landPx = null;
        }

        /// <summary>Noc: punkt podsłoneczny i półprzezroczysta czerń tam, gdzie Słońce jest pod horyzontem.</summary>
        private void BuildNight(CelestialBody b)
        {
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            if (sun == null || sun == b) return;
            if (night == null) night = new Texture2D(NightW, NightH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            Vector3d d = (sun.position - b.position).normalized;
            Vector3d sp = b.position + d * b.Radius;
            double sLat = b.GetLatitude(sp) * Math.PI / 180, sLon = b.GetLongitude(sp) * Math.PI / 180;
            var px = new Color32[NightW * NightH];
            for (int y = 0; y < NightH; y++)
            {
                double lat = (-90 + (y + 0.5) * 180.0 / NightH) * Math.PI / 180;
                for (int x = 0; x < NightW; x++)
                {
                    double lon = (-180 + (x + 0.5) * 360.0 / NightW) * Math.PI / 180;
                    double c = Math.Sin(lat) * Math.Sin(sLat) + Math.Cos(lat) * Math.Cos(sLat) * Math.Cos(lon - sLon);
                    float a = Mathf.Clamp01((float)(-c + 0.06) / 0.12f) * 0.55f;   // półcień ok. ±3,5°
                    px[y * NightW + x] = new Color32(0, 0, 6, (byte)(a * 255));
                }
            }
            night.SetPixels32(px);
            night.Apply(false);
        }

        // ================================================================== cel, okno, trasy

        private void RefreshTarget(Vessel v)
        {
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (run == null) return;
            cands = run.WindowCandidates();
            // cel: wybrany w KSP → cel programu → wybrany strzałkami z listy
            Vessel want = null;
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            Vessel tv = t != null ? t.GetVessel() : null;
            if (tv != null && tv != v && tv.mainBody == v.mainBody && tv.situation == Vessel.Situations.ORBITING) want = tv;
            else if (run.RdvPlan != null && run.RdvPlan.target != null) want = run.RdvPlan.target;
            else if (cands.Count > 0) { tgtIdx = Mathf.Clamp(tgtIdx, 0, cands.Count - 1); want = cands[tgtIdx]; }
            if (want != tgt) { tgt = want; plan = null; planMsg = ""; trackT = 0; }
            if (run.RdvPlan != null && run.RdvPlan.target == tgt) plan = run.RdvPlan;
            else if (plan == null && planMsg.Length == 0 && tgt != null && OnPad(v)) ComputeWindow();   // raz na cel – sam liczy okno
            // okno przeterminowane (start minął) – policz następne
            if (plan != null && plan != run.RdvPlan && plan.L < Planetarium.GetUniversalTime() - 60) { plan = null; ComputeWindow(); }
        }

        private bool OnPad(Vessel v) { return v.situation == Vessel.Situations.PRELAUNCH || v.situation == Vessel.Situations.LANDED; }

        private void ComputeWindow()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (v == null || run == null || tgt == null) { planMsg = "НЕТ ЦЕЛИ"; return; }
            if (!OnPad(v)) { planMsg = "ОКНО – ТОЛЬКО НА СТАРТЕ"; return; }
            WindowPlan p;
            plan = run.PreviewWindow(tgt, out p) ? p : null;
            planMsg = plan == null ? "ОКНА НЕТ (" + Tun.I("rdv.windowDays") + " СУТ)" : "";
            trackT = 0;
        }

        /// <summary>Szer./dł. geograficzna punktu orbity w chwili ut (z obrotem ciała – jak w rachunku okna startowego).</summary>
        private static Vector2 LatLon(Orbit o, CelestialBody b, double now, double ut)
        {
            Vector3d pos = b.position + o.getRelativePositionAtUT(ut).xzy;
            double lat = b.GetLatitude(pos), lon = b.GetLongitude(pos);
            if (b.rotates && b.rotationPeriod > 0) lon -= (ut - now) * 360.0 / b.rotationPeriod;
            return new Vector2((float)lat, (float)Wrap180(lon));
        }

        private static double Wrap180(double x) { x = (x + 180) % 360; if (x < 0) x += 360; return x - 180; }

        private void Tracks(Vessel v)
        {
            tgtTrack.Clear(); tgtPast.Clear(); myTrack.Clear(); winTrack.Clear();
            tgtNowOk = myNowOk = tgtAtInsOk = false;
            CelestialBody b = v.mainBody;
            double now = Planetarium.GetUniversalTime();
            if (tgt != null && tgt.orbit != null && tgt.mainBody == b)
            {
                Orbit o = tgt.orbit; double T = o.period, st = Math.Max(20, T / 240);
                for (double ut = now - 0.35 * T; ut <= now; ut += st) tgtPast.Add(LatLon(o, b, now, ut));
                for (double ut = now; ut <= now + 3 * T; ut += st) tgtTrack.Add(LatLon(o, b, now, ut));
                tgtNow = LatLon(o, b, now, now); tgtNowOk = true;
                if (plan != null && plan.L > now - 600)
                {
                    // trasa celu wokół chwili startu: od 10 min przed startem do pełnego okrążenia po wstawieniu
                    for (double ut = plan.L - 600; ut <= plan.L + plan.ascT + T; ut += st) winTrack.Add(LatLon(o, b, now, ut));
                    tgtAtIns = LatLon(o, b, now, plan.L + plan.ascT); tgtAtInsOk = true;
                }
            }
            if (!OnPad(v) && v.orbit != null && v.orbit.eccentricity < 1 && (v.situation == Vessel.Situations.ORBITING || v.situation == Vessel.Situations.SUB_ORBITAL || v.situation == Vessel.Situations.FLYING))
            {
                Orbit o = v.orbit; double T = o.eccentricity < 1 ? o.period : 3600, st = Math.Max(20, T / 240);
                for (double ut = now; ut <= now + 1.5 * T; ut += st) myTrack.Add(LatLon(o, b, now, ut));
            }
            myNow = new Vector2((float)v.latitude, (float)Wrap180(v.longitude)); myNowOk = true;
        }

        // ================================================================== rysowanie

        private Rect M;   // prostokąt mapy

        private Vector2 Map(double lat, double lon)
        {
            double x = Wrap180(lon - lonC);
            return new Vector2(M.x + (float)((x + 180) / 360 * M.width), M.y + (float)((90 - lat) / 180 * M.height));
        }

        /// <summary>Linia trasy z przecięciem krawędzi mapy (skok o 360° długości – nowy odcinek).</summary>
        private void Track(List<Vector2> pts, Color c, float w, bool dashed = false)
        {
            for (int i = 1; i < pts.Count; i++)
            {
                double l0 = Wrap180(pts[i - 1].y - lonC), l1 = Wrap180(pts[i].y - lonC);
                if (Math.Abs(l1 - l0) > 180) continue;
                Vector2 a = Map(pts[i - 1].x, pts[i - 1].y), bb = Map(pts[i].x, pts[i].y);
                if (dashed) { if ((i / 3) % 2 == 0) Line(a, bb, c, w); }
                else Line(a, bb, c, w);
            }
        }

        private void Diamond(Vector2 p, float r, Color c, float w = 2f)
        {
            Line(p + new Vector2(0, -r), p + new Vector2(r, 0), c, w); Line(p + new Vector2(r, 0), p + new Vector2(0, r), c, w);
            Line(p + new Vector2(0, r), p + new Vector2(-r, 0), c, w); Line(p + new Vector2(-r, 0), p + new Vector2(0, -r), c, w);
        }

        private void Label(Vector2 p, string s, Color c, float dx = 8, float dy = -8, GUIStyle st = null)
        {
            st = st ?? sMap;
            Color o = st.normal.textColor; st.normal.textColor = new Color(0, 0, 0, 0.8f);
            float tw = st.CalcSize(new GUIContent(s)).x + 2;
            Rect r = new Rect(p.x + dx, p.y + dy - 7, tw, 14);
            if (r.xMax > M.xMax - 2) r.x = p.x - dx - tw;          // przy prawej krawędzi mapy – napis po lewej stronie znaku
            if (r.x < M.x + 2) r.x = M.x + 2;
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), s, st);
            st.normal.textColor = c; GUI.Label(r, s, st); st.normal.textColor = o;
        }

        /// <summary>Krąg widoczności z punktu (lat, lon) dla wysokości h [m] i kąta elewacji 5°.</summary>
        private void Visibility(double lat, double lon, double R, double h, Color c)
        {
            double eps = 5 * Math.PI / 180;
            double lam = Math.Acos(R * Math.Cos(eps) / (R + h)) - eps;           // promień kątowy zasięgu
            double la = lat * Math.PI / 180, lo = lon * Math.PI / 180;
            Vector2 prev = Vector2.zero; double prevLon = 0; bool has = false;
            for (int i = 0; i <= 72; i++)
            {
                double az = i * 5 * Math.PI / 180;
                double la2 = Math.Asin(Math.Sin(la) * Math.Cos(lam) + Math.Cos(la) * Math.Sin(lam) * Math.Cos(az));
                double lo2 = lo + Math.Atan2(Math.Sin(az) * Math.Sin(lam) * Math.Cos(la), Math.Cos(lam) - Math.Sin(la) * Math.Sin(la2));
                double dlat = la2 * 180 / Math.PI, dlon = Wrap180(lo2 * 180 / Math.PI);
                Vector2 p = Map(dlat, dlon);
                double xl = Wrap180(dlon - lonC);
                if (has && Math.Abs(xl - prevLon) < 180 && i % 2 == 0) Line(prev, p, c, 1f);
                prev = p; prevLon = xl; has = true;
            }
        }

        private void DrawWindow(int id)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            CelestialBody b = v.mainBody;
            double now = Planetarium.GetUniversalTime();
            bool blink = (Time.realtimeSinceStartup % 1f) < 0.5f;

            // ---- blacha, tabliczka
            GUI.DrawTexture(new Rect(0, 0, W, H), SovietSkin.Metal);
            Screw(6, 6); Screw(W - 18, 6); Screw(6, H - 18); Screw(W - 18, H - 18);
            Rect plate = new Rect(22, 10, W - 90, 26);
            GUI.DrawTexture(plate, SovietSkin.Plate);
            GUI.Label(new Rect(plate.x + 10, plate.y, 420, plate.height), "ЦУП · КАРТА ТРАСС ПОЛЁТА · " + BodyRu(b), sPlate);
            GUI.Label(new Rect(plate.x + 300, plate.y, plate.width - 310, plate.height), UtText(now), sPlateR);
            if (GUI.Button(new Rect(W - 62, 11, 40, 24), "X", sBtn)) Show = false;

            // ---- mapa
            M = new Rect(22, 46, W - 44, (W - 44) / 2f);
            Fill(new Rect(M.x - 4, M.y - 4, M.width + 8, M.height + 8), new Color(0.02f, 0.02f, 0.02f));
            if (land != null && landRow < 0)
                GUI.DrawTextureWithTexCoords(M, land, new Rect((lonC + 180) / 360f - 0.5f, 0, 1, 1));
            else
            {
                Fill(M, new Color(0.03f, 0.09f, 0.17f));
                GUI.Label(new Rect(M.x, M.center.y - 8, M.width, 16), "ПОСТРОЕНИЕ КАРТЫ… " + (landRow * 100 / TexH) + " %", sMapC);
            }
            if (night != null) GUI.DrawTextureWithTexCoords(M, night, new Rect((lonC + 180) / 360f - 0.5f, 0, 1, 1));

            // siatka co 30°, opis brzegów
            Color grid = new Color(0.55f, 0.8f, 0.9f, 0.18f), gridTxt = new Color(0.6f, 0.85f, 0.95f, 0.7f);
            for (int lat = -60; lat <= 60; lat += 30)
            {
                Vector2 a = Map(lat, lonC - 179.99), c = Map(lat, lonC + 179.99);
                Line(new Vector2(M.x, a.y), new Vector2(M.xMax, c.y), lat == 0 ? new Color(grid.r, grid.g, grid.b, 0.35f) : grid, 1f);
                Label(new Vector2(M.x, a.y), (lat > 0 ? lat + "° С" : lat < 0 ? -lat + "° Ю" : "0°"), gridTxt, 3, -7);
            }
            for (int lon = -180; lon < 180; lon += 30)
            {
                Vector2 a = Map(85, lon);
                if (a.x < M.x + 2 || a.x > M.xMax - 2) continue;
                Line(new Vector2(a.x, M.y), new Vector2(a.x, M.yMax), grid, 1f);
                Label(new Vector2(a.x, M.yMax), (lon == -180 ? "180°" : lon > 0 ? lon + "° В" : lon < 0 ? -lon + "° З" : "0°"), gridTxt, 3, -8);
            }

            GUI.BeginClip(M);
            Rect keep = M; M = new Rect(0, 0, M.width, M.height);

            // НИП i zasięg (tylko Ziemia)
            bool earth = b.bodyName == "Earth";
            double hT = tgt != null ? Math.Max(150000, tgt.altitude) : 350000;
            if (earth)
            {
                Color nip = new Color(0.95f, 0.55f, 0.35f, 0.9f), nipZ = new Color(0.95f, 0.55f, 0.35f, 0.28f);
                for (int i = 0; i < NipName.Length; i++)
                {
                    Visibility(NipLat[i], NipLon[i], b.Radius, hT, nipZ);
                    Vector2 p = Map(NipLat[i], NipLon[i]);
                    Fill(new Rect(p.x - 2, p.y - 2, 4, 4), nip);
                    if (i == 2 || i == 4 || i == 5 || i == 7 || i == 8 || i == 9) Label(p, NipName[i].Substring(0, NipName[i].IndexOf(' ')), nip, 4, 8);
                }
            }

            // trasy
            Color amber = new Color(1f, 0.75f, 0.2f), amberDim = new Color(1f, 0.75f, 0.2f, 0.35f), red = new Color(1f, 0.25f, 0.2f), green = new Color(0.45f, 1f, 0.55f);
            Track(tgtPast, amberDim, 1.4f);
            Track(tgtTrack, amber, 1.6f);
            if (winTrack.Count > 0) Track(winTrack, red, 1.8f, true);
            Track(myTrack, green, 1.8f);

            // wyrzutnia / nasz statek
            if (myNowOk)
            {
                Vector2 p = Map(myNow.x, myNow.y);
                if (OnPad(v))
                {
                    Line(p + new Vector2(-7, 0), p + new Vector2(7, 0), green, 2f); Line(p + new Vector2(0, -7), p + new Vector2(0, 7), green, 2f);
                    Circle(p, 5, green, 1.5f, 16);
                    Label(p, "СТАРТ", green, 8, 10);
                }
                else { Fill(new Rect(p.x - 4, p.y - 4, 8, 8), green); Label(p, Short(v.vesselName), green); }
            }

            // okno startowe: łuk wynoszenia i miejsce celu we wstawieniu
            if (plan != null && OnPad(v))
            {
                Vector2 a = Map(plan.padLat, plan.padLon), c = Map(plan.insLat, plan.insLon);
                Vector2 mid = (a + c) / 2 + new Vector2(0, -12);
                Line(a, mid, red, 2.2f); Line(mid, c, red, 2.2f);
                Circle(c, 5, red, 2f, 16);
                Label(c, "ВЫВЕДЕНИЕ " + plan.insPe.ToString("F0", Inv) + "×" + plan.insAp.ToString("F0", Inv), red, 8, 10);
                if (tgtAtInsOk)
                {
                    Vector2 q = Map(tgtAtIns.x, tgtAtIns.y);
                    Diamond(q, 6, red, 2f);
                    Label(q, "ЦЕЛЬ ПРИ ВЫВЕДЕНИИ  Φ " + plan.phaseDeg.ToString("F0", Inv) + "°", red, 9, 12);
                }
            }

            // cel teraz
            if (tgtNowOk)
            {
                Vector2 p = Map(tgtNow.x, tgtNow.y);
                Diamond(p, blink ? 7 : 6, amber, 2.2f);
                Label(p, Short(tgt.vesselName), amber, 10, -10);
            }
            M = keep;
            GUI.EndClip();
            Box(M, new Color(0.6f, 0.85f, 0.9f, 0.6f), 1.2f);

            // ---- dolny pulpit: licznik okna, lampki, taśma, przyciski
            float y0 = M.yMax + 12;
            string cnt = plan != null ? CountdownWindow.Hms(plan.L - now) : "---:--:--";
            Counter(22, y0, 290, "ДО ОКНА ПУСКА", cnt, "Т−");
            FlightProgramRunner run = FlightProgramRunner.Instance;
            bool warp = TimeWarp.CurrentRateIndex > 0;
            Lamp(22, y0 + 66, tgt != null, false, "ЦЕЛЬ");
            Lamp(110, y0 + 66, plan != null, false, "ОКНО");
            Lamp(198, y0 + 66, warp, true, "УСКОР.");
            Lamp(22, y0 + 90, run != null && run.WindowOnly, true, "ПРОГР. ВАРП");
            Lamp(160, y0 + 90, tgtNowOk && IsVisibleFromNip(b, tgtNow, hT) && earth, false, "НИП ВИДИТ");

            Rect amb = new Rect(330, y0, W - 330 - 120, 114);
            GUI.DrawTexture(amb, SovietSkin.Amber);
            string l1 = tgt == null ? "ЦЕЛЬ: НЕТ (ВЫБЕРИТЕ ЦЕЛЬ В KSP ИЛИ ◄ ►)" :
                        "ЦЕЛЬ «" + Short(tgt.vesselName) + "»  " + (tgt.orbit.PeA / 1000).ToString("F0", Inv) + "×" + (tgt.orbit.ApA / 1000).ToString("F0", Inv) + " КМ  i " + tgt.orbit.inclination.ToString("F2", Inv) + "°  T " + (tgt.orbit.period / 60).ToString("F1", Inv) + " МИН";
            string l2 = plan != null ? "ПУСК " + UtText(plan.L) + "  ПРОФИЛЬ " + plan.profileRu + "  СБЛИЖ. " + plan.b3 + "-Й ВИТОК" : planMsg.Length > 0 ? planMsg : "ОКНО НЕ РАССЧИТАНО";
            string l3 = plan != null ? "ФАЗА " + plan.phaseDeg.ToString("F0", Inv) + "°  ΔV МАНЁВРОВ " + plan.dv.ToString("F0", Inv) + " М/С  СТЫКОВКА Т+" + (plan.tDock / 3600).ToString("F1", Inv) + " Ч" : "";
            string l4 = warpMsg.Length > 0 ? warpMsg : (run != null && run.Active ? "ПРОГРАММА: " + run.LastMessage.Replace("\n", " · ") : "");
            SovietSkin.Glow(new Rect(amb.x + 10, amb.y + 6, amb.width - 18, 18), l1, sAmber);
            SovietSkin.Glow(new Rect(amb.x + 10, amb.y + 32, amb.width - 18, 18), l2, sAmber);
            SovietSkin.Glow(new Rect(amb.x + 10, amb.y + 58, amb.width - 18, 18), l3, sAmber);
            SovietSkin.Glow(new Rect(amb.x + 10, amb.y + 84, amb.width - 18, 18), Trunc(l4, 92) + (blink ? " █" : ""), sAmber);
            GUI.DrawTexture(amb, SovietSkin.AmberOverlay);
            GUI.DrawTexture(new Rect(amb.x + 4, amb.y + 4, amb.width - 8, amb.height - 8), SovietSkin.Glare);

            float bx = W - 112, bw = 90;
            if (GUI.Button(new Rect(bx, y0, 42, 24), "◄", sBtn)) CycleTarget(-1);
            if (GUI.Button(new Rect(bx + 48, y0, 42, 24), "►", sBtn)) CycleTarget(1);
            if (GUI.Button(new Rect(bx, y0 + 30, bw, 24), "РАСЧЁТ ОКНА", sBtn)) { ComputeWindow(); warpMsg = ""; }
            if (GUI.Button(new Rect(bx, y0 + 60, bw, 24), "УСКОР. К ОКНУ", sBtn)) WarpToWindow();
            if (GUI.Button(new Rect(bx, y0 + 90, 42, 24), "◄ 30°", sBtn)) { lonC = (float)Wrap180(lonC - 30); P.Set("center", lonC.ToString("F0", Inv)); P.Save(); }
            if (GUI.Button(new Rect(bx + 48, y0 + 90, 42, 24), "30° ►", sBtn)) { lonC = (float)Wrap180(lonC + 30); P.Set("center", lonC.ToString("F0", Inv)); P.Save(); }

            // uchwyt skalowania (prawy dolny róg, pod przyciskami, obok śruby)
            Rect grip = new Rect(W - 50, H - 28, 22, 22);
            GUI.DrawTexture(grip, SovietSkin.Grip);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && grip.Contains(Event.current.mousePosition))
            {
                resizing = true;
                Event.current.Use();
            }

            P.MinButton(W);                  // 1.71: zwinięcie do paska okien
            GUI.DragWindow(new Rect(0, 0, W, 40));
        }

        private bool IsVisibleFromNip(CelestialBody b, Vector2 ll, double h)
        {
            double eps = 5 * Math.PI / 180, lam = Math.Acos(b.Radius * Math.Cos(eps) / (b.Radius + h)) - eps;
            for (int i = 0; i < NipName.Length; i++)
            {
                double la1 = NipLat[i] * Math.PI / 180, lo1 = NipLon[i] * Math.PI / 180, la2 = ll.x * Math.PI / 180, lo2 = ll.y * Math.PI / 180;
                double c = Math.Sin(la1) * Math.Sin(la2) + Math.Cos(la1) * Math.Cos(la2) * Math.Cos(lo2 - lo1);
                if (Math.Acos(Math.Max(-1, Math.Min(1, c))) < lam) return true;
            }
            return false;
        }

        private void CycleTarget(int d)
        {
            if (cands.Count == 0) return;
            int cur = tgt != null ? cands.IndexOf(tgt) : -1;
            tgtIdx = ((cur < 0 ? 0 : cur + d) % cands.Count + cands.Count) % cands.Count;
            Vessel nt = cands[tgtIdx];
            if (FlightGlobals.fetch != null && !(FlightProgramRunner.Instance != null && FlightProgramRunner.Instance.Active)) FlightGlobals.fetch.SetVesselTarget(nt, true);
            tgt = nt; plan = null; planMsg = ""; warpMsg = ""; trackT = 0;
        }

        /// <summary>Sam warp do okna (bez programu): do rdv.windowLeadMin minut przed startem; okno policzone, jeśli go nie ma.</summary>
        private void WarpToWindow()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (v == null) return;
            if (run != null && run.Active && !run.WindowOnly) { warpMsg = "ИДЁТ ПРОГРАММА – УСКОРЕНИЕМ УПРАВЛЯЕТ ОНА"; return; }
            if (plan == null) ComputeWindow();
            if (plan == null) { warpMsg = planMsg.Length > 0 ? planMsg : "ОКНА НЕТ"; return; }
            double now = Planetarium.GetUniversalTime(), lead = FlightProgramRunner.WindowLeadMin() * 60, to = plan.L - lead;
            if (to - now < 60) { warpMsg = "ДО ОКНА МЕНЕЕ " + (lead / 60).ToString("F0", Inv) + " МИН – УСКОРЕНИЕ НЕ НУЖНО"; return; }
            TimeWarp.fetch.WarpTo(to);
            warpMsg = "УСКОРЕНИЕ ДО Т−" + (lead / 60).ToString("F0", Inv) + " МИН (" + UtText(to) + ")";
            FlightLogger.Event("Mapa ЦУП: warp do " + (lead / 60).ToString("F0", Inv) + " min przed oknem pod „" + tgt.vesselName + "”");
        }

        // ================================================================== drobne

        private void Counter(float x, float y, float boxW, string caption, string digits, string prefix)
        {
            SovietSkin.Printed(new Rect(x, y, boxW, 14), caption, sCap);
            float cw = 17f, chh = 28f, pw = prefix.Length > 0 ? 28f : 0f;
            float total = digits.Length * cw + pw + 6, x0 = x + (boxW - total) / 2f;
            GUI.DrawTexture(new Rect(x0 - 3, y + 16, total, chh + 6), SovietSkin.Slot);
            if (pw > 0) GUI.Label(new Rect(x0 + 2, y + 19, pw, chh), prefix, sUnit);
            for (int i = 0; i < digits.Length; i++)
            {
                Rect c = new Rect(x0 + pw + i * cw, y + 19, cw, chh);
                if (digits[i] == ':') { GUI.Label(c, ":", sUnit); continue; }
                GUI.DrawTexture(c, SovietSkin.Drum);
                GUI.Label(c, digits[i].ToString(), sDrum);
            }
        }

        private void Lamp(float x, float y, bool on, bool amber, string label)
        {
            Texture2D tex = !on ? SovietSkin.LampOff : amber ? SovietSkin.LampAmber : SovietSkin.LampGreen;
            GUI.DrawTexture(new Rect(x - 4, y - 4, 26, 26), tex);
            SovietSkin.Printed(new Rect(x + 22, y, 110, 18), label, sLamp);
        }

        private static string BodyRu(CelestialBody b)
        {
            switch (b.bodyName) { case "Earth": return "ЗЕМЛЯ"; case "Moon": return "ЛУНА"; case "Mars": return "МАРС"; case "Venus": return "ВЕНЕРА"; default: return b.bodyName.ToUpperInvariant(); }
        }

        /// <summary>Data i godzina (czas uniwersalny gry → kalendarz Ziemi, jak zegar ЦУП).</summary>
        private static string UtText(double ut)
        {
            try { return KSPUtil.PrintDateCompact(ut, true, true).ToUpperInvariant(); }
            catch { return ut.ToString("F0", Inv); }
        }

        private static string Short(string s) { return Trunc((s ?? "").ToUpperInvariant(), 22); }
        private static string Trunc(string s, int n) { if (string.IsNullOrEmpty(s)) return ""; return s.Length > n ? s.Substring(0, n - 1) + "…" : s; }
        private static void Screw(float x, float y) { Draw.Screw(x, y); }
    }
}
