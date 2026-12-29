using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.77: miejsce lądowania misji – wybierane już na starcie (askLanding = Moon w programie), zmieniane w trakcie lotu
    /// (zakładka Program → „Lądowanie na …”), zapisywane w zapisie gry (quicksave też), żeby kolejne etapy go używały:
    ///  • wejście w strefę wpływu celu: impuls ustawia perycentrum i płaszczyznę orbity tak, żeby przechodziła nad miejscem,
    ///  • mjLand = pick: ląduje w wybranym miejscu bez pytania (pyta, jeśli nic nie wybrano).
    /// Każda zmiana – przeliczenie: odległość od płaszczyzny orbity, Δv (płaszczyzna + lądowanie) wobec Δv statku.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class RssbLandingScenario : ScenarioModule
    {
        public static string Body = "", Name = "", Mode = "";      // Mode: site | lit | any | "" (nie wybrano)
        public static double Lat, Lon;
        /// <summary>1.77: odsunięcie miejsca lądowania od celu [m] i strona: auto (przed celem – zejście nie przelatuje nad nim), N, E, S, W.</summary>
        public static double OffsetM = 200;
        public static string OffsetDir = "auto";
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        public override void OnLoad(ConfigNode n)
        {
            Body = n.GetValue("body") ?? ""; Name = n.GetValue("site") ?? ""; Mode = n.GetValue("mode") ?? "";
            double.TryParse(n.GetValue("lat") ?? "0", System.Globalization.NumberStyles.Float, Inv, out Lat);
            double.TryParse(n.GetValue("lon") ?? "0", System.Globalization.NumberStyles.Float, Inv, out Lon);
            if (!double.TryParse(n.GetValue("offset") ?? "200", System.Globalization.NumberStyles.Float, Inv, out OffsetM)) OffsetM = 200;
            OffsetDir = n.GetValue("offsetDir") ?? "auto";
        }

        public override void OnSave(ConfigNode n)
        {
            n.SetValue("body", Body, true); n.SetValue("site", Name, true); n.SetValue("mode", Mode, true);
            n.SetValue("lat", Lat.ToString("R", Inv), true); n.SetValue("lon", Lon.ToString("R", Inv), true);
            n.SetValue("offset", OffsetM.ToString("R", Inv), true); n.SetValue("offsetDir", OffsetDir, true);
        }

        public static bool HasSite(CelestialBody b) { return Mode == "site" && b != null && Body == b.name; }
        public static string Describe()
        {
            if (Mode == "") return "nie wybrano (w świetle, auto)";
            if (Mode == "lit") return "w świetle pod torem (auto)" + (Body != "" ? " – " + Body : "");
            if (Mode == "any") return "gdziekolwiek pod torem" + (Body != "" ? " – " + Body : "");
            return Name + " (" + Body + " " + Lat.ToString("F2", Inv) + ", " + Lon.ToString("F2", Inv) + ")" +
                   (OffsetM > 0 ? ", " + OffsetM.ToString("F0", Inv) + " m " + DirName(OffsetDir) : ", w samym punkcie");
        }

        public static string DirName(string d)
        {
            switch (d) { case "N": return "na północ"; case "E": return "na wschód"; case "S": return "na południe"; case "W": return "na zachód"; default: return "przed celem (auto)"; }
        }
    }

    public static class LandingSites
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        /// <summary>Miejsca na ciele b: znaczniki (waypointy KSP, także z innych modów) i statki / bazy / flagi na powierzchni.</summary>
        public static List<KeyValuePair<string, Vector2d>> Collect(CelestialBody b, Vessel self)
        {
            var sites = new List<KeyValuePair<string, Vector2d>>();
            try
            {
                FinePrint.WaypointManager wm = FinePrint.WaypointManager.Instance();
                if (wm != null) foreach (FinePrint.Waypoint w in wm.Waypoints)
                    if (w != null && w.celestialName == b.name) sites.Add(new KeyValuePair<string, Vector2d>("znacznik „" + w.name + "”", new Vector2d(w.latitude, w.longitude)));
            }
            catch (Exception e) { Debug.Log("[RSSBalancer] znaczniki: " + e.Message); }
            foreach (Vessel o in FlightGlobals.Vessels)
            {
                if (o == null || o == self || o.mainBody != b || o.vesselType == VesselType.Debris || o.vesselType == VesselType.SpaceObject) continue;
                if (o.situation != Vessel.Situations.LANDED && o.situation != Vessel.Situations.SPLASHED && o.situation != Vessel.Situations.PRELAUNCH) continue;
                sites.Add(new KeyValuePair<string, Vector2d>((o.vesselType == VesselType.Flag ? "flaga" : o.vesselType == VesselType.Base ? "baza" : "statek") + " „" + o.vesselName + "”", new Vector2d(o.latitude, o.longitude)));
            }
            return sites;
        }

        /// <summary>1.77: punkt lądowania odsunięty od celu o OffsetM w stronę OffsetDir. „auto” – przed celem patrząc wzdłuż toru
        /// (zejście kończy się, zanim dojdzie nad cel, więc nie przelatuje ani nie siada na nim). Wielkie koło na kuli o promieniu ciała.</summary>
        public static void Offset(Vessel v, CelestialBody b, double lat, double lon, out double lat2, out double lon2, out double brgOut)
        {
            lat2 = lat; lon2 = lon; brgOut = double.NaN;
            double d = RssbLandingScenario.OffsetM;
            if (d <= 0) return;
            double brg;
            switch (RssbLandingScenario.OffsetDir)
            {
                case "N": brg = 0; break;
                case "E": brg = 90; break;
                case "S": brg = 180; break;
                case "W": brg = 270; break;
                default:
                    brg = 180;                                         // bez orbity przy celu: na południe
                    if (v != null && v.mainBody == b)
                    {
                        Vector3d s = (b.GetWorldSurfacePosition(lat, lon, 0) - b.position).normalized;
                        Vector3d nrm = Vector3d.Cross(v.CoMD - b.position, v.obt_velocity).normalized;
                        Vector3d t = Vector3d.Cross(nrm, s).normalized;           // kierunek ruchu po torze nad celem
                        Vector3d ahead = b.position + (s + t * 1e-3).normalized * b.Radius;
                        double la = b.GetLatitude(ahead), lo = b.GetLongitude(ahead);
                        double travel = Bearing(lat, lon, la, lo);
                        brg = (travel + 180) % 360;                                     // przed celem = w stronę, z której nadlatujemy
                    }
                    break;
            }
            double R = b.Radius, dl = d / R, p1 = lat * Math.PI / 180, l1 = lon * Math.PI / 180, th = brg * Math.PI / 180;
            double p2 = Math.Asin(Math.Sin(p1) * Math.Cos(dl) + Math.Cos(p1) * Math.Sin(dl) * Math.Cos(th));
            double l2 = l1 + Math.Atan2(Math.Sin(th) * Math.Sin(dl) * Math.Cos(p1), Math.Cos(dl) - Math.Sin(p1) * Math.Sin(p2));
            lat2 = p2 * 180 / Math.PI; lon2 = l2 * 180 / Math.PI; brgOut = brg;
        }

        static double Bearing(double lat1, double lon1, double lat2, double lon2)
        {
            double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
            double y = Math.Sin(dl) * Math.Cos(p2), x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
            return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        }

        /// <summary>Kąt [°] miejsca od płaszczyzny obecnej orbity (statek przy tym ciele), NaN – statek nie krąży wokół b.</summary>
        public static double PlaneOffset(Vessel v, CelestialBody b, double lat, double lon)
        {
            if (v == null || v.mainBody != b) return double.NaN;
            Vector3d nrm = Vector3d.Cross(v.CoMD - b.position, v.obt_velocity).normalized;
            Vector3d s = (b.GetWorldSurfacePosition(lat, lon, 0) - b.position).normalized;
            return Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(s, nrm)))) * 180 / Math.PI;
        }

        /// <summary>Przeliczenie: Δv potrzebne (płaszczyzna, orbita, lądowanie) wobec Δv statku (stock, próżnia).</summary>
        public static string Check(Vessel v)
        {
            if (v == null) return "";
            CelestialBody b = FlightGlobals.Bodies.FirstOrDefault(x => x.name == RssbLandingScenario.Body);
            if (b == null) return "Miejsce lądowania: " + RssbLandingScenario.Describe();
            double have = double.NaN;
            try { if (v.VesselDeltaV != null) have = v.VesselDeltaV.TotalDeltaVVac; } catch { }
            double r100 = b.Radius + 100000, vCirc = Math.Sqrt(b.gravParameter / r100);
            double land = vCirc * 1.15;              // lądowanie z orbity ~100 km: prędkość orbitalna + straty grawitacyjne/zawis (~15 %)
            string txt, warn = "";
            if (v.mainBody == b && (v.situation == Vessel.Situations.ORBITING || v.situation == Vessel.Situations.SUB_ORBITAL || v.situation == Vessel.Situations.ESCAPING))
            {
                double plane = 0, off = double.NaN;
                if (RssbLandingScenario.Mode == "site")
                {
                    off = PlaneOffset(v, b, RssbLandingScenario.Lat, RssbLandingScenario.Lon);
                    plane = 2 * v.obt_speed * Math.Sin(Math.Abs(off) * Math.PI / 360);
                }
                double circ = v.orbit.eccentricity >= 0.9 ? Math.Max(0, Math.Sqrt(b.gravParameter * (2 / v.orbit.PeR - 1 / v.orbit.semiMajorAxis)) - Math.Sqrt(b.gravParameter / v.orbit.PeR)) : 0;
                double need = plane + circ + land;
                txt = "potrzeba ≈ " + need.ToString("F0", Inv) + " m/s (" + (circ > 0 ? "orbita " + circ.ToString("F0", Inv) + " + " : "") +
                      (RssbLandingScenario.Mode == "site" ? "płaszczyzna " + plane.ToString("F0", Inv) + " (" + Math.Abs(off).ToString("F1", Inv) + "°) + " : "") + "lądowanie ~" + land.ToString("F0", Inv) + ")";
                if (!double.IsNaN(have) && have < need * 1.1) warn = " – UWAGA: może nie starczyć paliwa (zapas < 10 %)!";
            }
            else
            {
                txt = "przy " + b.bodyName + ": płaszczyznę ustawi impuls przy wejściu w strefę wpływu (zwykle kilkadziesiąt m/s), potem orbita i lądowanie ~" + land.ToString("F0", Inv) + " m/s – dokładnie policzę na miejscu";
            }
            return "Miejsce lądowania: " + RssbLandingScenario.Describe() + "\n" + txt + (double.IsNaN(have) ? "" : "; statek ma ≈ " + have.ToString("F0", Inv) + " m/s (całość, wg KSP – część jest na powrót)") + warn;
        }

        /// <summary>Okienko wyboru miejsca lądowania na ciele b; po wyborze – zapis do zapisu gry i przeliczenie (komunikat + dziennik).</summary>
        public static void Ask(CelestialBody b, Vessel v, Action<string> after)
        {
            if (b == null) return;
            double now = Planetarium.GetUniversalTime();
            var sites = Collect(b, v);
            var btns = new List<DialogGUIBase>();
            foreach (var st0 in sites)
            {
                var st = st0;
                double off = PlaneOffset(v, b, st.Value.x, st.Value.y);
                double el = SunElevation(b, st.Value.x, st.Value.y);
                string lbl = st.Key + " – " + st.Value.x.ToString("F2", Inv) + ", " + st.Value.y.ToString("F2", Inv) + " | Słońce teraz " + el.ToString("F0", Inv) + "° (" + (el > 0 ? "dzień" : "noc") + ")" +
                             (double.IsNaN(off) ? "" : " | od płaszczyzny orbity " + Math.Abs(off).ToString("F1", Inv) + "° ≈ " + (2 * v.obt_speed * Math.Sin(Math.Abs(off) * Math.PI / 360)).ToString("F0", Inv) + " m/s");
                btns.Add(new DialogGUIButton(lbl, () => Set(b, "site", st.Key, st.Value.x, st.Value.y, v, after), 640f, 26f, true));
            }
            btns.Add(new DialogGUIButton("W świetle pod torem (auto – Słońce 5–20° nad miejscem)", () => Set(b, "lit", "w świetle", 0, 0, v, after), 640f, 26f, true));
            btns.Add(new DialogGUIButton("Gdziekolwiek pod torem lotu", () => Set(b, "any", "pod torem", 0, 0, v, after), 640f, 26f, true));
            btns.Add(new DialogGUIButton("Zostaw jak jest (" + RssbLandingScenario.Describe() + ")", () => { if (after != null) after(null); }, 640f, 26f, true));
            string msg = "Miejsce lądowania na " + b.bodyName + "." + (sites.Count == 0 ? "\n(Brak znaczników i statków na powierzchni – znacznik dodasz na mapie jako waypoint albo innym modem.)" :
                         "\nWybór zostaje w zapisie gry; zmienisz go w trakcie lotu w zakładce Program. Po każdej zmianie przeliczam Δv.");
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerLandSite", msg, "Miejsce lądowania", HighLogic.UISkin,
                    new DialogGUIScrollList(new Vector2(660f, Math.Min(420f, 32f * (btns.Count + 1))), false, true,
                        new DialogGUIVerticalLayout(640f, 26f, 4f, new RectOffset(4, 4, 4, 4), TextAnchor.UpperLeft,
                            new DialogGUIBase[] { new DialogGUIContentSizer(UnityEngine.UI.ContentSizeFitter.FitMode.Unconstrained, UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize, true) }.Concat(btns).ToArray()))),
                false, HighLogic.UISkin);
        }

        static void Set(CelestialBody b, string mode, string name, double lat, double lon, Vessel v, Action<string> after)
        {
            RssbLandingScenario.Body = b.name; RssbLandingScenario.Mode = mode; RssbLandingScenario.Name = name;
            RssbLandingScenario.Lat = lat; RssbLandingScenario.Lon = lon;
            string chk = Check(v);
            FlightLogger.Event(chk.Replace("\n", " | "));
            ScreenMessages.PostScreenMessage(chk, 10f, ScreenMessageStyle.UPPER_CENTER, chk.Contains("UWAGA") ? Color.yellow : Color.white);
            if (after != null) after(chk);
        }

        static double SunElevation(CelestialBody b, double lat, double lon)
        {
            Vector3d up = (b.GetWorldSurfacePosition(lat, lon, 0) - b.position).normalized;
            Vector3d sun = (Planetarium.fetch.Sun.position - b.GetWorldSurfacePosition(lat, lon, 0)).normalized;
            return 90 - Vector3d.Angle(up, sun);
        }
    }
}
