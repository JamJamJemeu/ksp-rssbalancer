using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: warunki „when” i zmienne.</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ warunki

        // Warunek „when” jest sprawdzany w każdej klatce fizyki – rozbiór tekstu robimy raz na wyrażenie (pamięć podręczna),
        // potem tylko porównania liczb. Działanie jak wcześniej: „a & b” – wszystkie muszą być prawdziwe,
        // samo „nazwa” – prawda, gdy zmienna > 0, NaN po którejkolwiek stronie – fałsz.
        private struct Cmp { public string name; public int op; public double value; }   // op: -1 brak (zmienna > 0), 0 >=, 1 <=, 2 ==, 3 !=, 4 >, 5 <
        private static readonly string[] CmpOps = { ">=", "<=", "==", "!=", ">", "<" };
        private static readonly Dictionary<string, Cmp[]> condCache = new Dictionary<string, Cmp[]>();

        private static Cmp[] ParseCondition(string expr)
        {
            Cmp[] cached;
            if (condCache.TryGetValue(expr, out cached)) return cached;
            List<Cmp> list = new List<Cmp>();
            foreach (string part in expr.Split('&'))
            {
                string c = part.Trim();
                if (c.Length == 0 || c == "always") continue;
                int op = -1, at = -1;
                for (int k = 0; k < CmpOps.Length; k++) { at = c.IndexOf(CmpOps[k], StringComparison.Ordinal); if (at > 0) { op = k; break; } }
                if (op < 0) { list.Add(new Cmp { name = c.ToLowerInvariant(), op = -1 }); continue; }
                list.Add(new Cmp { name = c.Substring(0, at).Trim().ToLowerInvariant(), op = op, value = Num(c.Substring(at + CmpOps[op].Length).Trim(), double.NaN) });
            }
            cached = list.ToArray();
            condCache[expr] = cached;
            return cached;
        }

        private bool Condition(string expr)
        {
            foreach (Cmp c in ParseCondition(expr))
            {
                if (c.op < 0)
                {
                    if (VarLower(c.name) <= 0) return false;      // samo „qfalling” = prawda, gdy > 0
                    continue;
                }
                double a = VarLower(c.name), b = c.value;
                if (double.IsNaN(a) || double.IsNaN(b)) return false;
                bool ok;
                switch (c.op)
                {
                    case 0: ok = a >= b; break;
                    case 1: ok = a <= b; break;
                    case 2: ok = Math.Abs(a - b) < 1e-6; break;
                    case 3: ok = Math.Abs(a - b) >= 1e-6; break;
                    case 4: ok = a > b; break;
                    default: ok = a < b; break;
                }
                if (!ok) return false;
            }
            return true;
        }

        private static double TotalThrust(Vessel v)
        {
            double t = 0;
            if (v != null) foreach (Part p in v.parts) foreach (PartModule m in p.Modules) { ModuleEngines e = m as ModuleEngines; if (e != null && e.EngineIgnited) t += e.finalThrust; }
            return t;
        }

        /// <summary>Zmienna warunku „when”; name – już małymi literami.</summary>
        private double VarLower(string name)
        {
            Vessel v = vessel;
            switch (name)
            {
                case "always": return 1;
                case "agl": case "athome": case "atmoon": case "atgoal": return MoonVar(name);   // 1.72
                case "met": return v.missionTime;
                case "alt": return v.altitude / 1000.0;
                case "speed": return v.srfSpeed;
                case "vspeed": return v.verticalSpeed;
                case "orbspeed": return v.obt_speed;
                case "apo": return v.orbit != null ? v.orbit.ApA / 1000.0 : 0;
                case "peri": return v.orbit != null ? v.orbit.PeA / 1000.0 : 0;
                case "q": return v.dynamicPressurekPa;
                case "qfalling": return qMax > 5 && v.dynamicPressurekPa < qMax * 0.9 ? 1 : 0;
                case "g": return v.geeForce;
                case "stage": return v.currentStage;
                case "thrust": return TotalThrust(v);
                case "insertdone": return insDone ? 1 : 0;                // 1.71.3: własne naprowadzanie – silnik wyłączony na orbicie                     // 1.71.2: bieżący ciąg wszystkich silników [kN] (wypalenie stopnia)
                case "timetoap": return v.orbit != null ? v.orbit.timeToAp : double.NaN;
                case "timetope": return v.orbit != null ? v.orbit.timeToPe : double.NaN;
                case "lat": return v.latitude;
                case "lon": return v.longitude;
                case "mach": return v.mach;
                case "aligned": return holdAttitude && attError < Tun.D("burn.alignedTol") ? 1 : 0;
                case "rwydist": return approachOn || rwySet ? RunwayDistance() / 1000.0 : double.NaN;
                case "landed": return vessel.Landed ? 1 : 0;
                case "releaseready": return relReady ? 1 : 0;
                case "neardist": return NearestVesselDist();             // 1.70.1: odległość do najbliższego innego statku [m] (odejście po rozdzieleniu)           // 1.69.3: nosiciel na wysokości i kursie zrzutu
                case "siteangle": return SiteAngle(false);
                case "sitexrange": return SiteAngle(true);
                case "deorbitin": return DeorbitIn();
                case "orbitdone": return mph == MPh.Done ? 1 : 0;
                case "rendezvous": return RendezvousState;
                case "docked": return Math.Max(RendezvousState, BlkDocked());
                case "done": return BlockState;
                case "targetdist": return BlkTargetDist();
                case "relspeed": return BlkRelSpeed();
                case "autoorbit": return aoPhase == AO.Done ? (double.IsNaN(sepPayloadUT) ? 1 : 0) : aoPhase == AO.Failed ? -1 : 0;
                case "boosters": return id != null && id.ok ? Running_(id.boosters, v) : double.NaN;
                case "core": return id != null && id.ok ? Running_(id.core, v) : double.NaN;
                case "upper": return id != null && id.ok ? Running_(id.upper, v) : double.NaN;
            }
            return double.NaN;
        }

        /// <summary>1.70.1: odległość [m] do najbliższego innego wczytanego statku (bez flag); 1e9, gdy żadnego nie ma.</summary>
        private double NearestVesselDist()
        {
            double best = 1e9;
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
                if (o != null && o != vessel && o.vesselType != VesselType.Flag)
                    best = Math.Min(best, (o.CoMD - vessel.CoMD).magnitude);
            return best;
        }

        /// <summary>
        /// Kąt [°] wzdłuż toru od statku do miejsca lądowania (0–360, w kierunku lotu) albo odległość boczna [km]
        /// – dla pozycji miejsca przesuniętej o obrót Ziemi przez siteLead sekund (ok. czas od impulsu do lądowania).
        /// </summary>
        private double SiteAngle(bool crossRange)
        {
            if (!siteSet || vessel == null) return double.NaN;
            CelestialBody b = vessel.mainBody;
            Vector3d r = vessel.CoMD - b.position;
            Vector3d h = Vector3d.Cross(r, vessel.obt_velocity).normalized;
            return SiteGeometry(b, r, h, Planetarium.GetUniversalTime() + siteLead, crossRange);
        }

        /// <summary>
        /// Geometria względem miejsca lądowania: r – położenie statku (względem środka planety, układ świata „teraz”),
        /// h – normalna płaszczyzny orbity, siteUT – chwila, w której liczymy położenie miejsca.
        /// Obrót Ziemi uwzględniamy przesunięciem długości geograficznej na wschód (bez kwaternionów – bez pułapki znaku).
        /// </summary>
        private double SiteGeometry(CelestialBody b, Vector3d r, Vector3d h, double siteUT, bool crossRange)
        {
            double now = Planetarium.GetUniversalTime();
            double dLon = b.rotates && b.rotationPeriod > 0 ? 360.0 * (siteUT - now) / b.rotationPeriod : 0;
            Vector3d site = b.GetWorldSurfacePosition(siteLat, siteLon + dLon, 0) - b.position;
            double off = Vector3d.Dot(site.normalized, h);
            if (crossRange) return Math.Abs(Math.Asin(Math.Max(-1, Math.Min(1, off)))) * b.Radius / 1000.0;
            Vector3d sp = site - h * Vector3d.Dot(site, h);
            double ang = Math.Atan2(Vector3d.Dot(Vector3d.Cross(r, sp), h), Vector3d.Dot(r, sp)) * 180.0 / Math.PI;
            return ang < 0 ? ang + 360 : ang;
        }
    }
}
