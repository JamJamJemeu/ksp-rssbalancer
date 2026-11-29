using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: okno startowe pod lądowanie w dzień, wybór lotniska, położenie względem pasa.</summary>
    public partial class FlightProgramRunner
    {
        // ------------------------------------------------------------------ okno startowe pod lądowanie w dzień
        // Lot 24.11 15:45: start ok. 15:50 czasu słonecznego Bajkonuru (grudzień w grze) – orbita mijała Jubilejnyj tylko
        // przy Słońcu ≤ 6° (wieczór) albo nocą, więc plan zejścia „w dzień” nie znalazł okna w 6 dobach (sprawdzone offline:
        // model toru poniżej odtwarza tor z tego lotu z błędem ~10 km przez 15 h). Prawdziwy 1K1: start rano, lądowanie po 3,4 h.
        // Model: orbita kołowa w płaszczyźnie przez wyrzutnię (nachylenie z programu, lot na północny wschód), Buran w punkcie
        // wyrzutni LwLag s po starcie (dopasowane do logu), bez J2 (KSP go nie ma).
        // 1.40.3 (lot 24.11 18:34): przelot 4,7 h po starcie mijał lotnisko o 117 km, ale planer zejścia liczy odejście
        // boczne inaczej – od punktu wejścia 7000 km przed lotniskiem, wzdłuż kierunku toru w tym punkcie – i wychodziło
        // mu 289 km (> 200), więc go odrzucił, a pozostałe przeloty były nocne. Okno liczy teraz przeloty dokładnie tak
        // jak planer (wejście na entryRange, odejście boczne z kierunku toru, lądowanie = wejście + 1900 s) i z zapasem:
        // odejście ≤ 90 % maxCrossRange, Słońce ≥ 12°. Sprawdzone offline: model 281 km vs log 289 km dla tego przelotu.
        private static double LwLag { get { return Tun.D("lw.lag"); } }
        private static double LwLandAfterEntry { get { return Tun.D("lw.landAfterEntry"); } }
        private static double LwSun { get { return Tun.D("lw.sunDeg"); } }
        private static double LwMaxH { get { return Tun.D("lw.maxHours"); } }
        private double lwEntryKm = 7000, lwMaxXrKm = 200, lwMaxXrLeftKm = 200, lwMinEntryS = 3600;
        // 1.41.2 (lot 24.11 18:34 – „za dużo orbit, 1K1 zrobił dwie”): prawdziwy 1K1 wszedł w atmosferę na 2. okrążeniu
        // (impuls T+2:20, lądowanie T+3:25). Ten przelot mija lotnisko o ~820 km w prawo, więc limit 200 km go odrzucał.
        // Symulacja wejścia offline (model aerodynamiki z logu 18:34: F/q i L/D od Macha, US76, obracająca się Ziemia,
        // to samo naprowadzanie co w grze): w prawo osiągalne ≥ 1000 km (siła Coriolisa na półkuli płn. znosi tor w prawo),
        // w lewo tylko ~400 km – stąd osobne limity. Przelot 1. okrążenia (~760 km w prawo) wycina minEntryMET.
        private double launchHoldUT = double.NaN;

        private double SunElevationAt(CelestialBody b, double lat, double lon, double ut)
        {
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            if (sun == null || sun == b) return 90;
            double dLon = b.rotates && b.rotationPeriod > 0 ? 360.0 * (ut - Planetarium.GetUniversalTime()) / b.rotationPeriod : 0;
            Vector3d up = (b.GetWorldSurfacePosition(lat, lon + dLon, 0) - b.position).normalized;
            return 90 - Vector3d.Angle(up, (sun.position - b.position).normalized);
        }

        /// <summary>Lokalny czas słoneczny [h] w punkcie (lat, lon) w chwili ut.</summary>
        private double SolarTimeAt(CelestialBody b, double lat, double lon, double ut)
        {
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            if (sun == null || sun == b) return 12;
            double dLon = b.rotates && b.rotationPeriod > 0 ? 360.0 * (ut - Planetarium.GetUniversalTime()) / b.rotationPeriod : 0;
            Vector3d k = b.RotationAxis.normalized;
            Vector3d up = (b.GetWorldSurfacePosition(lat, lon + dLon, 0) - b.position).normalized;
            Vector3d east = (b.GetWorldSurfacePosition(lat, lon + dLon + 0.01, 0) - b.GetWorldSurfacePosition(lat, lon + dLon, 0)).normalized;
            Vector3d s = (sun.position - b.position).normalized;
            Vector3d ue = Vector3d.Exclude(k, up).normalized, ee = Vector3d.Exclude(k, east).normalized, se = Vector3d.Exclude(k, s);
            double hEast = Math.Atan2(Vector3d.Dot(se, ee), Vector3d.Dot(se, ue)) * 180 / Math.PI;   // Słońce na wschód od południka = rano
            double t = 12 - hEast / 15.0;
            return (t % 24 + 24) % 24;
        }

        /// <summary>Tor modelowy: (szer., dług.) punktu podsatelitarnego t s po starcie [rad]. Układ inercjalny z osią z = oś Ziemi,
        /// długości liczone od położenia wyrzutni w chwili startu.</summary>
        private struct LwPlane { public Vector3d r0, v; public double n, w; }
        private static LwPlane LwMakePlane(double padLatDeg, double incDeg, double period, double rotPeriod)
        {
            double la = padLatDeg * Math.PI / 180;
            Vector3d r0 = new Vector3d(Math.Cos(la), 0, Math.Sin(la)), k = new Vector3d(0, 0, 1);
            Vector3d kp = k - Vector3d.Dot(k, r0) * r0; double nk = kp.magnitude; kp = kp / nk;
            Vector3d e2 = Vector3d.Cross(r0, k).normalized;
            double al = Math.Min(1, Math.Cos(incDeg * Math.PI / 180) / nk);
            LwPlane pl = new LwPlane();
            foreach (double sg in new[] { 1.0, -1.0 })
            {
                Vector3d h = al * kp + sg * Math.Sqrt(Math.Max(0, 1 - al * al)) * e2;
                Vector3d v = Vector3d.Cross(h, r0);
                if (v.z > 0) { pl.r0 = r0; pl.v = v.normalized; break; }
            }
            pl.n = 2 * Math.PI / period; pl.w = rotPeriod > 0 ? 2 * Math.PI / rotPeriod : 0;
            return pl;
        }
        private static void LwTrack(LwPlane pl, double t, out double lat, out double dlon)
        {
            double a = pl.n * (t - LwLag);
            Vector3d p = Math.Cos(a) * pl.r0 + Math.Sin(a) * pl.v;
            lat = Math.Asin(Math.Max(-1, Math.Min(1, p.z)));
            dlon = Math.Atan2(p.y, p.x) - pl.w * t;      // względem długości wyrzutni
        }

        /// <summary>Najbliższa chwila startu (UT) z lądowaniem w dzień przy pierwszym przelocie (≤ LwMaxH h po starcie).</summary>
        private bool FindLaunchWindow(CelestialBody b, double sLat, double sLon, double incDeg, double peKm, double apKm,
                                      out double bestL, out double landT, out double sunEl, out double xr)
        {
            bestL = landT = sunEl = xr = double.NaN;
            double padLat = vessel.latitude, padLon = vessel.longitude, R = b.Radius;
            double a = R + 0.5 * (peKm + apKm) * 1000, period = 2 * Math.PI * Math.Sqrt(a * a * a / b.gravParameter);
            LwPlane pl = LwMakePlane(padLat, incDeg, period, b.rotates ? b.rotationPeriod : 0);
            double sla = sLat * Math.PI / 180, slo = (sLon - padLon) * Math.PI / 180;
            // przeloty modelu nie zależą od chwili startu (tor względem wyrzutni) – liczymy je raz, tak jak planer zejścia:
            // chwila, gdy odległość do lotniska spada przez entryRange, i odejście boczne lotniska od kierunku toru w tym punkcie
            var passT = new List<double>(); var passX = new List<double>();
            double dPrev = double.NaN;
            for (double t = 3600; t <= LwMaxH * 3600; t += 10)
            {
                double la, dl; LwTrack(pl, t, out la, out dl);
                double c = Math.Sin(la) * Math.Sin(sla) + Math.Cos(la) * Math.Cos(sla) * Math.Cos(dl - slo);
                double ang = Math.Acos(Math.Max(-1, Math.Min(1, c)));
                double d = ang * R / 1000;
                if (!double.IsNaN(dPrev) && dPrev > lwEntryKm && d <= lwEntryKm)
                {
                    double la2, dl2; LwTrack(pl, t + 10, out la2, out dl2);
                    double trk = Bearing(la, dl, la2, dl2), brg = Bearing(la, dl, sla, slo);
                    double rel = brg - trk; while (rel > Math.PI) rel -= 2 * Math.PI; while (rel < -Math.PI) rel += 2 * Math.PI;
                    if (Math.Abs(rel) < Math.PI / 2)
                    {
                        double xrKm = Math.Asin(Math.Max(-1, Math.Min(1, Math.Sin(ang) * Math.Sin(rel)))) * R / 1000;   // + = w prawo
                        if (t >= lwMinEntryS && (xrKm >= 0 ? xrKm <= 0.9 * lwMaxXrKm : -xrKm <= 0.9 * lwMaxXrLeftKm)) { passT.Add(t); passX.Add(xrKm); }
                    }
                }
                dPrev = d;
            }
            if (passT.Count == 0) return false;
            // tylko pierwszy pasujący przelot – ten sam, który weźmie planer (jak w 1K1: lądowanie na 2. okrążeniu),
            // a nie późniejszy, który akurat wypada w dzień
            passT.RemoveRange(1, passT.Count - 1); passX.RemoveRange(1, passX.Count - 1);
            double now = Planetarium.GetUniversalTime();
            bool inWin = false; double bestEl = -99;
            for (double L = now + 300; L < now + 2 * 86400; L += 300)
            {
                double el = double.NaN, lt = double.NaN, x = double.NaN;
                for (int i = 0; i < passT.Count; i++)
                {
                    double e = SunElevationAt(b, sLat, sLon, L + passT[i] + LwLandAfterEntry);
                    if (e >= LwSun) { el = e; lt = passT[i] + LwLandAfterEntry; x = passX[i]; break; }
                }
                if (!double.IsNaN(el))
                {
                    inWin = true;
                    if (el > bestEl) { bestEl = el; bestL = L; landT = lt; sunEl = el; xr = x; }
                }
                else if (inWin) break;           // koniec pierwszego okna – bierzemy w nim start z najwyżej stojącym Słońcem
            }
            return !double.IsNaN(bestL);
        }

        /// <summary>Na wyrzutni: pytanie, czy przyspieszyć czas do okna startowego pod lądowanie w dzień.</summary>
        private void AskLaunchWindow(FlightPrograms.Program p, string returnProgram)
        {
            FlightPrograms.DaylightMission = false;
            FlightPrograms.Program rp = FlightPrograms.Programs.Find(x => x.name == returnProgram.Trim());
            string site = rp != null && rp.node != null ? rp.node.GetValue("site") : null;
            double sLat = double.NaN, sLon = double.NaN;
            if (site != null)
            {
                string[] ll = site.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (ll.Length >= 2) { sLat = Num(ll[0], double.NaN); sLon = Num(ll[1], double.NaN); }
            }
            double pe = 251, ap = 263, inc = 51.6;
            if (rp != null && rp.node != null) { lwEntryKm = Num(rp.node.GetValue("entryRange"), 7000); lwMaxXrKm = Num(rp.node.GetValue("maxCrossRange"), 200); lwMaxXrLeftKm = Num(rp.node.GetValue("maxCrossRangeLeft"), lwMaxXrKm); lwMinEntryS = Math.Max(3600, Num(rp.node.GetValue("minEntryMET"), 0)); }
            foreach (FlightPrograms.Step st in p.steps)
            {
                string ot = st.node.GetValue("orbittarget");
                if (string.IsNullOrEmpty(ot)) continue;
                string[] w = ot.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length >= 3) { pe = Num(w[0], pe); ap = Num(w[1], ap); inc = Num(w[2], inc); }
            }
            if (double.IsNaN(sLat)) { FlightLogger.Event("Okno startowe: brak lotniska w „" + returnProgram + "” – start bez okna"); return; }
            CelestialBody b = vessel.mainBody;
            double L, landT, el, xr;
            double now = Planetarium.GetUniversalTime();
            double padNow = SolarTimeAt(b, vessel.latitude, vessel.longitude, now);
            string head = "Teraz na wyrzutni: " + HourText(padNow) + " czasu słonecznego.\n\n";
            if (!FindLaunchWindow(b, sLat, sLon, inc, pe, ap, out L, out landT, out el, out xr))
            {
                FlightLogger.Event("Okno startowe: nie znaleziono w 2 dobach – start bez okna, lądowanie o dowolnej porze");
                PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), "RSSBalancerLaunchWindow",
                    "Okno startowe", head + "Nie znalazłem w 2 dobach startu z lądowaniem w dzień. Start teraz – lądowanie o dowolnej porze.", "OK", false, HighLogic.UISkin);
                return;
            }
            double startH = SolarTimeAt(b, vessel.latitude, vessel.longitude, L), landH = SolarTimeAt(b, sLat, sLon, L + landT);
            string msg = head + "Lądowanie w dzień na „" + (rp.name) + "” wymaga startu za " +
                         KSPUtil.PrintTimeCompact(L - now, false) + " – ok. " + HourText(startH) + " czasu słonecznego Bajkonuru.\n" +
                         "Lądowanie po ok. " + (landT / 3600).ToString("F1", Inv) + " h, ok. " + HourText(landH) + ", Słońce " + el.ToString("F0", Inv) + "° nad lotniskiem" +
                         " (odejście boczne " + XrText(xr) + ").\n\nPrzyspieszyć czas do okna startowego?";
            FlightLogger.Event("Okno startowe: start za " + KSPUtil.PrintTimeCompact(L - now, false) + " (" + HourText(startH) + "), lądowanie ok. " + HourText(landH) + ", Słońce " + el.ToString("F0", Inv) + "° – pytanie");
            launchHoldUT = double.PositiveInfinity;     // kroki stoją do odpowiedzi
            double Lc = L;
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerLaunchWindow", msg, "Okno startowe", HighLogic.UISkin,
                    new DialogGUIButton("Tak – przyspiesz do okna", () =>
                    {
                        FlightPrograms.DaylightMission = true;
                        launchHoldUT = Lc;
                        FlightLogger.Event("Okno startowe: wybrano – czekam do startu, lądowanie w dzień");
                        if (Lc - Planetarium.GetUniversalTime() > 60) ProgWarpTo(Lc - 15);
                    }),
                    new DialogGUIButton("Nie – start teraz", () =>
                    {
                        FlightPrograms.DaylightMission = false;
                        launchHoldUT = double.NaN;
                        lastActivation = Planetarium.GetUniversalTime();
                        FlightLogger.Event("Okno startowe: pominięte – start teraz, lądowanie o dowolnej porze");
                    })),
                false, HighLogic.UISkin);
        }

        private static double Bearing(double la1, double lo1, double la2, double lo2)
        {
            double y = Math.Sin(lo2 - lo1) * Math.Cos(la2), x = Math.Cos(la1) * Math.Sin(la2) - Math.Sin(la1) * Math.Cos(la2) * Math.Cos(lo2 - lo1);
            return Math.Atan2(y, x);
        }

        private static string HourText(double h)
        {
            int m = (int)Math.Round(h * 60) % 1440; if (m < 0) m += 1440;
            return (m / 60).ToString("00") + ":" + (m % 60).ToString("00");
        }

        /// <summary>„askProgram = nazwa” – okno: kontynuować lot programem „nazwa” czy zostać na orbicie.</summary>
        private void AskProgram(string name)
        {
            string msg = "Buran jest na orbicie roboczej " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + " × " + (vessel.orbit.ApA / 1000).ToString("F0", Inv) +
                         " km, nachylenie " + vessel.orbit.inclination.ToString("F1", Inv) + "°.\n\nKontynuować lot jak 1K1 („" + name + "”: impuls hamujący i lądowanie), czy zostać na orbicie?\n" +
                         "(Powrót można też uruchomić później w zakładce Program.)";
            FlightLogger.Event("Program lotu: pytanie – kontynuować „" + name + "” czy zostać na orbicie");
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerAskProgram", msg, "Orbita robocza", HighLogic.UISkin,
                    new DialogGUIButton("Kontynuuj 1K1 – powrót", () =>
                    {
                        FlightPrograms.Program np = FlightPrograms.Programs.Find(x => x.name == name);
                        if (np == null) { LastMessage = "Brak programu „" + name + "”."; return; }
                        FlightLogger.Event("Program lotu: wybrano kontynuację – „" + name + "”");
                        Begin(np);
                    }),
                    new DialogGUIButton("Zostań na orbicie", () => { FlightLogger.Event("Program lotu: wybrano pozostanie na orbicie"); })),
                false, HighLogic.UISkin);
        }

        // ---- wybór lotniska: czy obecna orbita przelatuje nad nim? jeśli nie – pytanie o zmianę orbity
        public string SiteName = "";

        /// <summary>Orbita pod lotnisko: zostaje perygeum/apogeum (albo 251×263, gdy niższe niż 200 km), nachylenie co najmniej szerokość lotniska + 1°.</summary>
        public bool OrbitForAirport(Airports.Airport a, out double pe, out double apo, out double inc)
        {
            pe = 251; apo = 263; inc = 51.6;
            if (a == null) return false;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null && v.orbit != null && v.orbit.PeA > 200000 && v.orbit.eccentricity < 0.05) { pe = v.orbit.PeA / 1000; apo = v.orbit.ApA / 1000; }
            double cur = v != null && v.orbit != null ? v.orbit.inclination : 51.6;
            inc = Math.Max(cur, Math.Abs(a.Lat) + 1.0);
            return true;
        }

        /// <summary>Wołane po wyborze lotniska w zakładce Program. Zwraca opis; przy niedostępnym lotnisku pokazuje okno z pytaniem.</summary>
        public string AirportChosen(Airports.Airport a)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (a == null) return "";
            if (v == null || v.orbit == null || v.situation != Vessel.Situations.ORBITING) return "Lotnisko: " + a.name + " (" + a.Lat.ToString("F2") + "°, " + a.Lon.ToString("F2") + "°).";
            double R = v.mainBody.Radius / 1000, xr = 200;
            double inc = v.orbit.inclination > 90 ? 180 - v.orbit.inclination : v.orbit.inclination;
            double reach = inc + xr / R * 180 / Math.PI;
            if (reach >= Math.Abs(a.Lat)) return "Lotnisko: " + a.name + " – obecna orbita (nachylenie " + v.orbit.inclination.ToString("F1") + "°) przelatuje w zasięgu. Uruchom „Buran – powrót na wybrane lotnisko”.";
            double pe, apo, ti;
            OrbitForAirport(a, out pe, out apo, out ti);
            double dv = 2 * v.orbit.orbitalSpeed * Math.Sin(Math.Abs(ti - v.orbit.inclination) * Math.PI / 360);
            string msg = "Lotnisko „" + a.name + "” leży na szerokości " + Math.Abs(a.Lat).ToString("F1") + "°, a orbita ma nachylenie " + v.orbit.inclination.ToString("F1") +
                         "° – nigdy nie przeleci w jego zasięgu.\n\nUstawić orbitę " + pe.ToString("F0") + " × " + apo.ToString("F0") + " km, nachylenie " + ti.ToString("F1") +
                         "°?\n(zmiana nachylenia ≈ " + dv.ToString("F0") + " m/s" + (dv > 700 ? " – więcej niż paliwa w Buranie; program sam wybierze tańszy wariant, ale zwykle potrzebny cheat paliwa" : "") + ")";
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerOrbitForAirport", msg, "Orbita pod lotnisko", HighLogic.UISkin,
                    new DialogGUIButton("Tak – ustaw orbitę", () =>
                    {
                        FlightPrograms.Program op = FlightPrograms.Programs.Find(x => x.node != null && x.node.HasValue("orbitForAirport"));
                        if (op == null) { LastMessage = "Brak programu „Buran – orbita pod wybrane lotnisko” w folderze Programs."; return; }
                        Begin(op);
                    }),
                    new DialogGUIButton("Nie", () => { })),
                false, HighLogic.UISkin);
            return "Lotnisko: " + a.name + " – poza zasięgiem obecnej orbity (pytanie o zmianę orbity).";
        }

        // ---- dane dla wyświetlacza Burana (BuranCrt.cs)
        public bool SiteKnown { get { return siteSet; } }
        public double SiteLatD { get { return siteLat; } }
        public double SiteLonD { get { return siteLon; } }
        public bool RunwayKnown { get { return rwySet; } }
        public double RunwayAlt { get { return rwyAlt; } }
        public bool ApproachActive { get { return approachOn; } }
        public string ApproachPhase { get { return approachPhase; } }
        public bool EntryActive { get { return entryGuide && vessel != null && vessel.mainBody.atmosphere && vessel.altitude < vessel.mainBody.atmosphereDepth; } }
        public double EntryRangeM { get { return hudRMax; } }
        public double EntryCos { get { return hudCos; } }
        public double AoaCommand { get { return entryGuide ? gAoaCmd : double.NaN; } }
        public double BankCommand { get { return entryGuide ? bankCmd : double.NaN; } }
        public double StallEas { get { return vessel != null ? VehicleProfile.Current.StallEas(vessel.totalMass) : VehicleProfile.Current.stallEas; } }

        /// <summary>Położenie względem pasa: d – odległość do progu wzdłuż osi (dodatnia przed progiem), y – w bok (dodatnia w prawo),
        /// h – wysokość nad pasem, len – długość pasa, vAlong/vCross – prędkość wzdłuż osi / w bok.</summary>
        public bool RunwayFrame(out double d, out double y, out double h, out double len, out double vAlong, out double vCross)
        {
            d = y = h = len = vAlong = vCross = double.NaN;
            if (!rwySet || vessel == null) return false;
            Vector3d a = Surf(rwyLatA, rwyLonA, rwyAlt), b = Surf(rwyLatB, rwyLonB, rwyAlt);
            Vector3d ab = (b - a); len = ab.magnitude; ab /= Math.Max(1, len);
            Vector3d pos = vessel.CoMD - vessel.mainBody.position, up = pos.normalized;
            Vector3d thr, dir;
            if (approachOn) { thr = thrPos; dir = rwyDir; }
            else
            {
                Vector3d vh = Vector3d.Exclude(up, (Vector3d)vessel.srf_velocity);
                if (vh.magnitude < 1) vh = Vector3d.Exclude(up, (Vector3d)vessel.transform.up);
                if (Vector3d.Dot(vh, ab) >= 0) { thr = a; dir = ab; } else { thr = b; dir = -ab; }
            }
            dir = Vector3d.Exclude(up, dir).normalized;
            Vector3d right = Vector3d.Cross(up, dir).normalized;
            Vector3d rel = pos - thr;
            d = -Vector3d.Dot(rel, dir); y = Vector3d.Dot(rel, right);
            h = vessel.altitude - rwyAlt;
            Vector3d v = vessel.srf_velocity;
            vAlong = Vector3d.Dot(v, dir); vCross = Vector3d.Dot(v, right);
            return true;
        }

    }
}
