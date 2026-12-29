using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: manewry orbitalne (orbittarget), odejście od rdzenia po odłączeniu, wykonanie impulsów.</summary>
    public partial class FlightProgramRunner
    {
        // ------------------------------------------------------------------ manewr orbitalny „orbittarget = pe ap inc”
        // Ustawia orbitę o zadanym perygeum, apogeum [km] i nachyleniu [°] (węzeł dowolny) z dowolnej orbity zamkniętej.
        // Liczy dwa warianty i wybiera tańszy w Δv:
        //  A) bezpośredni: zmiana płaszczyzny w węźle (przejście przez równik) + Hohmann (apogeum w perygeum, perygeum w apogeum),
        //     przy podnoszeniu orbity najpierw kształt (płaszczyzna na wyższej orbicie = taniej), przy obniżaniu odwrotnie;
        //  B) dwueliptyczny: w węźle podniesienie apogeum na R (apogeum wypada w drugim węźle), tam – przy małej prędkości –
        //     zmiana płaszczyzny razem z ustawieniem perygeum, potem w perygeum obniżenie apogeum. Przy dużej zmianie
        //     nachylenia (np. 0° → 51,6°) wyraźnie taniej, ale trwa dłużej (R dobierane tak, by całość < 3 doby).
        // Impulsy wektorowe w pętli zamkniętej: co klatkę liczymy prędkość docelową w bieżącym punkcie, nos na Δv,
        // przepustnica maleje przy końcówce, koniec przy |Δv| < 0,3 m/s. Bez cheatu sprawdzamy, czy starczy paliwa.
        private enum MPh { None, WaitNodePlane, BurnPlane, WaitPeA, BurnA, WaitApP, BurnP, WaitNodeRaise, BurnRaise, WaitApoCombo, BurnCombo, WaitPeLower, BurnLower, WaitApRaiseAp, BurnApRaiseAp, Done }
        private MPh mph = MPh.None;
        private string pendingProgram;
        private readonly List<MPh> mplan = new List<MPh>();
        private int mIdx;
        private double mComboRa, mPe, mAp, mInc, mRhi, mBurnUT = double.NaN, mLastDv = double.MaxValue, mWarpedFor = double.NaN;
        private bool mBi;
        public string ManeuverInfo = "";

        private double Mu { get { return vessel.mainBody.gravParameter; } }
        private double AccelNow() { double t = EngineThrustKN(); return t > 1 ? t / vessel.totalMass : 2.0; }
        private static double IncDv(double v, double di) { return 2 * v * Math.Sin(Math.Abs(di) * Math.PI / 360); }

        private void StartManeuver(double peKm, double apKm, double incDeg)
        {
            CelestialBody b = vessel.mainBody; Orbit o = vessel.orbit;
            if (apKm < peKm) { double t = apKm; apKm = peKm; peKm = t; }
            mPe = peKm; mAp = apKm; mInc = incDeg; mEnginesChecked = false;
            double R = b.Radius, r0 = o.semiMajorAxis, rt = R + 0.5 * (peKm + apKm) * 1000;
            double di = incDeg - o.inclination;
            // Δv wariantu A (przybliżenie orbit kołowych)
            double vt = Math.Sqrt(Mu / rt), v0 = Math.Sqrt(Mu / r0);
            double at = 0.5 * (r0 + rt);
            double hoh = Math.Abs(Math.Sqrt(Mu * (2 / r0 - 1 / at)) - v0) + Math.Abs(vt - Math.Sqrt(Mu * (2 / rt - 1 / at)));
            double planeA = IncDv(Math.Min(v0, vt), di);
            double dvA = hoh + planeA;
            // wariant B: najlepsze R przy limicie czasu ~3 doby
            double dvB = double.MaxValue, bestR = 0;
            if (Math.Abs(di) > 5)
                for (double Rhi = Math.Max(r0, rt) * 1.5; Rhi < 400e6; Rhi *= 1.15)
                {
                    double a1 = 0.5 * (r0 + Rhi), a2 = 0.5 * (rt + Rhi);
                    double period = Math.PI * (Math.Sqrt(a1 * a1 * a1 / Mu) + Math.Sqrt(a2 * a2 * a2 / Mu));
                    if (period > 3 * 86400) break;
                    if (Rhi > b.sphereOfInfluence * 0.5) break;
                    double dv1 = Math.Sqrt(Mu * (2 / r0 - 1 / a1)) - v0;
                    double va1 = Math.Sqrt(Mu * (2 / Rhi - 1 / a1)), va2 = Math.Sqrt(Mu * (2 / Rhi - 1 / a2));
                    double dv2 = Math.Sqrt(va1 * va1 + va2 * va2 - 2 * va1 * va2 * Math.Cos(di * Math.PI / 180));
                    double dv3 = Math.Sqrt(Mu * (2 / rt - 1 / a2)) - vt;
                    double tot = dv1 + dv2 + dv3;
                    if (tot < dvB) { dvB = tot; bestR = Rhi; }
                }
            mBi = dvB < dvA * 0.97;
            mRhi = bestR;
            double need = mBi ? dvB : dvA;
            mplan.Clear();
            // Tor suborbitalny (perygeum w atmosferze, np. po Energii −11 × 154 km): jak w 1K1 – ОДУ-1 w apogeum
            // podnosi drugą stronę orbity do apogeum docelowego, ОДУ-2 w nowym apogeum podnosi perygeum.
            double atmTop = b.atmosphere ? b.atmosphereDepth : 0;
            if (o.PeA < atmTop && o.ApA > atmTop)
            {
                mBi = false;
                // 1.47.3: już za apogeum – bez czekania na węzeł (płaszczyznę poprawi później spotkanie/korekta)
                bool pastAp = vessel.verticalSpeed < 0 || o.timeToAp > 0.5 * o.period;
                if (Math.Abs(di) > 0.05 && !pastAp) mplan.Add(MPh.WaitNodePlane);
                mplan.Add(MPh.WaitApRaiseAp); mplan.Add(MPh.WaitApP); mplan.Add(MPh.Done);
                mIdx = 0; mph = mplan[0]; mBurnUT = double.NaN; mWarpedFor = double.NaN;
                ManeuverInfo = "z toru suborbitalnego: ОДУ-1 w apogeum (apogeum → " + apKm.ToString("F0", Inv) + " km), ОДУ-2 w nowym apogeum (perygeum → " + peKm.ToString("F0", Inv) + " km)";
                FlightLogger.Event("Manewr orbitalny: cel " + peKm.ToString("F0", Inv) + "×" + apKm.ToString("F0", Inv) + " km – " + ManeuverInfo);
                return;
            }
            if (mBi) { mplan.Add(MPh.WaitNodeRaise); mplan.Add(MPh.WaitApoCombo); mplan.Add(MPh.WaitPeLower); }
            else
            {
                bool plane = Math.Abs(di) > 0.05;
                bool higher = rt > r0;
                if (plane && !higher) mplan.Add(MPh.WaitNodePlane);
                mplan.Add(MPh.WaitPeA); mplan.Add(MPh.WaitApP);
                if (plane && higher) mplan.Add(MPh.WaitNodePlane);
            }
            mplan.Add(MPh.Done);
            mIdx = 0; mph = mplan[0]; mBurnUT = double.NaN; mWarpedFor = double.NaN;
            double have = 0;
            try { if (vessel == FlightGlobals.ActiveVessel) StockDeltaV.TotalVac(out have); else { VesselDeltaV vd = vessel.VesselDeltaV; if (vd != null) have = vd.TotalDeltaVVac; } } catch { }
            bool cheat = CheatOptions.InfinitePropellant;
            ManeuverInfo = (mBi ? "dwueliptyczny przez " + ((mRhi - R) / 1000).ToString("F0", Inv) + " km" : "bezpośredni") +
                           ", Δv ≈ " + need.ToString("F0", Inv) + " m/s (A " + dvA.ToString("F0", Inv) + (dvB < 1e9 ? ", B " + dvB.ToString("F0", Inv) : "") + "), zmiana nachylenia " + di.ToString("F1", Inv) + "°" +
                           (cheat ? ", paliwo nieskończone (cheat)" : ", w zbiornikach " + have.ToString("F0", Inv) + " m/s");
            FlightLogger.Event("Manewr orbitalny: cel " + peKm.ToString("F0", Inv) + "×" + apKm.ToString("F0", Inv) + " km, " + incDeg.ToString("F1", Inv) + "° – " + ManeuverInfo);
            if (!cheat && have > 1 && need > have * 0.98)
            {
                ManeuverInfo = "ZA MAŁO PALIWA: potrzeba ~" + need.ToString("F0", Inv) + " m/s, jest " + have.ToString("F0", Inv) + " m/s (Buran ma tylko ODU; większą zmianę nachylenia zrób z cheatem paliwa albo HyperEdit)";
                FlightLogger.Event("Manewr orbitalny: " + ManeuverInfo);
                mph = MPh.Done;
            }
        }

        private void NextManeuverPhase()
        {
            FlightInputHandler.state.mainThrottle = 0f;
            mIdx++; mph = mIdx < mplan.Count ? mplan[mIdx] : MPh.Done; mBurnUT = double.NaN; mWarpedFor = double.NaN; mLastDv = double.MaxValue;
            if (mph == MPh.Done) { FlightLogger.Event("Manewr orbitalny: gotowe – " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + "×" + (vessel.orbit.ApA / 1000).ToString("F0", Inv) + " km, nachylenie " + vessel.orbit.inclination.ToString("F2", Inv) + "°"); holdDir = Vector3d.back; holdMode = Hold.Orbit; }
        }

        /// <summary>Najbliższe przejście przez równik (węzeł) po chwili t0.</summary>
        private double NextNodeUT(double t0)
        {
            Orbit o = vessel.orbit; CelestialBody b = vessel.mainBody;
            Vector3d ax = b.transform.up;
            double step = Math.Max(5, o.period / 720), prev = Vector3d.Dot(o.getPositionAtUT(t0) - b.position, ax);
            for (double t = t0 + step; t < t0 + o.period + step; t += step)
            {
                double z = Vector3d.Dot(o.getPositionAtUT(t) - b.position, ax);
                if (Math.Sign(z) != Math.Sign(prev))
                {
                    double lo = t - step, hi = t;
                    for (int i = 0; i < 30; i++) { double m = 0.5 * (lo + hi); if (Math.Sign(Vector3d.Dot(o.getPositionAtUT(m) - b.position, ax)) == Math.Sign(prev)) lo = m; else hi = m; }
                    return hi;
                }
                prev = z;
            }
            return t0;   // orbita równikowa – każdy punkt jest węzłem
        }

        /// <summary>Prędkość docelowa (świat) w bieżącym punkcie: pozioma składowa o długości vh pod kursem dla nachylenia mInc, pionowa vz.</summary>
        private Vector3d TargetVel(double vh, double vz)
        {
            CelestialBody b = vessel.mainBody;
            Vector3d up = (vessel.CoMD - b.position).normalized, ax = b.transform.up;
            Vector3d north = Vector3d.Exclude(up, ax).normalized, east = Vector3d.Cross(up, north).normalized;
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(up, ax))));
            double s = Math.Cos(mInc * Math.PI / 180) / Math.Max(1e-6, Math.Cos(lat));
            double psi = Math.Asin(Math.Max(-1, Math.Min(1, s)));            // kurs (od północy) dla ruchu „na wschód”
            Vector3d v = vessel.obt_velocity; Vector3d vhNow = v - up * Vector3d.Dot(v, up);
            double curHdg = Math.Atan2(Vector3d.Dot(vhNow, east), Vector3d.Dot(vhNow, north));
            double h1 = psi, h2 = Math.PI - psi;                               // wznoszący / zstępujący
            if (mInc > 90) { h1 = -psi; h2 = Math.PI + psi; }
            double d1 = Math.Abs(Math.IEEERemainder(h1 - curHdg, 2 * Math.PI)), d2 = Math.Abs(Math.IEEERemainder(h2 - curHdg, 2 * Math.PI));
            double h = d1 <= d2 ? h1 : h2;
            return (north * Math.Cos(h) + east * Math.Sin(h)) * vh + up * vz;
        }

        // ------------------------------------------------------------------ odejście od rdzenia po odłączeniu
        // Lot 24.11 11:03: Buran odłączony od rdzenia (T+438), oba lecą obok siebie prawie bez prędkości względnej,
        // manewr ОДУ-1 włączył warp „na szynach” do apogeum. Na szynach KSP nie liczy zderzeń, a przy wyjściu z warpa
        // (T+722,7) oba statki „rozpakowały się” stykając się – wybuch, 6 części oderwanych, obroty 90°/s.
        // Teraz, jak w prawdziwym locie (Buran odszedł od bloku Ц silnikami orientacji): dopóki jakiś statek jest
        // bliżej niż SepSafeDist – trzymamy bieżące położenie (żadnych obrotów skrzydłem/ogonem w rdzeń), RCS pcha nas
        // w kierunku „od niego” do prędkości rozejścia SepOpenSpeed, a warp jest zablokowany.
        public static double SepSafeDist { get { return Tun.D("sep.safeDist"); } }
        public static double SepOpenSpeed { get { return Tun.D("sep.openSpeed"); } }   // 1.40.2: 150 → 50 m (symulacja: po 50 m prędkość rozejścia dalej rośnie odstęp – w ОДУ-1 ≥ 337 m tak samo jak przy 150 m)
        private bool sepOn, warpAfterSep; private Vessel sepVessel, sepFbwVessel; private Vector3d sepHold; private double sepStart, sepD0;
        public string SeparationInfo = "";

        /// <summary>Najbliższy inny statek w zasięgu fizyki (m); +∞, gdy brak.</summary>
        private double NearestNeighbour(out double dist, out Vessel near)
        {
            dist = double.PositiveInfinity; near = null;
            if (vessel == null) return dist;
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
            {
                if (o == null || o == vessel || o.packed && !o.loaded) continue;
                // 1.77: drobne odłamki (pierścień separatora, osłonki) pomijamy – < 0,5 t i < 3 % naszej masy. Lot N1 29.12:
                // pierścień „Separator.1p5” (0,08 t) 7 m od LK zatrzymał lądowanie i warp na „odejście” (RCS go nie odsunie).
                double om = o.loaded ? o.GetTotalMass() : o.totalMass;
                if (om < 0.5 && om < 0.03 * vessel.GetTotalMass()) continue;
                // 1.78.4: na powierzchni nie przeszkadza – odłamek stojący na gruncie (nogi LK = stół startowy) blokował warp
                // MechJeba przed startem z Księżyca (lot 29.12 04:29: „Warp zatrzymany – obok LK-3 Debris 1 m” co klatkę).
                if (o.Landed && vessel.Landed) continue;
                double d = (o.CoMD - vessel.CoMD).magnitude;
                if (d < dist) { dist = d; near = o; }
            }
            return dist;
        }

        /// <summary>Prędkość rozejścia z innym statkiem: (v_my − v_on) wzdłuż kierunku „od niego” [m/s].</summary>
        private double OpeningSpeed(Vessel o, out Vector3d away)
        {
            away = PushDir(o);
            return Vector3d.Dot(vessel.obt_velocity - o.obt_velocity, away);
        }

        // Lot 24.11 12:05: odejście 150 m „po prostu od rdzenia” zostawiło rdzeń prawie na linii lotu; ОДУ-1 (wzdłuż
        // prędkości) poprowadził Burana prosto na niego (zbliżanie 8 m/s przy 150 m). Teraz odchodzimy W BOK od kierunku
        // lotu (składowa „od rdzenia” prostopadła do prędkości), a manewr czeka, aż odsunięcie w bok ≥ SepLateral.
        public static double SepLateral { get { return Tun.D("sep.lateral"); } }
        private double sepFarDist { get { return Tun.D("sep.far"); } }
        private Vector3d PushDir(Vessel o)
        {
            Vector3d rel = vessel.CoMD - o.CoMD, vdir = vessel.obt_velocity.normalized;
            Vector3d side = Vector3d.Exclude(vdir, rel);
            if (side.magnitude > 0.3 * rel.magnitude && side.magnitude > 1) return side.normalized;
            // rdzeń prawie dokładnie przed/za nami: w górę (od Ziemi) albo w dół – w stronę, w którą już jesteśmy od niego
            Vector3d upv = (vessel.CoMD - vessel.mainBody.position).normalized;
            Vector3d radial = Vector3d.Exclude(vdir, upv).normalized;
            return Vector3d.Dot(rel, radial) >= 0 ? radial : -radial;
        }

        /// <summary>Odległość od statku w kierunku prostopadłym do naszej prędkości [m].</summary>
        private double LateralDist(Vessel o)
        {
            return Vector3d.Exclude(vessel.obt_velocity.normalized, vessel.CoMD - o.CoMD).magnitude;
        }

        private static bool IsBurnPhase(MPh p)
        {
            return p == MPh.BurnPlane || p == MPh.BurnA || p == MPh.BurnP || p == MPh.BurnRaise || p == MPh.BurnCombo || p == MPh.BurnLower || p == MPh.BurnApRaiseAp;
        }

        // Lot 24.11 12:05: po odłączeniu (stage 2) silniki ОДУ (17D12, stage 1) nie były zapalone – „impuls” robiły tylko
        // silniki orientacji (~12 kN zamiast 2×86 kN). Przy pierwszym impulsie manewru: jeśli żaden silnik rakietowy nie
        // pracuje, zapal wszystkie nieodpalone silniki rakietowe (nie powietrzne) – na Buranie to właśnie ОДУ.
        private bool mEnginesChecked;
        private void EnsureBurnEngines()
        {
            if (mEnginesChecked || vessel == null) return;
            mEnginesChecked = true;
            var idle = new List<ModuleEngines>(); bool running = false;
            foreach (Part p in vessel.parts)
                foreach (PartModule pm in p.Modules)
                {
                    ModuleEngines e = pm as ModuleEngines;
                    // bez silników na paliwo stałe: na Sojuzie to silniki miękkiego lądowania kapsuły (odpalone na orbicie = strata)
                    if (e == null || e.propellants.Exists(pr => pr.name == "IntakeAir" || pr.name == "SolidFuel")) continue;
                    if (e.EngineIgnited && !e.flameout) running = true;
                    else if (!e.EngineIgnited) idle.Add(e);
                }
            if (running || idle.Count == 0) return;
            // 1.77: tylko silniki najbliższego stopnia (najwyższy inverseStage). Lot N1 28.12 18:18: po utracie Bloku V
            // zapaliło się wszystko naraz – NK-19 (Blok G), Blok D, RD-858 LK i silnik LOK; LOK palił w port dokujący (przegrzanie, rozpad).
            int top = int.MinValue; foreach (ModuleEngines e in idle) top = Math.Max(top, e.part.inverseStage);
            idle.RemoveAll(e => e.part.inverseStage != top);
            var names = new List<string>();
            foreach (ModuleEngines e in idle) { e.Activate(); names.Add(e.part.partInfo != null ? e.part.partInfo.title : e.part.name); }
            FlightLogger.Event("Manewr orbitalny: zapłon " + idle.Count + " siln. (" + string.Join(", ", names.ToArray()) + ")");
        }

        /// <summary>true = jeszcze odchodzimy od sąsiada (manewr czeka).</summary>
        private bool SeparationGuard()
        {
            if (vessel.situation != Vessel.Situations.ORBITING && vessel.situation != Vessel.Situations.SUB_ORBITAL) return false;
            double d; Vessel n;
            NearestNeighbour(out d, out n);
            double now = Planetarium.GetUniversalTime();
            double lat = n == null ? double.PositiveInfinity : LateralDist(n);
            // 1.43.3: dalej niż SepFarDist nic nam nie grozi – lot 26.11 15:11: Blok I 2,2 km z przodu na tej samej orbicie
            // (w bok < 40 m) znów włączył odchodzenie na RCS i zatrzymał warp.
            // 1.75: RCS za słabe na tę masę (lot N1 28.12: L3 + Blok V/G ~200 t, RCS tylko LOK) – po sep.stuckTime s bez zmiany
            // odległości (±2 m) dalej manewr; sąsiad stoi w miejscu, więc nic nie grozi (wcześniej program czekał 300 s bez warpa).
            bool stuck = sepOn && now - sepStart > Tun.D("sep.stuckTime") && Math.Abs(d - sepD0) < 2;
            // 1.77: ponad sep.safeDist i rozchodzimy się (≥ połowa sep.openSpeed) – odstęp już tylko rośnie, dalej manewr.
            // Lot N1 28.12 19:11: Blok V za L3 na linii lotu (w bok < 40 m), RCS dawał ~1 m/s – program czekał do 500 m / 300 s
            // z zablokowanym warpem, a przy wolnej fizyce (ciężki statek) to kilkanaście minut.
            Vector3d awq; bool diverging = n != null && d >= SepSafeDist && OpeningSpeed(n, out awq) >= 0.5 * SepOpenSpeed;
            if (n == null || d >= sepFarDist || (d >= SepSafeDist && lat >= SepLateral) || diverging || (sepOn && now - sepStart > Tun.D("sep.maxTime")) || stuck)
            {
                if (sepOn)
                {
                    FlightLogger.Event("Odejście od „" + (sepVessel != null ? sepVessel.vesselName : "?") + "”: " +
                                       (n == null ? "poza zasięgiem" : (stuck ? "RCS go nie odsuwa (za słabe na tę masę), " : diverging ? "oddala się, " : now - sepStart > 300 ? "limit czasu 300 s, " : "") + "odległość " + d.ToString("F0", Inv) + " m, w bok od kierunku lotu " + lat.ToString("F0", Inv) + " m") + " – dalej manewr");
                    EndSeparation();
                    if (warpAfterSep && !double.IsNaN(mBurnUT) && mBurnUT - now > 90) ProgWarpTo(mBurnUT - 60);
                    warpAfterSep = false;
                }
                return false;
            }
            if (!sepOn)
            {
                sepOn = true; sepVessel = n; sepStart = now; sepD0 = d;
                sepHold = (Vector3d)vessel.ReferenceTransform.up;          // nos tam, gdzie jest – bez obrotów przy rdzeniu
                vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
                if (sepFbwVessel != vessel) { if (sepFbwVessel != null) sepFbwVessel.OnFlyByWire -= SepFbw; vessel.OnFlyByWire += SepFbw; sepFbwVessel = vessel; }
                Vector3d aw0; double op0 = OpeningSpeed(n, out aw0);
                FlightLogger.Event("Odejście od „" + n.vesselName + "”: odległość " + d.ToString("F0", Inv) + " m, rozejście " + op0.ToString("F2", Inv) + " m/s – RCS od niego, warp zablokowany");
            }
            sepVessel = n;
            holdDir = sepHold; holdMode = Hold.Inertial; holdAttitude = true;
            FlightInputHandler.state.mainThrottle = 0f;
            Vector3d aw; double op = OpeningSpeed(n, out aw);
            SeparationInfo = "odejście od „" + n.vesselName + "”: " + d.ToString("F0", Inv) + " m (w bok " + lat.ToString("F0", Inv) + " m), " + op.ToString("F2", Inv) + " m/s";
            ManeuverInfo = SeparationInfo;
            return true;
        }

        // Ciąg RCS: wg ModuleRCS (Assembly-CSharp) inputLin = R·(X, Z, Y), dysza pali, gdy jej oś ma dodatni rzut na inputLin,
        // a siła działa PRZECIWNIE do osi dyszy ⇒ przyspieszenie statku ∝ −R·(X, Z, Y). Żeby przyspieszać wzdłuż „away”:
        // (X, Z, Y) = −R⁻¹·away.
        private void SepFbw(FlightCtrlState s)
        {
            if (!sepOn || sepVessel == null || vessel == null) return;
            Vector3d aw; double op = OpeningSpeed(sepVessel, out aw);
            if (op >= SepOpenSpeed) return;
            float k = (float)Math.Max(0.2, Math.Min(1.0, (SepOpenSpeed - op) / 0.3));
            Vector3 l = vessel.ReferenceTransform.InverseTransformDirection((Vector3)aw);
            Vector3 c = LinCmd(l) * k;
            s.X = c.x; s.Y = c.y; s.Z = c.z;
        }

        /// <summary>Wejście (X, Y, Z) w FlightCtrlState dające przyspieszenie wzdłuż wektora l (w układzie ReferenceTransform).</summary>
        public static Vector3 LinCmd(Vector3 l)
        {
            // inputLin = (X, Z, Y) = −l  ⇒  X = −l.x, Z = −l.y, Y = −l.z ; normujemy do największej składowej = 1
            float m = Mathf.Max(Mathf.Abs(l.x), Mathf.Max(Mathf.Abs(l.y), Mathf.Abs(l.z)));
            if (m < 1e-6f) return Vector3.zero;
            return new Vector3(-l.x / m, -l.z / m, -l.y / m);   // (X, Y, Z)
        }

        private void EndSeparation()
        {
            sepOn = false; sepVessel = null; SeparationInfo = "";
            if (sepFbwVessel != null) { sepFbwVessel.OnFlyByWire -= SepFbw; sepFbwVessel = null; }
        }

        /// <summary>Warp ręczny/inny przy statku obok – zatrzymaj, zanim do niego „wskoczymy” po wyjściu z warpa.</summary>
        private Vessel warpNbLogged;
        private void WarpNeighbourGuard()
        {
            if (vessel == null || TimeWarp.CurrentRateIndex == 0 || TimeWarp.WarpMode != TimeWarp.Modes.HIGH) return;
            double d; Vessel n;
            if (NearestNeighbour(out d, out n) < SepSafeDist)
            {
                TimeWarp.SetRate(0, true);
                LastMessage += "\nWarp zatrzymany: obok jest „" + n.vesselName + "” (" + d.ToString("F0") + " m).";
                if (n != warpNbLogged) { warpNbLogged = n; FlightLogger.Event("Warp zatrzymany – obok „" + n.vesselName + "” " + d.ToString("F0", Inv) + " m"); }
            }
        }

        private void ManeuverWarp(double burnStart)
        {
            double now = Planetarium.GetUniversalTime();
            if (mWarpedFor == burnStart) return;
            double nd; Vessel nv;
            if (NearestNeighbour(out nd, out nv) < SepSafeDist) return;   // obok wisi rdzeń – bez warpa (spróbujemy, gdy się oddalimy)
            mWarpedFor = burnStart;
            if (burnStart - now > 120 && TimeWarp.CurrentRateIndex == 0) ProgWarpTo(burnStart - 60);
        }

        /// <summary>Impuls wektorowy: nos na Δv, przepustnica proporcjonalna przy końcówce. true = skończony.</summary>
        private bool VectorBurn(Vector3d dv)
        {
            double m = dv.magnitude;
            holdDir = dv.normalized; holdMode = Hold.Inertial; holdAttitude = true;
            if (m < 0.3 || (m > mLastDv + 0.05 && mLastDv < 3)) return true;
            mLastDv = Math.Min(mLastDv, m);
            EnsureBurnEngines();
            double a = AccelNow();
            float thr = (float)Math.Max(Tun.D("burn.minThrottle"), Math.Min(1, m / (a * Tun.D("burn.vectorSoftK"))));
            FlightInputHandler.state.mainThrottle = attError < Tun.D("burn.attTol") ? thr : 0f;
            return false;
        }

        /// <summary>Impuls wzdłuż prędkości (prograde/retro) aż wartość dojdzie do celu. true = skończony.</summary>
        private bool AxisBurn(double cur, double target, bool raises)
        {
            holdDir = raises ? Vector3d.forward : Vector3d.back; holdMode = Hold.Orbit; holdAttitude = true;
            double err = (target - cur) * (raises ? 1 : -1);
            if (err <= 0) return true;
            EnsureBurnEngines();
            double a = AccelNow();
            FlightInputHandler.state.mainThrottle = attError < Tun.D("burn.attTol") ? (float)Math.Max(Tun.D("burn.minThrottle"), Math.Min(1, err / Tun.D("burn.axisSoftM"))) : 0f;   // err w m
            return false;
        }

        private void Maneuver()
        {
            if (mph == MPh.None || mph == MPh.Done || vessel == null) return;
            if (!IsBurnPhase(mph) && !mUrgent && SeparationGuard()) return;   // w trakcie impulsu nie przerywamy (lot 24.11 12:05)
            Orbit o = vessel.orbit; CelestialBody b = vessel.mainBody;
            double now = Planetarium.GetUniversalTime(), R = b.Radius;
            double a = AccelNow();
            if (mUrgent && o.PeA > (b.atmosphere ? b.atmosphereDepth : 0)) mUrgent = false;     // perygeum już nad atmosferą
            Vector3d up = (vessel.CoMD - b.position).normalized;
            Vector3d v = vessel.obt_velocity;
            double vz = Vector3d.Dot(v, up), vhm = (v - up * vz).magnitude;
            bool circ = o.eccentricity < 0.002;
            switch (mph)
            {
                case MPh.WaitNodePlane:
                case MPh.WaitNodeRaise:
                {
                    if (double.IsNaN(mBurnUT))
                    {
                        double tn = NextNodeUT(now + 30);
                        double dv = mph == MPh.WaitNodePlane ? IncDv(o.orbitalSpeed, mInc - o.inclination)
                                  : Math.Sqrt(Mu * (2 / o.radius - 2 / (o.radius + mRhi))) - o.orbitalSpeed;
                        mBurnUT = tn - 0.5 * dv / a;
                        if (mBurnUT < now + 20) mBurnUT = NextNodeUT(tn + 60) - 0.5 * dv / a;
                        ManeuverInfo = (mph == MPh.WaitNodePlane ? "zmiana nachylenia" : "podniesienie apogeum na " + ((mRhi - R) / 1000).ToString("F0", Inv) + " km") + " w węźle, Δv " + dv.ToString("F0", Inv) + " m/s";
                    }
                    holdDir = mph == MPh.WaitNodeRaise ? Vector3d.forward : holdDir; if (mph == MPh.WaitNodeRaise) holdMode = Hold.Orbit; holdAttitude = true;
                    if (mph == MPh.WaitNodePlane) VectorBurnAim(TargetVel(vhm, vz) - v);
                    ManeuverWarp(mBurnUT);
                    if (now >= mBurnUT) { mph = mph == MPh.WaitNodePlane ? MPh.BurnPlane : MPh.BurnRaise; mLastDv = double.MaxValue; FlightLogger.Event("Manewr orbitalny: start – " + ManeuverInfo); }
                    break;
                }
                case MPh.BurnPlane:
                    if (VectorBurn(TargetVel(vhm, vz) - v)) NextManeuverPhase();
                    break;
                case MPh.BurnRaise:
                    if (AxisBurn(o.ApR, mRhi, true)) NextManeuverPhase();
                    break;
                case MPh.WaitPeA:
                {
                    double tgt = R + mAp * 1000;
                    bool raise = o.ApR < tgt;
                    if (double.IsNaN(mBurnUT))
                    {
                        double dv = Math.Abs(Math.Sqrt(Mu * (2 / o.PeR - 2 / (o.PeR + tgt))) - Math.Sqrt(Mu * (2 / o.PeR - 1 / o.semiMajorAxis)));
                        mBurnUT = (circ ? now + 60 : now + o.timeToPe) - 0.5 * dv / a;
                        if (mBurnUT < now + 20) mBurnUT = now + 20;
                        ManeuverInfo = (raise ? "podniesienie" : "obniżenie") + " apogeum do " + mAp.ToString("F0", Inv) + " km, Δv " + dv.ToString("F0", Inv) + " m/s";
                    }
                    if (Math.Abs(o.ApR - tgt) < 300) { NextManeuverPhase(); break; }
                    holdDir = raise ? Vector3d.forward : Vector3d.back; holdMode = Hold.Orbit; holdAttitude = true;
                    ManeuverWarp(mBurnUT);
                    if (now >= mBurnUT) { mph = MPh.BurnA; FlightLogger.Event("Manewr orbitalny: start – " + ManeuverInfo); }
                    break;
                }
                case MPh.BurnA:
                {
                    double tgt = R + mAp * 1000;
                    bool raise = holdDir == Vector3d.forward;
                    if (AxisBurn(o.ApR, tgt, raise)) NextManeuverPhase();
                    break;
                }
                case MPh.WaitApP:
                case MPh.WaitPeLower:
                {
                    bool atAp = mph == MPh.WaitApP;
                    double tgt = atAp ? R + mPe * 1000 : R + mAp * 1000;
                    double curV = atAp ? o.PeR : o.ApR;
                    bool raise = curV < tgt;
                    if (double.IsNaN(mBurnUT))
                    {
                        double rr = atAp ? o.ApR : o.PeR;
                        double dv = Math.Abs(Math.Sqrt(Mu * (2 / rr - 2 / (rr + tgt))) - Math.Sqrt(Mu * (2 / rr - 1 / o.semiMajorAxis)));
                        double tt = atAp ? o.timeToAp : o.timeToPe;
                        mBurnUT = (circ ? now + 60 : now + tt) - 0.5 * dv / a;
                        if (mBurnUT < now + 20) mBurnUT = now + 20;
                        ManeuverInfo = (raise ? "podniesienie " : "obniżenie ") + (atAp ? "perygeum do " + mPe.ToString("F0", Inv) : "apogeum do " + mAp.ToString("F0", Inv)) + " km, Δv " + dv.ToString("F0", Inv) + " m/s";
                    }
                    if (Math.Abs(curV - tgt) < 300) { NextManeuverPhase(); break; }
                    holdDir = raise ? Vector3d.forward : Vector3d.back; holdMode = Hold.Orbit; holdAttitude = true;
                    ManeuverWarp(mBurnUT);
                    if (now >= mBurnUT) { mph = atAp ? MPh.BurnP : MPh.BurnLower; FlightLogger.Event("Manewr orbitalny: start – " + ManeuverInfo); }
                    break;
                }
                case MPh.BurnP:
                case MPh.BurnLower:
                {
                    bool atAp = mph == MPh.BurnP;
                    double tgt = atAp ? R + mPe * 1000 : R + mAp * 1000;
                    // 1.77: promień PRZECIWNEGO punktu orbity (2a − r) zamiast PeR/ApR. Lot N1 28.12 19:11: perygeum podnoszone
                    // w apogeum 220 km doszło do 219,99 km – wtedy punkt impulsu sam stał się perygeum (219,99 < 220), PeR już nie rosło,
                    // a program grzał dalej na minimalnym ciągu i podnosił apogeum (230 km i dalej). 2a − r zmienia się monotonicznie.
                    double curV = 2 * o.semiMajorAxis - vessel.orbit.radius;
                    if (AxisBurn(curV, tgt, holdDir == Vector3d.forward)) NextManeuverPhase();
                    break;
                }
                case MPh.WaitApRaiseAp:
                {
                    double tgt = R + mAp * 1000;
                    if (double.IsNaN(mBurnUT))
                    {
                        double ra = o.ApR;
                        double dv = Math.Sqrt(Mu * (2 / ra - 2 / (ra + tgt))) - Math.Sqrt(Mu * (2 / ra - 1 / o.semiMajorAxis));
                        mBurnUT = now + o.timeToAp - 0.5 * dv / a;
                        if (mBurnUT < now + 5) mBurnUT = now + 5;
                        ManeuverInfo = "ОДУ-1 w apogeum: apogeum do " + mAp.ToString("F0", Inv) + " km, Δv " + dv.ToString("F0", Inv) + " m/s";
                        // 1.47.3: już za apogeum (spadamy) – następne apogeum byłoby po przejściu przez atmosferę → impuls TERAZ
                        double atmT = b.atmosphere ? b.atmosphereDepth : 0;
                        if (o.PeA < atmT && (vz < 0 || o.timeToAp > 0.5 * o.period))
                        {
                            mBurnUT = now; mUrgent = true;
                            ManeuverInfo = "ОДУ-1 od razu (już za apogeum, perygeum w atmosferze): apogeum do " + mAp.ToString("F0", Inv) + " km";
                        }
                    }
                    holdDir = Vector3d.forward; holdMode = Hold.Orbit; holdAttitude = true;
                    ManeuverWarp(mBurnUT);
                    if (now >= mBurnUT) { mph = MPh.BurnApRaiseAp; FlightLogger.Event("Manewr orbitalny: start – " + ManeuverInfo); }
                    break;
                }
                case MPh.BurnApRaiseAp:
                    // ApR rośnie monotonicznie (najpierw = punkt impulsu, po przejściu przez orbitę kołową – druga strona)
                    if (AxisBurn(o.ApR, R + mAp * 1000, true)) NextManeuverPhase();
                    break;
                case MPh.WaitApoCombo:
                {
                    // w apogeum (wysoko, wolno): płaszczyzna + perygeum razem
                    double ra = o.ApR, rp = R + mPe * 1000;
                    double vNew = Math.Sqrt(Mu * 2 * rp / (ra * (ra + rp))), vOld = Math.Sqrt(Mu * (2 / ra - 1 / o.semiMajorAxis));
                    if (double.IsNaN(mBurnUT))
                    {
                        double dv = Math.Sqrt(vOld * vOld + vNew * vNew - 2 * vOld * vNew * Math.Cos((mInc - o.inclination) * Math.PI / 180));
                        mBurnUT = now + o.timeToAp - 0.5 * dv / a;
                        if (mBurnUT < now + 20) mBurnUT = now + 20;
                        ManeuverInfo = "w apogeum " + ((ra - R) / 1000).ToString("F0", Inv) + " km: nachylenie " + mInc.ToString("F1", Inv) + "° i perygeum " + mPe.ToString("F0", Inv) + " km, Δv " + dv.ToString("F0", Inv) + " m/s";
                    }
                    VectorBurnAim(TargetVel(vNew, 0) - v);
                    ManeuverWarp(mBurnUT);
                    if (now >= mBurnUT) { mph = MPh.BurnCombo; mLastDv = double.MaxValue; mComboRa = o.ApR; FlightLogger.Event("Manewr orbitalny: start – " + ManeuverInfo); }
                    break;
                }
                case MPh.BurnCombo:
                {
                    // prędkość docelowa w bieżącym punkcie dla orbity r × rp o zadanym nachyleniu (energia i moment pędu)
                    double r = o.radius, rp = R + mPe * 1000, ra = Math.Max(mComboRa, r);
                    double aT = 0.5 * (ra + rp);
                    double spd = Math.Sqrt(Math.Max(0, Mu * (2 / r - 1 / aT)));
                    double hT = Math.Sqrt(Mu * 2 * ra * rp / (ra + rp));
                    double vht = Math.Min(spd, hT / r), vzt = Math.Sign(vz) * Math.Sqrt(Math.Max(0, spd * spd - vht * vht));
                    if (VectorBurn(TargetVel(vht, vzt) - v)) NextManeuverPhase();
                    break;
                }
            }
        }

        private void VectorBurnAim(Vector3d dv)
        {
            if (dv.magnitude > 0.1) { holdDir = dv.normalized; holdMode = Hold.Inertial; holdAttitude = true; }
        }

    }
}
