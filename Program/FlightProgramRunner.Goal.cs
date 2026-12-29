using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.77: lot z orbity planety na orbitę wybranego ciała (program „Z_orbity_do_ciala.cfg”):
    ///   askBody = Moon        okienko z listą ciał (księżyce ciała, przy którym jest statek, i planety) – „Moon” = podświetlony domyślny;
    ///                         orbita docelowa: goalOrbit = auto | km (auto: nad atmosferą +30 km, bez atmosfery ~6 % promienia, min. 30 km)
    ///   mjNode = transfer cel        odlot w najbliższym oknie (księżyc: MechJeb „przechwycenie”; planeta: MechJeb „transfer międzyplanetarny”
    ///     ask = true                 z czekaniem na kąt fazowy) – przed odlotem okienko: lot z przyspieszaniem czasu / czas sam / teleport
    ///   mjNode = correction cel auto korekta toru: perycentrum przy celu = orbita docelowa
    ///   mjNode = circularize cel     hamowanie w perycentrum – orbita kołowa
    /// Teleport = to samo, co cheat KSP „Set Orbit” (Alt+F12): statek od razu na kołowej orbicie celu; program skacze do kroku teleportTo.
    /// </summary>
    public partial class FlightProgramRunner
    {
        internal CelestialBody goalBody;
        double goalKm = double.NaN;
        bool goalPicked, goalAutoWarp = true;
        int goalAnswer;                                    // 0 – brak, 1 – lot (warp MechJeba), 2 – lot (czas sam), 3 – teleport, 4 – anuluj
        List<KeyValuePair<Vector3d, double>> goalNodes;

        /// <summary>Wysokość orbity docelowej [km] przy ciele.</summary>
        double GoalKm(CelestialBody b)
        {
            if (b == null) return 100;
            if (b == goalBody && !double.IsNaN(goalKm)) return goalKm;
            if (b.atmosphere) return Math.Round(b.atmosphereDepth / 1000 + 30);
            return Math.Max(30, Math.Round(b.Radius * 0.06 / 1000 / 10) * 10);
        }

        void AskBodyStart(string val, ConfigNode n)
        {
            BlkStart("askbody", "wybór celu");
            goalPicked = false; goalBody = null; goalAutoWarp = true;
            string def = (val ?? "").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim();
            string orbitCfg = (n.GetValue("goalOrbit") ?? "auto").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim().ToLowerInvariant();
            CelestialBody here = vessel.mainBody, sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null, defB = FindBody(def);
            var list = new List<CelestialBody>();
            foreach (CelestialBody b in FlightGlobals.Bodies) if (b != null && b != here && b.referenceBody == here) list.Add(b);              // księżyce
            if (here.referenceBody != null && here.referenceBody != here)
                foreach (CelestialBody b in FlightGlobals.Bodies) if (b != null && b != here && b != sun && b.referenceBody == here.referenceBody) list.Add(b);   // planety (rodzeństwo)
            if (list.Count == 0) { BlkFail("askBody: przy " + here.bodyName + " nie ma ciał do wyboru"); return; }
            list = list.OrderBy(b => b.referenceBody == here ? 0 : 1).ThenBy(b => b.orbit != null ? b.orbit.semiMajorAxis : 0).ToList();
            var btns = new List<DialogGUIBase>();
            foreach (CelestialBody b0 in list)
            {
                CelestialBody b = b0;
                double km = orbitCfg == "auto" || orbitCfg.Length == 0 ? GoalKm(b) : Num(orbitCfg, GoalKm(b));
                string kind = b.referenceBody == here ? "księżyc" : "planeta";
                btns.Add(new DialogGUIButton((b == defB ? "► " : "") + b.bodyName + " (" + kind + ") – orbita " + km.ToString("F0", Inv) + " km", () =>
                {
                    goalBody = b; goalKm = km; goalPicked = true;
                    FlightLogger.Event("Cel lotu: " + b.bodyName + ", orbita " + km.ToString("F0", Inv) + " km");
                }, 460f, 26f, true));
            }
            btns.Add(new DialogGUIButton("Anuluj program", () => { BlkFail("wybór celu anulowany"); }, 460f, 26f, true));
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerGoalBody", "Statek jest na orbicie " + here.bodyName + ". Dokąd lecimy?\nProgram znajdzie najbliższe okno odlotu i zapyta, czy lecieć, czy teleportować.",
                    "Lot na orbitę innego ciała", HighLogic.UISkin, btns.ToArray()), false, HighLogic.UISkin);
        }

        void AskGoalHow(double now, List<KeyValuePair<Vector3d, double>> nodes)
        {
            CelestialBody b = mjBody ?? goalBody;
            double dv = 0; foreach (var nd in nodes) dv += nd.Key.magnitude;
            double t = Math.Max(0, nodes[0].Value - now);
            string msg = "Okno odlotu do " + (b != null ? b.bodyName : "celu") + ": za " + KSPUtil.PrintTimeCompact(t, false) + ", Δv odlotu " + dv.ToString("F0", Inv) + " m/s" +
                         "\nW zbiornikach (przybliżenie): " + StockDvLeft() +
                         (b != null && b.referenceBody != vessel.mainBody ? "\nLot międzyplanetarny: potem korekta po wyjściu z " + vessel.mainBody.bodyName + " i hamowanie przy celu." : "");
            RdvLog(blk.name + ": okno za " + KSPUtil.PrintTimeCompact(t, false) + ", Δv " + dv.ToString("F0", Inv) + " m/s – pytanie: lot czy teleport");
            var btns = new DialogGUIBase[]
            {
                new DialogGUIButton("Lecę – przyspiesz czas do okna (MechJeb)", () => { goalAnswer = 1; goalAutoWarp = true; }, 460f, 26f, true),
                new DialogGUIButton("Lecę – czas przyspieszam sam", () => { goalAnswer = 2; goalAutoWarp = false; }, 460f, 26f, true),
                new DialogGUIButton("Teleport – od razu na orbitę " + GoalKm(b).ToString("F0", Inv) + " km przy " + (b != null ? b.bodyName : "celu") + " (cheat)", () => { goalAnswer = 3; }, 460f, 26f, true),
                new DialogGUIButton("Anuluj", () => { goalAnswer = 4; }, 460f, 26f, true),
            };
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerGoalHow", msg, "Odlot – jak lecimy?", HighLogic.UISkin, btns), false, HighLogic.UISkin);
        }

        string StockDvLeft()
        {
            try
            {
                if (vessel.VesselDeltaV != null) return vessel.VesselDeltaV.TotalDeltaVVac.ToString("F0", Inv) + " m/s (próżnia, wg KSP)";
            }
            catch { }
            return "?";
        }

        /// <summary>Teleport: kołowa orbita celu (cheat „Set Orbit”). Program skacze do kroku teleportTo (nazwa), inaczej do ostatniego.</summary>
        void GoalTeleport()
        {
            CelestialBody b = mjBody ?? goalBody;
            if (b == null) { BlkFail("teleport: brak celu"); return; }
            double km = GoalKm(b), inc = blkNode != null ? StepNum(blkNode, "teleportInc", 0) : 0;
            vessel.RemoveAllManeuverNodesSafe();
            FlightInputHandler.state.mainThrottle = 0f;
            if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
            int idx = FlightGlobals.Bodies.IndexOf(b);
            FlightGlobals.fetch.SetShipOrbit(idx, 0, b.Radius + km * 1000, inc, 0, 0, 0, 0);
            BlkDone(blk.name + ": TELEPORT na orbitę " + km.ToString("F0", Inv) + " km przy " + b.bodyName + " (nachylenie " + inc.ToString("F0", Inv) + "°)");
            string to = blkNode != null ? (blkNode.GetValue("teleportTo") ?? "").Split(new[] { "//" }, StringSplitOptions.None)[0].Trim() : "";
            int ix = to.Length > 0 ? Running.steps.FindIndex(s => string.Equals(s.name.Trim(), to, StringComparison.OrdinalIgnoreCase)) : -1;
            if (ix < 0) ix = Running.steps.Count - 1;
            Current = ix;
            ScreenMessages.PostScreenMessage("Teleport: orbita " + km.ToString("F0", Inv) + " km przy " + b.bodyName, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>Węzły manewru do MechJeba (Node Executor). Węzeł w późniejszym odcinku toru (korekta po wyjściu z SOI)
        /// liczony w układzie TEGO odcinka – wcześniej zawsze vessel.orbit (przy Księżycu to był ten sam odcinek).</summary>
        void MjExecNodes(object core, List<KeyValuePair<Vector3d, double>> nodes, double now, bool autowarp)
        {
            string err;
            vessel.RemoveAllManeuverNodesSafe();
            MethodInfo place = core.GetType().Assembly.GetType("MuMech.VesselExtensions").GetMethod("PlaceManeuverNode", BindingFlags.Public | BindingFlags.Static);
            double dvSum = 0;
            foreach (var nd in nodes)
            {
                Orbit po = vessel.orbit;
                while (po != null && po.nextPatch != null && po.patchEndTransition != Orbit.PatchTransitionType.FINAL && po.EndUT < nd.Value) po = po.nextPatch;
                if (po == null) po = vessel.orbit;
                place.Invoke(null, new object[] { vessel, po, nd.Key, nd.Value }); dvSum += nd.Key.magnitude;
            }
            mjExec = Module(core, "MechJebModuleNodeExecutor");
            if (mjExec == null) { BlkFail("brak modułu Node Executor MechJeba"); return; }
            MechJebPresets.SetMember(mjExec, "Autowarp", autowarp ? "True" : "False", out err);
            ReleaseAttitude(); holdAttitude = false;
            vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
            MjCall(mjExec, nodes.Count > 1 ? "ExecuteAllNodes" : "ExecuteOneNode", this);
            blk.st = 1; blk.ut = nodes[0].Value; mjExecSince = now;
            RdvLog(blk.name + ": węzeł za " + KSPUtil.PrintTimeCompact(Math.Max(0, nodes[0].Value - now), false) + ", Δv " + dvSum.ToString("F0", Inv) + " m/s – wykonuje MechJeb" + (autowarp ? " (z przyspieszaniem czasu)" : " (czas przyspieszasz sam)"));
        }
    
    }
}
