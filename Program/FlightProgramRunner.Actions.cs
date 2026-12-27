using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: akcje kroków (Execute) i grupy silników.</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ akcje

        private void Execute(FlightPrograms.Step s)
        {
            ConfigNode n = s.node;
            string log = n.GetValue("log");
            FlightLogger.Event("Program lotu: " + s.name + (string.IsNullOrEmpty(log) ? "" : " – " + log));
            LastMessage = s.name + (string.IsNullOrEmpty(log) ? "" : ": " + log);
            Debug.Log("[RSSBalancer] Program lotu: krok " + s.name + " MET " + vessel.missionTime.ToString("F0"));

            foreach (ConfigNode.Value v in n.values)
            {
                string key = v.name, val = v.value.Trim();
                try
                {
                    if (ExecuteBlock(key, val, n)) continue;      // klocki (FlightProgramRunner.Blocks.cs)
                    if (MoonAction(key, val)) continue;           // 1.72: switchTo, rename, undock (FlightProgramRunner.Moon.cs)
                    if (key == "throttle")
                    {
                        float t = (float)Num(val, -1);
                        if (t >= 0) FlightInputHandler.state.mainThrottle = Mathf.Clamp01(t);
                    }
                    else if (key.StartsWith("thrust."))
                    {
                        float pct = Mathf.Clamp((float)Num(val, 100), 0f, 100f);
                        foreach (EngineGroup g in GroupsFor(key.Substring(7)))
                            foreach (Part p in g.parts)
                                if (p != null) foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>()) e.thrustPercentage = pct;
                    }
                    else if (key == "decouple")
                    {
                        // 1.54.0: odłączenie wybranych części bez stage'a (osłona termiczna Sojuza: stage 0 odpaliłby też
                        // silniki miękkiego lądowania, które moduł RNLandingEngine sam zapala 5 m nad ziemią)
                        System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(val, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        int cnt = 0;
                        foreach (Part p in vessel.parts.ToArray())
                            if (p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name) &&
                                (p.FindModuleImplementing<ModuleDecouple>() != null || p.FindModuleImplementing<ModuleAnchoredDecoupler>() != null))
                            { EngineGroups.Decouple(p); cnt++; }
                        FlightLogger.Event("Program lotu: odłączenie „" + val + "” – " + cnt + " części");
                        if (cnt == 0) LastMessage += "\nBrak części do odłączenia: „" + val + "”.";
                    }
                    else if (key == "engines")
                    {
                        // 1.70.1: włączenie / wyłączenie silników wybranych części bez stage'a („engines = MiG105orbzrd”,
                        // „engines = off GSR”). MiG-105 po odłączeniu: stage 0 otworzyłby też spadochron.
                        bool off = val.StartsWith("off ", StringComparison.OrdinalIgnoreCase);
                        string pat = off ? val.Substring(4).Trim() : val.StartsWith("on ", StringComparison.OrdinalIgnoreCase) ? val.Substring(3).Trim() : val;
                        System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(pat, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        int cnt = 0;
                        foreach (Part p in vessel.parts)
                            if (p != null && p.partInfo != null && rx.IsMatch(p.partInfo.name))
                                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                                {
                                    if (off && e.EngineIgnited) { e.Shutdown(); cnt++; }
                                    else if (!off && !e.EngineIgnited) { e.Activate(); cnt++; }
                                }
                        FlightLogger.Event("Program lotu: silniki „" + pat + "” " + (off ? "wyłączone" : "włączone") + " – " + cnt + " szt.");
                        if (cnt == 0) LastMessage += "\nBrak silników do " + (off ? "wyłączenia" : "włączenia") + ": „" + pat + "”.";
                    }
                    else if (key == "wings")
                    {
                        // 1.70.1: składane skrzydła z profilu (foldAnim): „wings = unfold” (lot poddźwiękowy) / „wings = fold”
                        FoldWings(val.Trim().ToLowerInvariant() == "fold");
                    }
                    else if (key == "descentMode")
                    {
                        // tryb zniżania kapsuły RN (RNDescentMode): przesunięty środek masy = nośność jak w prawdziwym Sojuzie
                        bool want = val == "on" || val == "true" || val == "1";
                        int cnt = 0;
                        foreach (Part p in vessel.parts)
                            foreach (PartModule m in p.Modules)
                            {
                                if (m.moduleName != "RNDescentMode") continue;
                                BaseField f = m.Fields["IsDescentMode"];
                                bool now = f != null && f.GetValue(m) is bool && (bool)f.GetValue(m);
                                if (now != want && m.Events["ToggleMode"] != null) { m.Events["ToggleMode"].Invoke(); cnt++; }
                            }
                        FlightLogger.Event("Program lotu: tryb zniżania kapsuły " + (want ? "włączony" : "wyłączony") + (cnt == 0 ? " (bez zmiany)" : ""));
                    }
                    else if (key == "stage" && val.Trim().ToLowerInvariant().StartsWith("skipped"))
                    {
                        // 1.71.3: rozdzielacze „przeskoczone” – statek po odłączeniu dostaje od KSP bieżący stage niżej, niż wynika
                        // z części (rakieta Spirali po zwolnieniu: stage 4, a osłona silników GSRoslona to właśnie stage 4 – nie odpaliła
                        // się nigdy, ani spacją, ani programem). Odpala nieodpalone rozdzielacze z inverseStage ≥ bieżący stage.
                        int k = FireSkippedDecouplers(vessel);
                        // gdy KSP numeruje poprawnie, osłona to po prostu następny stage – odpal go, jeśli są w nim same rozdzielacze
                        if (k == 0 && NextStageOnlyDecouplers(vessel)) { StageManager.ActivateNextStage(); k++; FlightLogger.Event("Program lotu: następny stage (same rozdzielacze) odpalony"); }
                        FlightLogger.Event("Program lotu: przeskoczone rozdzielacze – odpalone " + k + " (stage " + vessel.currentStage + ")");
                    }
                    else if (key == "stage" && val.Trim().ToLowerInvariant().StartsWith("engines"))
                    {
                        // 1.71: „stage = engines [najniższy stage]” – kolejne stage'e, aż zapali się jakiś silnik (osłona → RD-I);
                        // nigdy poniżej podanego stage'a (Spiral: 2 – bez odłączenia MiG-a i spadochronu)
                        string[] w2 = val.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        int floor = w2.Length > 1 ? (int)Num(w2[1], 0) : 0, k = 0;
                        while (k < 4 && vessel.currentStage - 1 >= floor && !AnyEngineLit()) { StageManager.ActivateNextStage(); k++; }
                        FlightLogger.Event("Program lotu: stage do zapłonu – " + k + " stage'(y), silnik " + (AnyEngineLit() ? "pracuje" : "NIE pracuje") + ", stage " + vessel.currentStage);
                    }
                    else if (key == "stage")
                    {
                        int k = (int)Num(val, 1);
                        for (int i = 0; i < k; i++) StageManager.ActivateNextStage();
                    }
                    else if (key == "stageTo" && id != null && id.ok && Running_(id.core, vessel) > 0 && n.GetValue("force") != "true")
                    {
                        LastMessage += "\nPominięto staging: rdzeń jeszcze pracuje (dodaj force = true, żeby wymusić).";
                        FlightLogger.Event("Program lotu: staging wstrzymany – rdzeń pracuje");
                    }
                    else if (key == "stageTo")
                    {
                        int to = StageSpec(val, vessel.currentStage);
                        for (int i = 0; i < 10 && vessel.currentStage > to; i++) StageManager.ActivateNextStage();
                    }
                    else if (key == "mechjebPreset")
                    {
                        MechJebPresets.Reload();
                        MechJebPresets.Preset pr = MechJebPresets.Presets.Find(x => x.name == val);
                        LastMessage += "\n" + (pr != null ? MechJebPresets.Apply(pr) : "Brak presetu MechJeba „" + val + "”.");
                    }
                    else if (key == "mechjebInc")
                    {
                        // 1.55: „mechjebInc = target | <°>” – nachylenie PVG MechJeba (po mechjebPreset): z celu wybranego na wyrzutni
                        double inc = double.NaN;
                        if (val.Trim().ToLowerInvariant() == "target")
                        { if (rdvTarget != null && rdvTarget.state != Vessel.State.DEAD) inc = rdvTarget.orbit.inclination; }
                        else inc = Num(val, double.NaN);
                        if (double.IsNaN(inc)) LastMessage += "\nmechjebInc: brak celu / zła liczba „" + val + "”.";
                        else
                        {
                            int ok = 0; string err;
                            foreach (Part p in vessel.parts) foreach (PartModule pm in p.Modules)
                                if (pm.GetType().Name == "MechJebCore")
                                { object mod = Module(pm, "MechJebModuleAscentSettings"); if (mod != null && MechJebPresets.SetMember(mod, "DesiredInclination", inc.ToString("F3", Inv), out err)) ok++; }
                            LastMessage += "\nMechJeb: nachylenie " + inc.ToString("F2", Inv) + "°" + (ok == 0 ? " – NIE ustawione (brak MechJeba?)" : "");
                            FlightLogger.Event("Program lotu: nachylenie PVG MechJeba " + inc.ToString("F2", Inv) + "°" + (ok == 0 ? " – nie ustawione" : ""));
                        }
                    }
                    else if (key == "mechjebAscent")
                    {
                        LastMessage += "\n" + MechJebAscent(val == "on" || val == "true" || val == "1");
                    }
                    else if (key == "attitude")
                    {
                        if (val == "off") ReleaseAttitude();
                        else
                        {
                            string[] hp = val.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                            if (hp.Length >= 2) { holdHeading = Num(hp[0], 90); holdPitch = Num(hp[1], 90); holdMode = Hold.SurfaceNorth; holdAttitude = true; }
                        }
                    }
                    else if (key == "orient")
                    {
                        string[] w = val.ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        if (w.Length == 0 || w[0] == "off") ReleaseAttitude();
                        else if (w[0] == "climb")
                        {
                            // 1.71: „orient = climb <najwyżej °> <q·α Pa·rad>” – start rakiety z powietrza: nos nad horyzontem do <najwyżej>°,
                            // kąt natarcia najwyżej q·α / q (przy 17 kPa i 8000 → 27°, rośnie, gdy powietrze rzednie), obrót ≤ 2°/s,
                            // kurs = kurs prędkości. Model air2.py: zwolnienie γ 10° na 34 km → orbita z zapasem ~2200 m/s;
                            // z ograniczeniem MechJeba (2000) rakieta spada.
                            climbMax = w.Length > 1 ? Num(w[1], 35) : 35; climbQa = w.Length > 2 ? Num(w[2], 8000) : 8000;
                            climbCmd = double.NaN; holdMode = Hold.Climb; holdAttitude = true;
                            FlightLogger.Event("Wznoszenie z powietrza: nos do " + climbMax.ToString("0", Inv) + "° nad horyzontem, q·α ≤ " + climbQa.ToString("0", Inv) + " Pa·rad");
                        }
                        else if (w[0] == "insert")
                        {
                            // 1.71.3: „orient = insert <km>” – własne naprowadzanie w próżni na orbitę kołową <km> (II stopień Spirali; MechJeb PVG
                            // z tego stanu nie znajdował rozwiązania – „Unstable Guidance”, gaz 0, loty 27.12 03:05 i 04:24). Model insert.py:
                            // ze stanu z lotu 04:24 orbita 200 × 187 km, zostaje 1830 m/s. Gaz 1, wyłączenie, gdy perygeum ≥ cel − 15 km.
                            insTarget = (w.Length > 1 ? Num(w[1], 200) : 200) * 1000; insDone = false; nextClimbLog = 0;
                            holdMode = Hold.Insert; holdAttitude = true;
                            FlightInputHandler.state.mainThrottle = 1f;
                            FlightLogger.Event("Wejście na orbitę (własne naprowadzanie): cel " + (insTarget / 1000).ToString("0", Inv) + " km kołowa");
                        }
                        else if (w[0] == "srfvel")
                        {
                            // jak SmartASS „Surface prograde”: pochylenie (kąt natarcia), odchylenie, przechylenie względem wektora prędkości
                            aoaByMach = w.Length > 1 && w[1] == "mach";
                            float pit = aoaByMach ? AoAForMach(vessel.mach) : w.Length > 1 ? (float)Num(w[1], 0) : 0f, yaw = w.Length > 2 ? (float)Num(w[2], 0) : 0f, rol = w.Length > 3 ? (float)Num(w[3], 0) : 0f;
                            bool wasGuide = entryGuide;
                            entryGuide = w.Length > 3 && w[3] == "guide"; if (entryGuide && vessel.dynamicPressurekPa < 0.3) { ldSeen = false; ldF = 0.8; betaMeas = double.NaN; trajCache = double.NaN; }
                            gAoa = pit; gYaw = yaw;
                            if (entryGuide && !wasGuide) { bankCmd = 0; calStart = -1; nextGLog = 0; gAoaCmd = pit; }
                            if (entryGuide) { rol = (float)bankCmd; pit = gAoaCmd; }
                            holdRot = Quaternion.AngleAxis(-rol, Vector3.forward) * Quaternion.AngleAxis(-pit, Vector3.right) * Quaternion.AngleAxis(yaw, Vector3.up);
                            holdMode = Hold.SrfVel; holdAttitude = true;
                        }
                        else
                        {
                            Vector3d d;
                            switch (w[0])
                            {
                                case "prograde": d = Vector3d.forward; break;
                                case "retrograde": d = Vector3d.back; break;
                                case "normal": d = Vector3d.left; break;
                                case "antinormal": d = Vector3d.right; break;
                                case "radialout": d = Vector3d.up; break;
                                case "radialin": d = Vector3d.down; break;
                                default: throw new Exception("nieznany kierunek " + w[0]);
                            }
                            holdDir = d; holdMode = Hold.Orbit; holdAttitude = true;
                        }
                        attError = 180;
                    }
                    else if (key == "burn")
                    {
                        burnOn = val == "on"; burnOnSince = double.NaN; burnNoThrustSince = double.NaN;
                        if (!burnOn) FlightInputHandler.state.mainThrottle = 0f;
                    }
                    else if (key == "pattern")
                    {
                        if (val == "on" || val == "takeoff" || val == "join" || val == "release") StartPattern(val); else StopPattern();
                    }
                    else if (key == "approach")
                    {
                        if (val == "on") StartApproach();
                        else StopApproach();
                    }
                    else if (key == "warp")
                    {
                        if (val == "stop" && TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, false);
                    }
                    else if (key == "warpto")
                    {
                        // warpto = deorbit <ile sekund przed impulsem>
                        string[] w = val.ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        double lead = w.Length > 1 ? Num(w[1], 300) : 300;
                        { double nd; Vessel nv; if (NearestNeighbour(out nd, out nv) < SepSafeDist) throw new Exception("obok jest „" + nv.vesselName + "” (" + nd.ToString("F0") + " m) – warp zablokowany, żeby po wyjściu z warpa nie zderzyć się z nim"); }
                        if (w.Length > 0 && w[0] == "alt")
                        {
                            // 1.71.3: warpto = alt <km> <s przed> – do chwili zejścia na wysokość <km> (po impulsie hamującym, przed wejściem)
                            double km = w.Length > 1 ? Num(w[1], 140) : 140, ld = w.Length > 2 ? Num(w[2], 60) : 60;
                            double tAlt = TimeToAltitudeDown(km * 1000);
                            if (double.IsNaN(tAlt)) FlightLogger.Event("Program lotu: warpto alt – orbita nie schodzi poniżej " + km.ToString("0", Inv) + " km");
                            else if (tAlt > ld + 5) { ProgWarpTo(Planetarium.GetUniversalTime() + tAlt - ld); FlightLogger.Event("Program lotu: przyspieszam czas do " + km.ToString("0", Inv) + " km (za " + KSPUtil.PrintTimeCompact(tAlt, false) + ")"); }
                            continue;
                        }
                        if (w.Length > 0 && (w[0] == "ap" || w[0] == "pe"))
                        {
                            // warpto = ap <s przed apogeum> / pe <s przed perygeum>
                            double tt = w[0] == "ap" ? vessel.orbit.timeToAp : vessel.orbit.timeToPe;
                            if (tt > lead + 5) ProgWarpTo(Planetarium.GetUniversalTime() + tt - lead);
                        }
                        else
                        {
                            double tin = DeorbitIn();
                            if (double.IsNaN(tin)) throw new Exception("brak planu zejścia: " + PlanInfo);
                            // 1.71.3: paliwo na impuls (Δv z planu, masa, Isp silników) + zapas na RCS – inaczej pytanie, zanim ruszy warp
                            string fuelMsg = FuelShortForDv(planDv);
                            if (fuelMsg != null)
                            {
                                FlightLogger.Event("Program lotu: " + fuelMsg + " – pytam, czy lecieć");
                                FuelDialog(fuelMsg, lead);
                                LastMessage += "\nPlan: " + PlanInfo; continue;
                            }
                            if (tin > lead + 5) ProgWarpTo(planUT - lead);
                            LastMessage += "\nPlan: " + PlanInfo;
                            FlightLogger.Event("Program lotu: plan zejścia – " + PlanInfo);
                        }
                    }
                    else if (key == "save") SaveAtStep(val);      // 1.71.3: zapis gry pod stałą nazwą + wznowienie w tym kroku
                    else if (key == "program") pendingProgram = val.Trim();
                    else if (key == "rendezvous") LastMessage += "\n" + StartRendezvous(val.Trim());
                    else if (key == "askProgram" || key == "askprogram") AskProgram(val.Trim());
                    else if (key == "autoOrbit" || key == "autoorbit")
                    {
                        // 1.47.1: program uruchomiony ponownie na orbicie – NIE startujemy wznoszenia (lot 27.11 09:31: MechJeb Ascent
                        // na orbicie obniżył Sojuza z 252×265 do 140×220 km)
                        if (vessel.situation == Vessel.Situations.ORBITING && vessel.orbit.PeA > (vessel.mainBody.atmosphere ? vessel.mainBody.atmosphereDepth : 0))
                        {
                            aoPhase = AO.Done;
                            FlightLogger.Event("Start na orbitę: statek jest już na orbicie " + (vessel.orbit.PeA / 1000).ToString("F0", Inv) + " × " + (vessel.orbit.ApA / 1000).ToString("F0", Inv) + " km – wznoszenie pominięte");
                            LastMessage += "\nJuż na orbicie – wznoszenie pominięte.";
                            continue;
                        }
                        string ls = n.GetValue("lastStage") ?? n.GetValue("laststage");
                        int saved = FlightPrograms.SavedLastStage(vessel.vesselName);
                        aoLastStage = FlightPrograms.LastStageOverride >= 0 ? FlightPrograms.LastStageOverride
                                    : saved >= 0 ? saved : ls != null ? Math.Max(0, StageSpec(ls, 0)) : 0;
                        if (FlightPrograms.LastStageOverride >= 0) FlightPrograms.SaveLastStage(vessel.vesselName, aoLastStage);
                        string sa = FlightPrograms.StageAtOverride ?? FlightPrograms.SavedStageAt(vessel.vesselName) ?? n.GetValue("stageAt");
                        if (FlightPrograms.StageAtOverride != null) FlightPrograms.SaveStageAt(vessel.vesselName, FlightPrograms.StageAtOverride);
                        aoStageAt = FlightPrograms.ParseStageAt(sa);
                        SetupPartEvents();
                        LastMessage += "\n" + StartAutoOrbit(val);
                    }
                    else if (key == "orbittarget")
                    {
                        // orbittarget = <perygeum km> <apogeum km> <nachylenie °>
                        string[] w = val.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        if (w.Length >= 1 && w[0].ToLowerInvariant() == "target")
                        {
                            // 1.55: „orbittarget = target [pe ap]” – orbita wstawienia pod cel wybrany na wyrzutni (jak autoOrbit = target), nachylenie celu
                            if (rdvTarget == null || rdvTarget.state == Vessel.State.DEAD) throw new Exception("orbittarget = target: nie wybrano celu (program musi mieć „rendezvousTarget”)");
                            double pe, apo; TargetInsertion(rdvTarget, vessel.mainBody, out pe, out apo);
                            if (w.Length >= 3) { pe = Num(w[1], pe); apo = Num(w[2], apo); }
                            StartManeuver(pe, apo, rdvTarget.orbit.inclination);
                        }
                        else if (w.Length == 1 && w[0].ToLowerInvariant() == "auto")
                        {
                            double pe, apo, inc;
                            if (!OrbitForAirport(Airports.Selected, out pe, out apo, out inc)) throw new Exception("nie wybrano lotniska");
                            StartManeuver(pe, apo, inc);
                        }
                        else
                        {
                            if (w.Length < 3) throw new Exception("orbittarget = perygeum apogeum nachylenie | auto");
                            StartManeuver(Num(w[0], 251), Num(w[1], 263), Num(w[2], 51.6));
                        }
                        LastMessage += "\nManewr: " + ManeuverInfo;
                    }
                    else if (key == "sas") vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, val == "on");
                    else if (key == "rcs") vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, val == "on");
                    else if (key == "rcsaxes")
                    {
                        // jak w Buranie: przy gęstszym powietrzu silniki orientacji tylko w odchyleniu (pochylenie i przechylenie – stery)
                        bool all = val.Trim().ToLowerInvariant() != "yaw";
                        foreach (Part pp in vessel.parts)
                            foreach (ModuleRCS r in pp.FindModulesImplementing<ModuleRCS>())
                            { r.enablePitch = all; r.enableRoll = all; r.enableYaw = true; r.enableX = all; r.enableY = all; r.enableZ = all; }
                    }
                }
                catch (Exception e)
                {
                    Debug.Log("[RSSBalancer] Program lotu, akcja " + key + ": " + e);
                    LastMessage += "\nBłąd akcji " + key + ": " + e.Message;
                }
            }
        }

        private List<EngineGroup> GroupsFor(string which)
        {
            List<EngineGroup> l = new List<EngineGroup>();
            if (which == "all") { if (groups != null) l.AddRange(groups); return l; }
            if (id == null || !id.ok) return l;
            if (which == "boosters" && id.boosters != null) l.Add(id.boosters);
            if (which == "core" && id.core != null) l.Add(id.core);
            if (which == "upper" && id.upper != null) l.Add(id.upper);
            return l;
        }
            private static bool NextStageOnlyDecouplers(Vessel v)
        {
            int next = v.currentStage - 1; bool dec = false;
            if (next < 0) return false;
            foreach (Part p in v.parts)
            {
                if (p.inverseStage != next) continue;
                foreach (PartModule m in p.Modules)
                {
                    if (m is ModuleEngines || m is ModuleParachute || m is ModuleCommand) return false;
                    if (m is ModuleDecouple || m is ModuleAnchoredDecoupler) dec = true;
                }
            }
            return dec;
        }

        /// <summary>null, gdy paliwa wystarczy na Δv impulsu (Isp próżniowe zapalonych silników, ciężarowo ważone; bez zapalonych –
        /// wszystkie z monopropelentem) z zapasem burn.rcsReserve jedn. monopropelentu na RCS; inaczej opis braku.</summary>
        /// <summary>Czas [s] do pierwszego zejścia poniżej wysokości h na obecnej orbicie (próbkowanie co 5 s, potem dokładnie), NaN gdy nie schodzi.</summary>
        private double TimeToAltitudeDown(double h)
        {
            Orbit o = vessel.orbit; double now = Planetarium.GetUniversalTime(), R = vessel.mainBody.Radius;
            if (o == null || o.PeA > h) return double.NaN;
            double per = o.eccentricity < 1 ? o.period : 86400, prev = o.getRelativePositionAtUT(now).magnitude - R;
            if (prev < h) return 0;
            for (double t = 5; t <= per + 5; t += 5)
            {
                double a = o.getRelativePositionAtUT(now + t).magnitude - R;
                if (a < h)
                {
                    double lo = t - 5, hi = t;
                    for (int i = 0; i < 20; i++) { double mid = 0.5 * (lo + hi); if (o.getRelativePositionAtUT(now + mid).magnitude - R < h) hi = mid; else lo = mid; }
                    return hi;
                }
            }
            return double.NaN;
        }

        private string FuelShortForDv(double dv)
        {
            if (double.IsNaN(dv) || dv <= 0) return null;
            var engines = new List<ModuleEngines>();
            foreach (Part p in vessel.parts) foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>()) if (e.EngineIgnited) engines.Add(e);
            if (engines.Count == 0)
                foreach (Part p in vessel.parts) foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>()) if (e.propellants.Exists(x => x.name == "MonoPropellant")) engines.Add(e);
            if (engines.Count == 0) return null;
            double tSum = 0, tIsp = 0; var ratio = new Dictionary<string, double>();
            foreach (ModuleEngines e in engines)
            {
                double isp = e.atmosphereCurve.Evaluate(0f); if (isp <= 0) continue;
                tSum += e.maxThrust; tIsp += e.maxThrust / isp;
                foreach (Propellant pr in e.propellants) { if (pr.name == "IntakeAir") continue; double r; ratio.TryGetValue(pr.name, out r); ratio[pr.name] = r + pr.ratio * e.maxThrust; }
            }
            if (tSum <= 0 || ratio.Count == 0) return null;
            double ispAvg = tSum / tIsp, m0 = vessel.GetTotalMass();
            double massNeed = m0 * (1 - Math.Exp(-dv / (ispAvg * 9.80665)));
            double setMass = 0;
            foreach (var kv in ratio) { PartResourceDefinition d = PartResourceLibrary.Instance.GetDefinition(kv.Key); if (d != null) setMass += kv.Value * d.density; }
            if (setMass <= 0) return null;
            double reserve = Tun.D("burn.rcsReserve");
            var sb = new System.Text.StringBuilder(); bool shortOf = false;
            foreach (var kv in ratio)
            {
                double need = massNeed / setMass * kv.Value + (kv.Key == "MonoPropellant" ? reserve : 0), have = 0;
                foreach (Part p in vessel.parts) foreach (PartResource r in p.Resources) if (r.resourceName == kv.Key) have += r.amount;
                sb.Append((sb.Length > 0 ? "; " : "") + kv.Key + ": jest " + have.ToString("F1", Inv) + ", trzeba " + need.ToString("F1", Inv) + (kv.Key == "MonoPropellant" && reserve > 0 ? " (w tym " + reserve.ToString("0", Inv) + " na RCS)" : ""));
                if (have < need) shortOf = true;
            }
            FlightLogger.Event("Paliwo na impuls " + dv.ToString("F0", Inv) + " m/s (Isp " + ispAvg.ToString("F0", Inv) + " s, " + m0.ToString("F2", Inv) + " t): " + sb);
            return shortOf ? "ZA MAŁO PALIWA na impuls " + dv.ToString("F0", Inv) + " m/s – " + sb : null;
        }

        private void FuelDialog(string msg, double lead)
        {
            if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("rssbFuelShort", msg + "\n\nImpuls może się nie skończyć – statek zostanie na orbicie albo wejdzie za płytko.", "Za mało paliwa na impuls", HighLogic.UISkin,
                    new DialogGUIButton("Leć mimo to", () =>
                    {
                        FlightLogger.Event("Program lotu: za mało paliwa – pilot: lecę mimo to");
                        if (Active && !double.IsNaN(planUT) && planUT - Planetarium.GetUniversalTime() > lead + 5) ProgWarpTo(planUT - lead);
                    }),
                    new DialogGUIButton("Zatrzymaj program", () => { FlightLogger.Event("Program lotu: za mało paliwa – pilot: zatrzymaj"); Stop(); })),
                false, HighLogic.UISkin);
        }

        internal static int FireSkippedDecouplers(Vessel v)
        {
            int k = 0;
            if (v == null) return 0;
            foreach (Part p in new List<Part>(v.parts))
            {
                if (p.inverseStage < 0 || p.inverseStage < v.currentStage) continue;
                foreach (PartModule m in p.Modules)
                {
                    ModuleDecouple d = m as ModuleDecouple;
                    if (d != null && !d.isDecoupled) { FlightLogger.Event("Rozdzielacz przeskoczony przez KSP: " + p.partInfo.title + " (stage " + p.inverseStage + ") – odpalam"); d.Decouple(); k++; break; }
                    ModuleAnchoredDecoupler a = m as ModuleAnchoredDecoupler;
                    if (a != null && !a.isDecoupled) { FlightLogger.Event("Rozdzielacz przeskoczony przez KSP: " + p.partInfo.title + " (stage " + p.inverseStage + ") – odpalam"); a.Decouple(); k++; break; }
                }
            }
            return k;
        }

}
}
