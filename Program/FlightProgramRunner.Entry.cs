using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: naprowadzanie przy wejściu w atmosferę i trzymanie orientacji.</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ naprowadzanie przy wejściu w atmosferę
        // Jak w Buranie/Shuttle: kąt natarcia z programu, a zasięg reguluje przechylenie (bank).
        // Przewidywany zasięg lotu ślizgowego w równowadze: R = (L/D)·cosσ · r/2 · ln(1 / (1 − v²/(g·r))).
        // cosσ dobieramy tak, by R = odległość do lotniska; strona przechylenia – w stronę lotniska,
        // z przerzutami (S-zakręty), gdy błąd kursu przekroczy próg. L/D na żywo z FAR.

        private bool entryGuide;
        private float gAoa, gYaw, gAoaCmd, aoaBias;
        private bool aoaByMach;

        /// <summary>Program kąta natarcia Burana α(M) z lotu 1K1: 39° w górnej atmosferze, 22° przy M = 5, 10° przy M = 2.</summary>
        private static float AoAForMach(double m) { return VehicleProfile.Current.AoA(m); }   // tabela entryAoA z profilu statku
        private bool ldSeen;

        // Doskonałość Burana w KSP z łatką „BuranWing” – POMIAR z lotu 2026-11-19 21:20 (α wg programu, częściowo
        // zmniejszony przy oszczędzaniu energii): M 23 → 0,7–0,8, M 20–13 → 0,9–1,0, M 11 → 1,15, M 9–4 → 1,45–1,55,
        // M 3–2 → 1,7, M 1 → 1,4. Bieżący pomiar i tak skaluje tablicę.
        // (tabela entryLD w profilu statku – PluginData/Vehicles)
        private static double LdTable(double v) { return VehicleProfile.Current.EntryLD(v); }

        /// <summary>Zasięg lotu ślizgowego w równowadze z L/D zależną od prędkości: ∫ L/D(v) · r/2 · d ln(1/(1 − v²/gr)).</summary>
        // Koniec fazy wejścia jak w Buranie/Shuttle (TAEM): ~800 m/s (M 2,5), ~100 km przed lotniskiem, ~25–30 km wysokości.
        // Lot 2026-11-20 10:11: prowadzenie celowało „dolecieć nad lotnisko z prędkością → 0” w modelu, który zaniża
        // zasięg przy małych prędkościach (poddźwiękowo L/D ~5, a do tego wysokość) – Buran był nad lotniskiem na 46 km
        // z M 4,5 i przeleciał 190 km dalej. Teraz energia jest wytracana do punktu TAEM, resztę robi podejście (krążenie).
        private static double TaemV { get { return Tun.D("taem.v"); } }
        private static double TaemDist { get { return Tun.D("taem.dist"); } }
        private static double RangeIntegral(double v0, double r, double g)
        {
            double s = 0, dv = 20;
            for (double v = v0; v > TaemV; v -= dv)
            {
                double e1 = Math.Min(0.999, v * v / (g * r)), e0 = Math.Min(0.999, (v - dv) * (v - dv) / (g * r));
                s += LdTable(v - dv / 2) * r / 2 * (Math.Log(1 / (1 - e1)) - Math.Log(1 / (1 - e0)));
            }
            return s;
        }

        private double betaMeas = double.NaN, trajCache = double.NaN, trajNextUT;

        /// <summary>1.71.3: zasięg [m] do prędkości TAEM bez przechylenia – całkowanie toru w płaszczyźnie lotu (krok 1 s), układ
        /// bezwładnościowy z poprawką na obrót planety (różnica prędkości orbitalnej i względem powierzchni z chwili obecnej).
        /// Gęstość z atmosfery KSP, L/D i współczynnik balistyczny z profilu statku (× kalibracja z pomiaru).</summary>
        private double TrajRange(Vessel v, double ldK, double betaK)
        {
            CelestialBody b = v.mainBody; VehicleProfile vp = VehicleProfile.Current;
            Vector3d up = (v.CoMD - b.position).normalized;
            double vr = Vector3d.Dot(v.srf_velocity, up);
            double vth = Vector3d.Exclude(up, v.srf_velocity).magnitude, vto = Vector3d.Exclude(up, v.obt_velocity).magnitude;
            double R = b.Radius, r = (v.CoMD - b.position).magnitude, w = vto - vth, vt = vto, x = 0, gm = b.gravParameter, dt = 1.0;
            double vEnd = TaemV;
            for (double t = 0; t < 4000; t += dt)
            {
                double vrel = vt - w * (r / R), Vr = Math.Sqrt(vr * vr + vrel * vrel), h = r - R;
                if (Vr < vEnd || h < 15000) break;
                double rho = 0;
                if (b.atmosphere && h < b.atmosphereDepth)
                {
                    double pr = FlightGlobals.getStaticPressure(h, b), tk = FlightGlobals.getExternalTemperature(h, b);
                    rho = FlightGlobals.getAtmDensity(pr, tk, b);
                }
                double q = 0.5 * rho * Vr * Vr, beta = Math.Max(5, vp.EntryBeta(Vr) * betaK);
                double aD = q / beta, aL = aD * LdTable(Vr) * ldK;
                double sg = vr / Vr, cg = vrel / Vr;
                double ar = -aD * sg + aL * cg - gm / (r * r) + vt * vt / r;
                double at = -aD * cg - aL * sg - vr * vt / r;
                vr += ar * dt; vt += at * dt; r += vr * dt; x += vrel * dt * R / r;
            }
            return x;
        }

        private double bankCmd, rollSign = 1, ldF = 0.8, gEas = -1, gVst = 1, calStart = -1, calHdg0, calBank, nextGLog;
        private bool calDone;
        public string EntryInfo = "";
        private static Type farApi; private static bool farLooked;

        private static double FarCall(string m)
        {
            if (!farLooked)
            {
                farLooked = true;
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                {
                    Type t = a.assembly.GetType("FerramAerospaceResearch.FARAPI");
                    if (t != null) { farApi = t; break; }
                }
            }
            if (farApi == null) return double.NaN;
            MethodInfo mi = farApi.GetMethod(m, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (mi == null) return double.NaN;
            object r = mi.Invoke(null, null);
            return r is double ? (double)r : r is float ? (float)r : double.NaN;
        }

        private static double GreatCircle(double lat1, double lon1, double lat2, double lon2, out double bearing)
        {
            double f1 = lat1 * Math.PI / 180, f2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
            double c = Math.Sin(f1) * Math.Sin(f2) + Math.Cos(f1) * Math.Cos(f2) * Math.Cos(dl);
            double ang = Math.Acos(Math.Max(-1, Math.Min(1, c)));
            bearing = (Math.Atan2(Math.Sin(dl) * Math.Cos(f2), Math.Cos(f1) * Math.Sin(f2) - Math.Sin(f1) * Math.Cos(f2) * Math.Cos(dl)) * 180 / Math.PI + 360) % 360;
            return ang;
        }

        /// <summary>Schemat 1K1: cel wejścia = punkt styczności ЦРЭ (płaski rzut wokół środka pasa). Na okręgu – kurs styczny.</summary>
        private void S1k1EntryTarget(Vessel v, ref double rgo, ref double brg, ref double taemDist)
        {
            // 1.42.1 (lot 25.11 10:43): kurs liczony w płaskim rzucie wokół pasa był zły z daleka (błąd kursu 59° przy
            // 5700 km zamiast ~9°) → przechylenie 60° na „wyrównanie kursu” zjadło energię. Teraz cel zamieniamy na
            // szer./dł. i kurs oraz odległość liczymy po wielkim kole z miejsca statku.
            // Cel jak dotychczasowy „środek lotniska”, z tym samym TaemDist 100 km (w grze: V ≈ 510 m/s ~12 km przed celem),
            // ale przesunięty: creAim (20 km) PRZED punktem styczności ЦРЭ na stycznej → V ≈ 510 m/s ~12 + 20 = 32 km przed
            // punktem styczności (1K1: 520 ± 60 m/s, 32 ± 13 km). Punkt zamrażamy 400 km przed nim.
            CelestialBody b = v.mainBody;
            double cLat = (rwyLatA + rwyLatB) / 2, cLon = (rwyLonA + rwyLonB) / 2, bb;
            double dd = GreatCircle(cLat, cLon, v.latitude, v.longitude, out bb) * b.Radius;
            Vector2d p = new Vector2d(dd * Math.Sin(bb * Math.PI / 180), dd * Math.Cos(bb * Math.PI / 180));
            Vector2d crs = new Vector2d(Math.Sin(s1k1Course * Math.PI / 180), Math.Cos(s1k1Course * Math.PI / 180));
            Vector2d cre = crs * (-s1k1CreD), kt = crs * (-14500.0);
            Vector2d pc = cre - p; double dc = pc.magnitude;
            if (!creOn && !creDone && dc < s1k1CreR * 1.03) { creOn = true; FlightLogger.Event("Wejście (1K1): na okręgu ЦРЭ, h " + (v.altitude / 1000).ToString("F1", Inv) + " km, V " + v.srfSpeed.ToString("F0", Inv) + " m/s"); }
            if (creOn)
            {
                // zejście z ЦРЭ, gdy energia wystarcza już tylko na dolot do punktu kluczowego (spirala tylko dla nadmiaru)
                double hr = v.altitude - rwyAlt, V = v.srfSpeed;
                double Eh = hr + V * V / (2 * 9.81);
                double ldS = Math.Max(1.0, (ldSeen ? ldF : 1.5) * 0.85);
                double ereq = 4000 + 170.0 * 170.0 / (2 * 9.81) + ((p - kt).magnitude + 8000) / ldS;
                if (Eh < ereq + 2000) { creOn = false; creDone = true; FlightLogger.Event("Wejście (1K1): zejście z ЦРЭ – energia " + (Eh / 1000).ToString("F1", Inv) + " km wystarcza na dolot do punktu kluczowego (" + (ereq / 1000).ToString("F1", Inv) + " km)"); }
            }
            if (creDone)
            {
                Vector2d dk = kt - p; brg = Mod(Math.Atan2(dk.x, dk.y) * 180 / Math.PI, 360); rgo = 0;
            }
            else if (creOn)
            {
                Vector2d rr = p - cre; double a = Math.Atan2(rr.x, rr.y);
                double tang = Mod((a + (s1k1CreSide > 0 ? Math.PI / 2 : -Math.PI / 2)) * 180 / Math.PI, 360);
                double corr = Math.Atan(3.0 * (dc - s1k1CreR) / s1k1CreR) * 180 / Math.PI;
                brg = Mod(tang + (s1k1CreSide > 0 ? corr : -corr), 360); rgo = 0;
            }
            else
            {
                Vector2d aim;
                if (creFrozen) aim = creAimPt;
                else
                {
                    double aa = Math.Asin(Math.Min(1, s1k1CreR / dc)), bc = Math.Atan2(pc.x, pc.y);
                    double tb = s1k1CreSide > 0 ? bc - aa : bc + aa;
                    double L = Math.Sqrt(Math.Max(0, dc * dc - s1k1CreR * s1k1CreR));
                    Vector2d u = new Vector2d(Math.Sin(tb), Math.Cos(tb));
                    aim = p + u * Math.Max(0, L - s1k1Aim);
                    if (L < 400000) { creFrozen = true; creAimPt = aim; creAimDir = u; FlightLogger.Event("Wejście (1K1): cel zamrożony – " + (s1k1Aim / 1000).ToString("F0", Inv) + " km przed punktem styczności ЦРЭ, kurs styczny " + Mod(tb * 180 / Math.PI, 360).ToString("F0", Inv) + "°"); }
                }
                if (creFrozen && Vector2d.Dot(creAimPt - p, creAimDir) < 5000)
                {
                    // przy celu / za nim: dalej po stycznej do ЦРЭ (inaczej kurs na minięty cel zawróciłby Burana)
                    brg = Mod(Math.Atan2(creAimDir.x, creAimDir.y) * 180 / Math.PI, 360);
                    rgo = Math.Max(0, Vector2d.Dot(creAimPt - p, creAimDir));
                    taemDist = s1k1TaemOff;
                    return;
                }
                // rzut odwrotny (azymutalny równoodległościowy) → szer./dł. celu, potem kurs i odległość po wielkim kole
                double dA = aim.magnitude / b.Radius, bA = Math.Atan2(aim.x, aim.y);
                double f1 = cLat * Math.PI / 180, l1 = cLon * Math.PI / 180;
                double fA = Math.Asin(Math.Sin(f1) * Math.Cos(dA) + Math.Cos(f1) * Math.Sin(dA) * Math.Cos(bA));
                double lA = l1 + Math.Atan2(Math.Sin(bA) * Math.Sin(dA) * Math.Cos(f1), Math.Cos(dA) - Math.Sin(f1) * Math.Sin(fA));
                double bA2;
                rgo = GreatCircle(v.latitude, v.longitude, fA * 180 / Math.PI, lA * 180 / Math.PI, out bA2) * b.Radius;
                brg = bA2;
            }
            taemDist = s1k1TaemOff;
        }

        private void EntryGuidance()
        {
            Vessel v = vessel; CelestialBody b = v.mainBody;
            Vector3d pos = v.CoMD - b.position, up = pos.normalized;
            Vector3d vel = v.srf_velocity;
            double V = vel.magnitude;
            if (V < 100 || !siteSet) return;
            Vector3d vh = vel - up * Vector3d.Dot(vel, up);
            Vector3d north = Vector3d.Exclude(up, b.transform.up).normalized, east = Vector3d.Cross(up, north).normalized;
            double hdg = (Math.Atan2(Vector3d.Dot(vh, east), Vector3d.Dot(vh, north)) * 180 / Math.PI + 360) % 360;
            double brg;
            double ang = GreatCircle(v.latitude, v.longitude, siteLat, siteLon, out brg);
            double rgo = ang * b.Radius;                                            // m do lotniska po powierzchni
            double taemDist = TaemDist;
            if (s1k1 && rwySet) S1k1EntryTarget(v, ref rgo, ref brg, ref taemDist);
            double dpsi = ((brg - hdg + 540) % 360) - 180;                          // + = lotnisko na prawo

            double cl = FarCall("ActiveVesselLiftCoeff"), cd = FarCall("ActiveVesselDragCoeff");
            if (!double.IsNaN(cl) && !double.IsNaN(cd) && cd > 1e-4 && v.dynamicPressurekPa > 0.3)
            { ldF += (Math.Max(0.2, Math.Min(6, cl / cd)) - ldF) * 0.05; ldSeen = true; }
            else if (double.IsNaN(cl) && v.dynamicPressurekPa > 0.3)
            {
                // bez FAR: L/D z przyspieszenia aerodynamicznego (przyspieszenie − grawitacja), rozłożonego na oś prędkości
                Vector3d aAero = v.acceleration - FlightGlobals.getGeeForceAtPosition(v.CoMD);
                Vector3d vn = vel / V;
                double drag = -Vector3d.Dot(aAero, vn);
                double lift = (aAero + vn * drag).magnitude;
                if (drag > 0.5) { ldF += (Math.Max(0.2, Math.Min(6, lift / drag)) - ldF) * 0.02; ldSeen = true; }
                if (drag > 0.5) { double bm = v.dynamicPressurekPa * 1000 / drag; betaMeas = double.IsNaN(betaMeas) ? bm : betaMeas + (bm - betaMeas) * 0.02; }
            }
            double r = pos.magnitude, g = b.gravParameter / (r * r);
            double e = Math.Min(0.999, V * V / (g * r));
            double kR = r / 2 * Math.Log(1 / (1 - e));                              // zasięg przy L/D = 1, σ = 0
            // Doskonałość zmienia się z prędkością (program α(M)): ~0,35 przy 39°, ~1,3 przy 18°, ~1,7 przy 10°
            // (pomiar z lotu 2026-11-19 20:05). Zamiast stałej L/D całkujemy zasięg po prędkości z tablicą,
            // przeskalowaną bieżącym pomiarem (ldF / tablica przy obecnej prędkości).
            double calib = ldSeen ? Math.Max(0.3, Math.Min(2.5, ldF / LdTable(V))) : 1.0;
            VehicleProfile vpE = VehicleProfile.Current;
            // 1.71.3: tabela doskonałości z profilu (zmierzona dla tego statku) – pomiar bieżący tylko lekko ją poprawia
            if (vpE.entLdOwn) calib = Math.Max(0.85, Math.Min(1.2, calib));
            double rMax;
            if (vpE.entBetaX != null)
            {
                // 1.71.3: zasięg całkowaniem toru (L/D i współczynnik balistyczny z profilu, grawitacja, prędkość orbitalna, gęstość
                // atmosfery). Wzór równowagowy zaniżał zasięg na dużej wysokości: MiG-105 27.12 15:10 – od 96 km wzór ~3300 km,
                // przeleciał ~3830 km. Model tools/entry_model/traj.py odtwarza ten lot w 1–2 % (od 120 / 96 / 74 km).
                if (Planetarium.GetUniversalTime() > trajNextUT || double.IsNaN(trajCache))
                {
                    trajNextUT = Planetarium.GetUniversalTime() + 1.0;
                    double bk = 1.0, bt = vpE.EntryBeta(V);
                    if (!double.IsNaN(betaMeas) && v.dynamicPressurekPa > 0.3 && bt > 0) bk = Math.Max(0.7, Math.Min(1.4, betaMeas / bt));
                    trajCache = TrajRange(v, calib, bk);
                }
                rMax = trajCache;
            }
            else rMax = RangeIntegral(V, r, g) * calib;
            double rgoEff = Math.Max(0, rgo - taemDist);
            double cosS = rMax > 1 ? rgoEff / rMax : (rgoEff > 0 ? 2 : 0);

            double mag;
            string note = "";
            if (v.dynamicPressurekPa < 0.05) { mag = 0; note = "za rzadkie powietrze"; }
            else if (V <= TaemV) { mag = 0; note = "TAEM – kurs na lotnisko"; cosS = 1; }
            else if (cosS >= 1) { mag = 0; note = "ZA MAŁO ENERGII – lecę bez przechylenia"; }
            else mag = Math.Acos(Math.Max(0, cosS)) * 180 / Math.PI;
            mag = Math.Min(mag, 80);

            // strona przechylenia: w stronę lotniska; przerzut, gdy błąd kursu przekroczy próg (zawęża się z prędkością)
            double dead = V > 4000 ? 12 : V > 2000 ? 8 : 5;
            double side = Math.Sign(bankCmd);
            if (side == 0 || Math.Abs(bankCmd) < 3) side = dpsi >= 0 ? 1 : -1;
            else if (side > 0 && dpsi < -dead) side = -1;
            else if (side < 0 && dpsi > dead) side = 1;
            // Wyrównanie kursu: gdy lotnisko ucieka w bok (duży błąd kursu przy małej odległości), kurs ma pierwszeństwo
            // przed zasięgiem – inaczej Buran przelatuje obok lotniska z wystarczającą energią, ale w złą stronę.
            double headLimit = V < 3000 ? 20 : V < 5000 ? 30 : 45;
            if (v.dynamicPressurekPa >= 0.05 && (Math.Abs(dpsi) > headLimit || V < 1500 || (s1k1 && creOn)))
            {
                if (s1k1 && creOn)
                {
                    // na ЦРЭ: stałe przechylenie w stronę obiegu (~30°) + poprawka kursu, do 50° (1K1: do 50° na ЦРЭ)
                    mag = Math.Min(50, Math.Max(0, Math.Abs(dpsi) * 1.5 + ((dpsi > 0) == (s1k1CreSide > 0) ? 30 : 0)));
                    note = "ЦРЭ – rozpraszanie energii";
                }
                else
                {
                    mag = Math.Max(mag, Math.Min(V < 1500 ? 45 : 60, Math.Abs(dpsi) * 1.5));
                    note = note.StartsWith("ZA MAŁO") ? note + ", wyrównuję kurs" : "wyrównuję kurs";
                }
                side = dpsi >= 0 ? 1 : -1;
            }
            // Za mało energii przy dużej prędkości: zmniejsz kąt natarcia (większa doskonałość) – do 12° mniej, min. 22°.
            aoaBias = 0;
            if (cosS > 1 && V > 1500 && v.dynamicPressurekPa >= 0.05)
                aoaBias = (float)Math.Min(18, (cosS - 1) * 40);
            // Duży nadmiar energii (lot 2026-11-19 18:25: Buran przeleciał nad lotniskiem z prędkością naddźwiękową
            // mimo przechylenia 70°): większy kąt natarcia = większy opór, do +8° (maks. 45°).
            else if (cosS < 0.6 && V > 1500 && v.dynamicPressurekPa >= 0.05)
                aoaBias = -(float)Math.Min(8, (0.6 - cosS) * 25);
            // 1.71.3: bez zmierzonej doskonałości (q < 0,3 kPa) nie wytracam energii – ani przechyleniem, ani większym kątem natarcia.
            // MiG-105 27.12 15:10: zasięg z tablicy Burana (L/D 0,8, prawdziwa 0,35) – 150 s przechylenia 60–70° i α +3° na
            // „nadmiar”, którego nie było; po pomiarze zabrakło ~120 km, a lądowanie wypadło ~100 km od lotniska.
            if (!ldSeen && mag > 0 && note.Length == 0) { mag = 0; note = "czekam na pomiar L/D – bez przechylenia"; }
            if (!ldSeen && aoaBias < 0) aoaBias = 0;
            // Mała prędkość równoważna nisko: przechylenie zabiera nośność – ograniczamy je, żeby nie przeciągnąć
            double easG = Math.Sqrt(2 * v.dynamicPressurekPa * 1000 / 1.225);
            double vStG = VehicleProfile.Current.StallEas(v.totalMass);
            gEas = easG; gVst = vStG; hudRMax = rMax; hudDpsi = dpsi; hudCos = cosS;
            // tylko przy małym Machu (< ~2,5) – wyżej kąt natarcia trzyma sterowanie, a przechylenie jest potrzebne do
            // wytracania energii i skrętu (lot 10:11: na 46 km przy M 4,5 EAS 53 m/s wyłączył przechylenie nad lotniskiem)
            if (V < 800 && easG < 1.7 * vStG)
            {
                mag = Math.Min(mag, easG < 1.4 * vStG ? 0 : (s1k1 && easG >= 1.5 * vStG) ? 45 : 20);   // 1K1: do 45° (ЦРЭ, R 25 km przy ~500 m/s)
                note += (note.Length > 0 ? ", " : "") + "mała prędkość – ograniczam przechylenie";
            }
            double target = side * mag;
            double dt = TimeWarp.fixedDeltaTime;
            bankCmd += Math.Max(-8 * dt, Math.Min(8 * dt, target - bankCmd));     // max 8°/s – przerzut trwa kilkanaście s

            // samokalibracja znaku przechylenia (nie wiemy na pewno, w którą stronę MechJeb liczy „roll”):
            // po 15 s z przechyleniem > 25° kurs musi iść w stronę przechylenia, inaczej odwracamy znak.
            if (!calDone)
            {
                if (Math.Abs(bankCmd) > 25 && attError < 10 && v.dynamicPressurekPa > 2)
                {
                    if (calStart < 0) { calStart = Planetarium.GetUniversalTime(); calHdg0 = hdg; calBank = Math.Sign(bankCmd); }
                    else if (Math.Sign(bankCmd) != calBank) calStart = -1;
                    else if (Planetarium.GetUniversalTime() - calStart > 15)
                    {
                        double turn = ((hdg - calHdg0 + 540) % 360) - 180;
                        if (Math.Abs(turn) > 0.5)
                        {
                            calDone = true;
                            if (Math.Sign(turn) != calBank) { rollSign = -rollSign; FlightLogger.Event("Wejście: odwrócono znak przechylenia (kalibracja)"); }
                            else FlightLogger.Event("Wejście: znak przechylenia potwierdzony");
                        }
                        calStart = -1;
                    }
                }
                else calStart = -1;
            }

            EntryInfo = (aoaBias > 0.5f ? "kąt natarcia −" + aoaBias.ToString("F0", Inv) + "° (oszczędzam energię), " : aoaBias < -0.5f ? "kąt natarcia +" + (-aoaBias).ToString("F0", Inv) + "° (wytracam nadmiar), " : "") + "do lotniska " + (rgo / 1000).ToString("F0", Inv) + " km, zasięg bez przechylenia " + (rMax / 1000).ToString("F0", Inv) +
                        " km, L/D " + ldF.ToString("F2", Inv) + ", przechylenie " + bankCmd.ToString("F0", Inv) + "°, błąd kursu " + dpsi.ToString("F0", Inv) + "°" +
                        (note.Length > 0 ? " – " + note : "");
            if (Planetarium.GetUniversalTime() > nextGLog)
            {
                nextGLog = Planetarium.GetUniversalTime() + 10;
                FlightLogger.Event("Wejście: " + EntryInfo);
            }
        }

        private bool AnyEngineLit()
        {
            foreach (Part p in vessel.parts)
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited && !e.flameout) return true;
            return false;
        }

        private double nextClimbLog, insTarget = 200000; private bool insDone;

        /// <summary>1.71.3: przyspieszenie pionowe liniowe w czasie a_v = A + B·t, takie że po t_go = (v_kołowa − v_pozioma)/a prędkość
        /// pionowa = 0 i wysokość = cel; sinθ = (A + g − v_poz²/r)/a, |sinθ| ≤ 0,95; kurs = kurs prędkości orbitalnej. Jak tools/gsr_model/insert.py.</summary>
        private void InsertGuidance()
        {
            CelestialBody b = vessel.mainBody;
            Vector3d upv = (vessel.CoMD - b.position).normalized, ov = vessel.obt_velocity;
            double r = (vessel.CoMD - b.position).magnitude, vr = Vector3d.Dot(ov, upv);
            Vector3d hv = ov - vr * upv; double vt = hv.magnitude;
            Vector3d north = Vector3d.Exclude(upv, b.transform.up).normalized, east = Vector3d.Cross(upv, north).normalized;
            double hdg = (Math.Atan2(Vector3d.Dot(hv, east), Vector3d.Dot(hv, north)) * 180 / Math.PI + 360) % 360;
            double thrust = EngineThrustKN() * 1000, m = vessel.GetTotalMass() * 1000;
            Orbit o = vessel.orbit;
            if (!insDone && o != null && o.PeA >= insTarget - 15000)
            {
                insDone = true; FlightInputHandler.state.mainThrottle = 0f; vessel.ctrlState.mainThrottle = 0f;
                FlightLogger.Event("Wejście na orbitę: wyłączenie – orbita " + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km, " + o.inclination.ToString("F1", Inv) + "°");
                ScreenMessages.PostScreenMessage("Na orbicie: " + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km", 8f, ScreenMessageStyle.UPPER_CENTER);
            }
            double pitch = 0;
            if (!insDone && thrust > 1 && m > 1)
            {
                double a = thrust / m, gm = b.gravParameter, vc = Math.Sqrt(gm / r);
                double tgo = Math.Max(1.0, (vc - vt) / a), dh = insTarget - (r - b.Radius);
                double B = (vr * tgo / 2 - dh) * 12 / (tgo * tgo * tgo), A = -(vr + B * tgo * tgo / 2) / tgo;
                double s = Math.Max(-0.95, Math.Min(0.95, (A + gm / (r * r) - vt * vt / r) / a));
                pitch = Math.Asin(s) * 180 / Math.PI;
                if (Planetarium.GetUniversalTime() > nextClimbLog)
                {
                    nextClimbLog = Planetarium.GetUniversalTime() + 10;
                    FlightLogger.Event("Wejście na orbitę: nos " + pitch.ToString("F1", Inv) + "°, h " + ((r - b.Radius) / 1000).ToString("F1", Inv) + " km, v pion " + vr.ToString("F0", Inv) +
                        " m/s, v poz " + vt.ToString("F0", Inv) + " / " + vc.ToString("F0", Inv) + ", t_go " + tgo.ToString("F0", Inv) + " s, orbita " + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km");
                }
            }
            holdPitch = pitch; holdHeading = hdg;
        }
        private void HoldAttitude()
        {
            if (holdMode == Hold.Climb)
            {
                // kąt toru i kurs względem powierzchni; nos = min(najwyżej, tor + q·α/q), zmiana ≤ 2°/s
                Vector3d upv = (vessel.CoMD - vessel.mainBody.position).normalized, sv = vessel.srf_velocity;
                double V = Math.Max(1, sv.magnitude), gam = Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(sv, upv) / V))) * 180 / Math.PI;
                Vector3d north = Vector3d.Exclude(upv, vessel.mainBody.transform.up).normalized, east = Vector3d.Cross(upv, north).normalized;
                double hdgV = (Math.Atan2(Vector3d.Dot(sv, east), Vector3d.Dot(sv, north)) * 180 / Math.PI + 360) % 360;
                double qPa = Math.Max(1, vessel.dynamicPressurekPa * 1000);
                double want = Math.Min(climbMax, gam + climbQa / qPa * 180 / Math.PI);
                if (double.IsNaN(climbCmd)) climbCmd = gam;
                double stp = 2.0 * TimeWarp.fixedDeltaTime;
                climbCmd += Math.Max(-stp, Math.Min(stp, want - climbCmd));
                holdPitch = climbCmd; holdHeading = hdgV;
                if (Planetarium.GetUniversalTime() > nextClimbLog)
                {
                    nextClimbLog = Planetarium.GetUniversalTime() + 5;
                    FlightLogger.Event("Wznoszenie z powietrza: nos " + climbCmd.ToString("F1", Inv) + "°, tor " + gam.ToString("F1", Inv) + "°, α " + (climbCmd - gam).ToString("F1", Inv) + "°, q " + (qPa / 1000).ToString("F1", Inv) + " kPa, h " + (vessel.altitude / 1000).ToString("F1", Inv) + " km, V " + V.ToString("F0", Inv) + " m/s");
                }
            }
            if (holdMode == Hold.Insert) InsertGuidance();
            if (holdMode == Hold.SrfVel && entryGuide)
            {
                try { EntryGuidance(); } catch (Exception e) { EntryInfo = "błąd naprowadzania: " + e.Message; }
                // zmiana kąta natarcia płynnie, 1°/s (skok 35°→25° przy dużym ciśnieniu dynamicznym wytrącał Burana)
                if (aoaByMach) gAoa = AoAForMach(vessel.mach);
                float step = 1.0f * TimeWarp.fixedDeltaTime;
                float aoaTarget = aoaBias < 0 ? Mathf.Min(45f, gAoa - aoaBias) : gAoa > 18 ? Mathf.Max(18f, gAoa - aoaBias) : gAoa;
                // Ochrona prędkości nisko (lot 2026-11-19 21:20: przy M 2→1 na 27→21 km Buran trzymał α 10°, prędkość
                // równoważna spadła do prędkości przeciągnięcia i wpadł w korkociąg). Poniżej 1,8× prędkości przeciągnięcia
                // zmniejszamy kąt natarcia (do 3°) – nos idzie w dół, Buran schodzi stromiej i nabiera prędkości.
                if (vessel.srfSpeed < 800 && gEas > 0 && gEas < 1.8 * gVst)
                {
                    float cut = (float)Math.Min(1.0, (1.8 * gVst - gEas) / (0.5 * gVst));
                    aoaTarget = Mathf.Max(3f, aoaTarget - cut * 9f);
                    step = 3.0f * TimeWarp.fixedDeltaTime;
                }
                gAoaCmd += Mathf.Clamp(aoaTarget - gAoaCmd, -step, step);
                holdRot = Quaternion.AngleAxis(-(float)(bankCmd * rollSign), Vector3.forward) * Quaternion.AngleAxis(-gAoaCmd, Vector3.right) * Quaternion.AngleAxis(gYaw, Vector3.up);
            }
            object core = Core();
            if (core == null) return;
            object att = Module(core, "MechJebModuleAttitudeController");
            if (att == null) return;
            object pool = Users(att);
            if (pool != null) PoolCall(pool, "Add");
            Type refType = att.GetType().Assembly.GetType("MuMech.AttitudeReference");
            foreach (MethodInfo m in att.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (m.Name != "attitudeTo") continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length < 3) continue;
                object[] args = null;
                if ((holdMode == Hold.SurfaceNorth || holdMode == Hold.Climb || holdMode == Hold.Insert) && ps.Length >= 4 && ps[0].ParameterType == typeof(double) && ps[1].ParameterType == typeof(double) && ps[2].ParameterType == typeof(double))
                {
                    args = new object[ps.Length];
                    args[0] = holdHeading; args[1] = holdPitch; args[2] = 0.0; args[3] = this;
                    for (int i = 4; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (object)true;
                    // 1.71.3: przy własnym naprowadzaniu II stopnia przechylenie wolne – jeden RD-II nim nie steruje, a trzymanie 0°
                    // samym RCS dawało drganie odchylenia i przechylenia od ±1 do ±1 i 0,23 jedn./s monopropelentu (lot 27.12 14:36)
                    if (holdMode == Hold.Insert) for (int i = 4; i < ps.Length; i++) if (ps[i].Name == "AxisCtrlRoll") args[i] = false;
                }
                else if (holdMode == Hold.Inertial && ps.Length == 3 && ps[0].ParameterType == typeof(Vector3d) && refType != null)
                {
                    // kierunek w świecie → układ ORBIT MechJeba (LookRotation(prędkość orbitalna, góra)): z = prograde, y = „góra”, x = góra × prograde
                    Vector3d fwd = vessel.obt_velocity.normalized, upv = (vessel.CoMD - vessel.mainBody.position).normalized;
                    Vector3d yAx = Vector3d.Exclude(fwd, upv).normalized, xAx = Vector3d.Cross(yAx, fwd);
                    Vector3d loc = new Vector3d(Vector3d.Dot(holdDir, xAx), Vector3d.Dot(holdDir, yAx), Vector3d.Dot(holdDir, fwd));
                    args = new object[] { loc, Enum.Parse(refType, "ORBIT"), this };
                }
                else if (holdMode == Hold.Orbit && ps.Length == 3 && ps[0].ParameterType == typeof(Vector3d) && refType != null)
                {
                    args = new object[] { holdDir, Enum.Parse(refType, "ORBIT"), this };
                }
                else if (holdMode == Hold.SrfVel && ps[0].ParameterType.Name == "QuaternionD" && refType != null)
                {
                    object q = Activator.CreateInstance(ps[0].ParameterType, (double)holdRot.x, (double)holdRot.y, (double)holdRot.z, (double)holdRot.w);
                    args = new object[ps.Length];
                    args[0] = q; args[1] = Enum.Parse(refType, "SURFACE_VELOCITY"); args[2] = this;
                    for (int i = 3; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (object)true;
                }
                if (args == null) continue;
                m.Invoke(att, args);
                MethodInfo err = att.GetType().GetMethod("attitudeAngleFromTarget", Type.EmptyTypes);
                if (err != null) try { attError = (double)err.Invoke(att, null); } catch { }
                return;
            }
        }

        private void ReleaseAttitude()
        {
            entryGuide = false; EntryInfo = "";
            if (!holdAttitude) return;
            holdAttitude = false;
            try
            {
                object core = Core();
                object att = core != null ? Module(core, "MechJebModuleAttitudeController") : null;
                object pool = att != null ? Users(att) : null;
                if (pool != null) PoolCall(pool, "Remove");
            }
            catch { }
        }
    }
}
