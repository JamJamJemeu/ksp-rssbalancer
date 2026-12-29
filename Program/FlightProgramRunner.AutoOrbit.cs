using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: „autoOrbit” – dowolna rakieta na orbitę.</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ „autoOrbit” – dowolna rakieta na orbitę
        // 1) analiza: potrzebna Δv (ToOrbit z nachyleniem, straty grawitacyjne i oporu), Δv i TWR każdego stopnia (stock),
        //    słabe ogniwa do dziennika (tylko raport – program lotu nie zmienia rakiety);
        // 2) MechJeb Ascent Guidance (PVG) na orbitę kołową o zadanej wysokości i nachyleniu, autostaging, ≤ 4 g,
        //    początek zakrętu zależny od TWR; MechJeb sam odpala pierwszy stopień i zwalnia klamry;
        // 3) gdy MechJeb skończy (albo zabraknie mu paliwa, orbita suborbitalna/krzywa) – nasz „orbittarget” domyka orbitę.
        private enum AO { None, Ascent, Finish, Done, Failed }
        private string aoPendingVal; private double aoPendingUntil, aoNoThrustSince = double.NaN; private bool aoRestarted;

        /// <summary>1.71.3: odłożony start autoOrbit (czekanie na policzenie Δv po przełączeniu statku) – wołane co klatkę.</summary>
        private void AutoOrbitPendingTick()
        {
            if (aoPendingVal == null || aoPhase != AO.None || vessel == null) return;
            if (Time.frameCount % 10 != 0) return;
            string v = aoPendingVal;
            string r = StartAutoOrbit(v);
            if (aoPendingVal == null) { LastMessage += "\n" + r; FlightLogger.Event("Start na orbitę: Δv policzone – MechJeb włączony"); }
        }
        private bool aoFinishAfterSep;
        /// <summary>Manewr ratunkowy (tor suborbitalny) – bez czekania na odejście od stopnia i bez warpa.</summary>
        private bool mUrgent;

        /// <summary>Czy silniki rakiety nośnej (stage ≥ aoLastStage) mają jeszcze paliwo.</summary>
        private bool RocketHasFuel()
        {
            foreach (Part p in vessel.parts)
                if (p.inverseStage >= aoLastStage)
                    foreach (PartModule pm in p.Modules)
                    {
                        ModuleEngines e = pm as ModuleEngines;
                        if (e != null && e.EngineIgnited && !e.flameout) return true;
                    }
            return false;
        }
        private AO aoPhase = AO.None;
        private ITargetable aoHeldTarget;

        /// <summary>Po wznoszeniu (orbita, porażka albo koniec programu) przywraca cel odznaczony na czas wznoszenia.</summary>
        private void RestoreAscentTarget(string why)
        {
            if (aoHeldTarget == null || vessel == null) return;
            ITargetable t = aoHeldTarget; aoHeldTarget = null;
            Vessel tv = t as Vessel ?? t.GetVessel();
            if (tv != null && tv.state == Vessel.State.DEAD) return;
            if (vessel.targetObject == null) FlightGlobals.fetch.SetVesselTarget(t, true);
            FlightLogger.Event("Start na orbitę: cel „" + t.GetName() + "” zaznaczony z powrotem (" + why + ")");
        }
        private double aoAlt, aoAp, aoInc, aoStartUT, nextAoLog;
        private int aoLastStage;
        private List<FlightPrograms.StageEv> aoStageAt = new List<FlightPrograms.StageEv>();
        public string AutoOrbitInfo = "";

        private string StartAutoOrbit(string val)
        {
            CelestialBody b = vessel.mainBody;
            bool fromUi = !string.IsNullOrEmpty(FlightPrograms.AutoOrbitOverride);
            if (fromUi) val = FlightPrograms.AutoOrbitOverride;
            string[] w = (val ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            bool fit = Array.Exists(w, x => x.ToLowerInvariant() == "dopasuj" || x.ToLowerInvariant() == "fit");
            double lat = Math.Abs(vessel.latitude);
            double peKm, apKm, inc;
            FlightPrograms.ParseAutoOrbit(val, b, out peKm, out apKm, out inc);
            // 1.49: „autoOrbit = target” – orbita wstawienia pod cel wybrany na wyrzutni (dowolna rakieta)
            if (w.Length > 0 && w[0].ToLowerInvariant() == "target")
            {
                if (rdvTarget == null || rdvTarget.state == Vessel.State.DEAD) { aoPhase = AO.Failed; return "autoOrbit = target: nie wybrano celu (program musi mieć „rendezvousTarget”)."; }
                TargetInsertion(rdvTarget, b, out peKm, out apKm); inc = rdvTarget.orbit.inclination;
            }
            if (double.IsNaN(inc)) inc = Math.Ceiling(lat * 10) / 10;
            if (rdvTarget != null && rdv == RDV.None && rdvTarget.state != Vessel.State.DEAD) inc = Math.Round(rdvTarget.orbit.inclination, 2);   // spotkanie: płaszczyzna celu
            double altKm = peKm;
            string incNote = "";
            if (inc < lat) { incNote = " (" + inc.ToString("F1", Inv) + "° niemożliwe ze startu na " + lat.ToString("F1", Inv) + "° – biorę " + Math.Ceiling(lat * 10) / 10 + "°)"; inc = Math.Ceiling(lat * 10) / 10; }
            aoAlt = peKm; aoAp = apKm; aoInc = inc;

            // --- analiza
            double need = DeltaVPlanner.ToOrbit(b, peKm * 1000, apKm * 1000, inc);
            double vac; StockDeltaV.TotalVacFrom(aoLastStage, out vac);
            // 1.71.3: w locie, tuż po rozdzieleniu/przełączeniu statku, Δv (stock i MechJeba) jest jeszcze nie policzone (lot 27.12 03:05:
            // PVG włączony 0,1 s po przełączeniu przy „Δv 0 m/s” – „Unstable Guidance”, gaz 0, II stopień nie odpalił). Czekam do 15 s.
            if (!vessel.Landed && vessel.situation != Vessel.Situations.PRELAUNCH && vac < 1)
            {
                double nowP = Planetarium.GetUniversalTime();
                if (aoPendingVal == null) { aoPendingVal = val ?? ""; aoPendingUntil = nowP + 15; FlightLogger.Event("Start na orbitę: Δv statku jeszcze nie policzone – czekam z MechJebem"); }
                if (nowP < aoPendingUntil) { aoPhase = AO.None; return "Start na orbitę: czekam na obliczenie Δv…"; }
                FlightLogger.Event("Start na orbitę: Δv nadal 0 po 15 s – włączam MechJeba mimo to");
            }
            aoPendingVal = null;
            double twr = StockDeltaV.LiftoffTwr();
            List<string> rep = new List<string>();
            rep.Add("Cel: orbita " + OrbitLabel(peKm, apKm) + (fromUi ? " (wpisana w zakładce)" : "") + ", nachylenie " + inc.ToString("F1", Inv) + "°" + incNote + "; potrzeba ≈ " + need.ToString("F0", Inv) + " m/s");
            rep.Add("Rakieta: Δv (próżnia) " + vac.ToString("F0", Inv) + " m/s, TWR na starcie " + twr.ToString("F2", Inv) +
                    (aoLastStage > 0 ? " (stage'e ≥ " + aoLastStage + "; niższe to statek – MechJeb ich nie odpali)" : ""));
            List<StageDv> vdv = StockDeltaV.Stages();
            string weak = "";
            if (vdv != null)
            {
                List<StageDv> st = new List<StageDv>(vdv);
                st.Sort((x, y) => y.stage.CompareTo(x.stage));
                bool first = true;
                foreach (StageDv si in st)
                {
                    if (si == null || si.deltaVinVac < 1 || si.stage < aoLastStage) continue;
                    string line = "  stopień " + si.stage + ": Δv " + si.deltaVinVac.ToString("F0", Inv) + " m/s, TWR " + (first ? si.TWRASL.ToString("F2", Inv) + " (ziemia)" : si.TWRVac.ToString("F2", Inv)) +
                                  ", czas pracy " + si.stageBurnTime.ToString("F0", Inv) + " s";
                    if (first && si.TWRASL < Tun.D("ao.minTwr")) { line += "  ← za mały ciąg na start"; weak += "stopień " + si.stage + " (TWR startowy " + si.TWRASL.ToString("F2", Inv) + "); "; }
                    else if (!first && si.TWRVac < 0.35 && si.stageBurnTime > 600) { line += "  ← słaby ciąg, długie palenie (straty)"; weak += "stopień " + si.stage + " (TWR " + si.TWRVac.ToString("F2", Inv) + "); "; }
                    rep.Add(line); first = false;
                }
            }
            bool shortDv = vac > 0 && vac < need;
            if (shortDv) rep.Add("BRAKUJE ok. " + (need - vac).ToString("F0", Inv) + " m/s Δv");
            if (weak.Length > 0) rep.Add("Słabe ogniwa: " + weak);

            // Program lotu NIGDY nie zmienia rakiety (ISP, ciąg, masy) – rakieta ma być jedna, tylko program lotu się zmienia.
            if (fit) rep.Add("Słowo „dopasuj” jest ignorowane – program lotu nie zmienia parametrów rakiety.");
            if (shortDv || weak.Length > 0) rep.Add("Rakieta może nie dolecieć na tę orbitę – popraw rakietę w VAB (części/paliwo), nie program.");
            foreach (string r in rep) FlightLogger.Event("Start na orbitę: " + r);

            // --- MechJeb
            List<PartModule> cores = new List<PartModule>();
            foreach (Part p in vessel.parts) foreach (PartModule pm in p.Modules) if (pm.GetType().Name == "MechJebCore") cores.Add(pm);
            if (cores.Count == 0) { aoPhase = AO.Failed; return string.Join("\n", rep.ToArray()) + "\nNa rakiecie nie ma MechJeba – dodaj część/moduł MechJeb."; }
            double pitchStart = Math.Max(Tun.D("ao.pitchStartMin"), Math.Min(Tun.D("ao.pitchStartMax"), Tun.D("ao.pitchStartK") / Math.Max(0.8, twr)));
            string[][] asc = {
                new[] { "AscentTypeInteger", "1" }, new[] { "DesiredOrbitAltitude", (altKm * 1000).ToString("F0", Inv) },
                new[] { "DesiredApoapsis", (apKm * 1000).ToString("F0", Inv) }, new[] { "AttachAltFlag", "False" },
                // 1.42.3: MechJeb wstawiał na stałej wysokości 200 km (DesiredAttachAltFixed z jego zapisanych ustawień) mimo celu 220 –
                // sprzeczny cel, PVG palił do końca paliwa (200 × 3079 km). Wysokość wstawienia = perygeum celu.
                new[] { "DesiredAttachAltFixed", (altKm * 1000).ToString("F0", Inv) }, new[] { "DesiredAttachAlt", (altKm * 1000).ToString("F0", Inv) },
                new[] { "DesiredInclination", inc.ToString("F2", Inv) }, new[] { "LastStage", aoLastStage.ToString(Inv) }, new[] { "OptimizeStageFlag", "False" },
                // 1.60.1: kąt toru przy wstawieniu zawsze 0° (wstawienie w perygeum). Proton z Kvantem-2 (3–4.12.2026) miał w ustawieniach
                // MechJeba 250° wpisane ręcznie – PVG: „Target unreachable (fixed bootstrapping)”, rakieta nie startowała.
                new[] { "DesiredFPA", "0" },
                // 1.60.1: komplet pól, których używa wznoszenie PVG MechJeba 2.15 (AscentBaseAutopilot, PVGAutopilot, PVGGlueBall), z wartościami
                // z udanego lotu Protona z MIR DOS (1.12.2026). Kvant-2 (4.12.2026) miał wyłączony ogranicznik Q·α – MechJeb wracał do starego
                // ogranicznika kąta natarcia 5° i rakieta leciała płasko za wektorem prędkości (PVG chciał 50°, lot 7°, apogeum 41 km).
                new[] { "LimitQaEnabled", "True" }, new[] { "LimitQa", Tun.S("ao.limitQa") }, new[] { "LimitAoA", "True" }, new[] { "MaxAoA", "5" },
                new[] { "AOALimitFadeoutPressure", "2500" }, new[] { "StagingTriggerFlag", "False" }, new[] { "CoastBeforeFlag", "False" },
                new[] { "MinDeltaV", "40" }, new[] { "PreStageTime", "10" }, new[] { "OptimizerPauseTime", "5" }, new[] { "RollAltitude", "2000" },
                new[] { "LaunchingToPlane", "False" }, new[] { "LaunchingToLan", "False" }, new[] { "LaunchingToMatchLan", "False" },
                new[] { "CoastStageFlag", "False" }, new[] { "UnguidedStagesFlag", "False" }, new[] { "SkipCircularization", "False" },
                new[] { "PitchStartVelocity", pitchStart.ToString("F0", Inv) }, new[] { "PitchRate", Tun.S("ao.pitchRate") },
                new[] { "Autostage", "True" }, new[] { "ForceRoll", "True" }, new[] { "VerticalRoll", "0" }, new[] { "TurnRoll", "0" } };
            // 1.78.5: start z ciała bez atmosfery – ostatni stopień z wolnym czasem pracy (PVG może wyłączyć silnik na orbicie).
            // Z OptimizeStage < 0 PVG zakłada spalenie do końca i „marnuje” nadmiar Δv stromym torem: LK 29.12 05:10 – apocentrum
            // chwilowo 219 km, paliwo skończyło się przy −8 × 62 km (zużył ~2370 m/s na orbitę za ~1800).
            if (!b.atmosphere)
            {
                int opt = aoLastStage;
                if (vdv != null) { int lo = int.MaxValue; foreach (StageDv si in vdv) if (si != null && si.deltaVinVac > 50 && si.stage >= aoLastStage && si.stage < lo) lo = si.stage; if (lo != int.MaxValue) opt = lo; }
                var al = new List<string[]>(asc);
                al.RemoveAll(kv => kv[0] == "OptimizeStageFlag");
                al.Add(new[] { "OptimizeStageFlag", "True" }); al.Add(new[] { "OptimizeStageInternal", opt.ToString(Inv) });
                asc = al.ToArray();
                string on = "Ciało bez atmosfery: PVG z wolnym czasem pracy stopnia " + opt + " (wyłączy silnik na orbicie, bez marnowania Δv)";
                rep.Add(on); FlightLogger.Event("Start na orbitę: " + on);
            }
            string[][] thr = { new[] { "LimitAcceleration", "True" }, new[] { "MaxAcceleration", Tun.S("ao.maxAccel") } };
            string[][] stg = { new[] { "AutostageLimit", aoLastStage.ToString(Inv) } };
            int bad = 0;
            foreach (PartModule core in cores)
            {
                foreach (var pair in new[] { new { m = "MechJebModuleAscentSettings", v = asc }, new { m = "MechJebModuleThrustController", v = thr }, new { m = "MechJebModuleStagingController", v = stg } })
                {
                    object mod = Module(core, pair.m); if (mod == null) { bad++; continue; }
                    foreach (string[] kv in pair.v) { string err; if (!MechJebPresets.SetMember(mod, kv[0], kv[1], out err)) bad++; }
                }
            }
            // pola MechJeba z pliku programu / Ustawienia.cfg: mj.ascent.<pole> = wartość (szukane w Ascent, Thrust, Staging)
            foreach (var kv in Tun.Mj("ascent"))
            {
                bool okSet = false; string err = "";
                foreach (PartModule core in cores)
                    foreach (string mn in new[] { "MechJebModuleAscentSettings", "MechJebModuleThrustController", "MechJebModuleStagingController" })
                    {
                        object mod = Module(core, mn);
                        if (mod != null && MechJebPresets.SetMember(mod, kv.Key, kv.Value, out err)) okSet = true;
                    }
                rep.Add("MechJeb: " + kv.Key + " = " + kv.Value + (okSet ? "" : " – NIE PRZYJĘTO (zła nazwa pola?)"));
            }
            string mj = MechJebAscent(true);
            aoPhase = AO.Ascent; aoStartUT = Planetarium.GetUniversalTime(); nextAoLog = 0; aoRestarted = false; aoNoThrustSince = double.NaN;
            // 1.58: loty Sojuza T do MIR DOS (1.12.2026) – z celem wybranym w KSP MechJeb po odrzucie bloków skręcał
            // (ster odchylenia −1, kurs 62° → 282°), bez celu ta sama rakieta leciała prosto. Na czas wznoszenia cel odznaczamy.
            if (Tun.D("ao.clearTarget") > 0 && vessel.targetObject != null)
            {
                aoHeldTarget = vessel.targetObject;
                FlightGlobals.fetch.SetVesselTarget(null, true);
                FlightLogger.Event("Start na orbitę: cel „" + aoHeldTarget.GetName() + "” odznaczony na czas wznoszenia (ao.clearTarget)");
            }
            vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
            AutoOrbitInfo = "wznoszenie (MechJeb PVG) na " + OrbitLabel(peKm, apKm) + " / " + inc.ToString("F1", Inv) + "°";
            FlightLogger.Event("Start na orbitę: MechJeb PVG ustawiony (początek zakrętu " + pitchStart.ToString("F0", Inv) + " m/s" + (bad > 0 ? ", " + bad + " ustawień nie przyjęto" : "") + "), " + mj);
            return string.Join("\n", rep.ToArray()) + "\n" + mj;
        }

        public static string OrbitLabel(double peKm, double apKm)
        {
            return apKm > peKm + 0.5 ? peKm.ToString("F0", Inv) + " × " + apKm.ToString("F0", Inv) + " km" : peKm.ToString("F0", Inv) + " km (kołowa)";
        }

        /// <summary>Sprawdzenie dla zakładki: ile Δv trzeba na orbitę i ile ma rakieta (bez startu, bez zmian w rakiecie).</summary>
        public static string CheckAutoOrbit(string val, int lastStage = 0)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "Brak statku.";
            CelestialBody b = v.mainBody;
            double pe, ap, inc; FlightPrograms.ParseAutoOrbit(val, b, out pe, out ap, out inc);
            double lat = Math.Abs(v.latitude);
            if (double.IsNaN(inc) || inc < lat) inc = Math.Ceiling(lat * 10) / 10;
            double need = DeltaVPlanner.ToOrbit(b, pe * 1000, ap * 1000, inc);
            double vac; bool ok = StockDeltaV.TotalVacFrom(lastStage, out vac);
            double twr = StockDeltaV.LiftoffTwr();
            string r = "Cel " + OrbitLabel(pe, ap) + ", " + inc.ToString("F1", Inv) + "°: potrzeba ≈ " + need.ToString("F0", Inv) + " m/s";
            if (!ok || vac <= 0) return r + ", rakieta: brak danych Δv.";
            r += ", rakieta" + (lastStage > 0 ? " (stage'e ≥ " + lastStage + ")" : "") + " " + vac.ToString("F0", Inv) + " m/s (TWR " + twr.ToString("F2", Inv) + ") → ";
            r += vac >= need ? "zapas " + (vac - need).ToString("F0", Inv) + " m/s" : "BRAKUJE " + (need - vac).ToString("F0", Inv) + " m/s";
            if (twr > 0 && twr < 1.15) r += "; za mały ciąg na start";
            return r + " (szacunek ±5 %).";
        }

        private object AscentAutopilot()
        {
            object core = Core(); if (core == null) return null;
            object settings = Module(core, "MechJebModuleAscentSettings"); if (settings == null) return null;
            PropertyInfo ap = settings.GetType().GetProperty("AscentAutopilot", Flags);
            return ap != null ? ap.GetValue(settings, null) : null;
        }

        private bool AscentEnabled()
        {
            object a = AscentAutopilot(); if (a == null) return false;
            PropertyInfo en = a.GetType().GetProperty("Enabled", Flags);
            if (en != null) try { return (bool)en.GetValue(a, null); } catch { }
            FieldInfo ef = a.GetType().GetField("enabled", Flags);
            return ef != null && (bool)ef.GetValue(a);
        }

        // Zdarzenia stagingu podczas wznoszenia („Stage o czasie”, z wzorca rakiety albo wpisane ręcznie):
        //   t – czas lotu (wieża SAS T+114 s, owiewka T+157 s, BECO Atlasa), a – wysokość [km], h – gorące rozdzielenie
        //   (zapłon następnego stopnia, gdy pracującemu zostało ≤ v s – Proton, Titan II, N1, CZ-2/3).
        // Odpala zdarzenie tylko, gdy jego stage jest NASTĘPNY w kolejce; gdy już poszedł (MechJeb, ręcznie) – pomija.
        // Zdarzenia na częściach z wzorca rakiety: wcześniejsze wyłączenie środkowych silników, zapłon wybranych silników
        // przed stage'em (verniery), odrzut części o czasie bezpośrednio odłączaczem (pierścień S-II).
        private List<KeyValuePair<double, List<Part>>> aoCutoffs = new List<KeyValuePair<double, List<Part>>>();
        private List<KeyValuePair<double, List<Part>>> aoPreIgn = new List<KeyValuePair<double, List<Part>>>();
        private List<KeyValuePair<double, List<Part>>> aoJett = new List<KeyValuePair<double, List<Part>>>();
        private List<RocketTemplates.JettisonDef> aoJettDef = new List<RocketTemplates.JettisonDef>();
        private List<KeyValuePair<Collider, Collider>> aoGhost = new List<KeyValuePair<Collider, Collider>>();
        private double aoGhostUntil, aoJettWatchT, aoJettNext = 1;
        private List<Part> aoJettWatch = new List<Part>();
        private List<KeyValuePair<double, List<ModuleEngines>>> aoDamageOff = new List<KeyValuePair<double, List<ModuleEngines>>>();
        private int aoMjLimit = int.MinValue;

        private void SetupPartEvents()
        {
            aoCutoffs.Clear(); aoPreIgn.Clear(); aoJett.Clear(); aoJettDef.Clear(); aoMjLimit = int.MinValue; aoGhost.Clear(); aoJettWatch.Clear(); aoJettNext = 1;
            try
            {
                string tn = FlightPrograms.TemplateOverride ?? FlightPrograms.SavedTemplate(vessel.vesselName);
                RocketTemplates.EnsureLoaded();
                List<EngineGroup> gs = EngineGroups.Build(vessel.parts, null);
                RocketTemplates.RocketDef d = string.IsNullOrEmpty(tn) ? RocketTemplates.Best(gs) : tn == "-" ? null : RocketTemplates.Defs.Find(x => x.name == tn);
                if (d == null) return;
                RocketTemplates.Plan pl = RocketTemplates.StagingPlan(d, gs, vessel.parts);
                if (!pl.ok) { FlightLogger.Event("Start na orbitę: wzorzec „" + d.name + "” nie pasuje – " + pl.error); return; }
                aoCutoffs.AddRange(pl.cutoffs); aoPreIgn.AddRange(pl.preIgnites); aoJett.AddRange(pl.jettisons); aoJettDef.AddRange(pl.jettisonDefs); foreach (var jd0 in pl.jettisonDefs) if (jd0 != null) jd0.trig = -1;
                // odrzucane o czasie: wyłącz im odrzut w stage'u (np. pierścień S-II odpadałby razem z zapłonem S-II)
                foreach (var j in aoJett)
                    foreach (Part p in j.Value)
                        foreach (ModuleDecouplerBase m in p.FindModulesImplementing<ModuleDecouplerBase>()) m.staged = false;
                FlightLogger.Event("Start na orbitę: rakieta „" + d.name + "” – " + string.Join("; ", pl.lines.ToArray()));
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] staging z wzorca: " + e); }
        }

        private void PartEventsTick()
        {
            double met = vessel.missionTime;
            for (int i = aoCutoffs.Count - 1; i >= 0; i--)
            {
                if (met < aoCutoffs[i].Key) continue;
                int n = 0;
                foreach (Part p in aoCutoffs[i].Value)
                    if (p != null && p.vessel == vessel)
                        foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                            if (e.EngineIgnited && !e.flameout) { e.Shutdown(); n++; }
                FlightLogger.Event("Start na orbitę: wyłączenie " + n + " środkowych silników T+" + met.ToString("F1", Inv) + " s");
                aoCutoffs.RemoveAt(i);
            }
            for (int i = aoPreIgn.Count - 1; i >= 0; i--)
            {
                double rem = BurnRemaining();
                if (rem < 0 || rem > aoPreIgn[i].Key) continue;
                int n = 0;
                foreach (Part p in aoPreIgn[i].Value)
                    if (p != null && p.vessel == vessel)
                        foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                            if (!e.EngineIgnited) { e.Activate(); n++; }
                FlightLogger.Event("Start na orbitę: wcześniejszy zapłon " + n + " silników, pracującemu stopniowi zostało " + rem.ToString("F1", Inv) + " s");
                aoPreIgn.RemoveAt(i);
            }
            for (int i = aoJett.Count - 1; i >= 0; i--)
            {
                if (met < aoJett[i].Key) continue;
                RocketTemplates.JettisonDef jd = i < aoJettDef.Count ? aoJettDef[i] : null;
                // 1.75: i dopiero nad zadaną wysokością (owiewka N1: T+130 s było jeszcze 63 km i 0,5 kPa – połówki zdmuchiwało na rakietę)
                if (jd != null && jd.alt > 0 && vessel.altitude < jd.alt * 1000) continue;
                // 1.77: delay – odrzut tyle sekund po spełnieniu warunku (osłona L3: najpierw stożki, potem walce)
                if (jd != null && jd.delay > 0) { if (jd.trig < 0) jd.trig = met; if (met < jd.trig + jd.delay) continue; }
                int kick = 0;
                List<Collider> own = null;
                foreach (Part p in aoJett[i].Value)
                    if (p != null && p.vessel == vessel)
                    {
                        if (jd != null && jd.eject > 0) foreach (ModuleDecouple d in p.FindModulesImplementing<ModuleDecouple>()) d.ejectionForce = (float)jd.eject;
                        EngineGroups.Decouple(p);
                        // 1.77: odrzucona część przez chwilę nie zderza się z rakietą. Lot 28.12 16:33: połówki osłony L3 (zaczepione dołem
                        // na barku Bloku V) przy przyspieszeniu ~3 g nie zdążały odejść na bok i zostawały na rakiecie – Blok G zniszczony T+236 s.
                        if (jd == null || jd.ghost > 0)
                        {
                            if (own == null) { own = new List<Collider>(); foreach (Part q in vessel.parts) if (q != null && !aoJett[i].Value.Contains(q)) own.AddRange(q.GetComponentsInChildren<Collider>()); }
                            foreach (Collider a in p.GetComponentsInChildren<Collider>())
                                foreach (Collider b in own) if (a != null && b != null) { Physics.IgnoreCollision(a, b, true); aoGhost.Add(new KeyValuePair<Collider, Collider>(a, b)); }
                            aoGhostUntil = met + (jd == null ? 6 : jd.ghost);
                            aoJettWatch.Add(p); aoJettWatchT = met;
                        }
                        // silniczki odrzutu na odrzucanej części (owiewka N1: paliwo stałe, staging = false – stage by ich nie zapalił)
                        if (jd == null || jd.kick)
                            foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                                if (e.propellants != null && e.propellants.Exists(pr => pr.name == "SolidFuel"))
                                {
                                    // 1.77: silniczki osłony L3 są w craftcie w stage'u wieży SAS (inverseStage 13) – zapalały się i wypalały
                                    // jeszcze na rakiecie (T+130 s), więc przy odrzucie nie było czym odepchnąć (loty 28.12 18:06 i 18:18).
                                    // Teraz: zgaszenie, zatankowanie (kickFuel × pojemność) i ponowny zapłon dopiero po odłączeniu.
                                    if (e.EngineIgnited) e.Shutdown();
                                    e.flameout = false;
                                    if (jd != null && jd.kickThrust > 0 && jd.kickThrust != 1) { e.maxThrust *= (float)jd.kickThrust; e.maxFuelFlow *= (float)jd.kickThrust; }
                                    double kf = jd != null && jd.kickFuel > 0 ? jd.kickFuel : 1;
                                    foreach (PartResource r in p.Resources) if (r.resourceName == "SolidFuel") { r.maxAmount *= kf; r.amount = r.maxAmount; }
                                    e.Activate(); kick++;
                                }
                    }
                FlightLogger.Event("Start na orbitę: odrzut " + aoJett[i].Value.Count + " części T+" + met.ToString("F1", Inv) + " s na " + (vessel.altitude / 1000).ToString("F1", Inv) +
                    " km, q " + (vessel.dynamicPressurekPa).ToString("F2", Inv) + " kPa" + (kick > 0 ? ", silniczki odrzutu: " + kick : ""));
                aoJett.RemoveAt(i); if (i < aoJettDef.Count) aoJettDef.RemoveAt(i);
            }
            // 1.77: koniec „przenikania” odrzuconych części; kontrola, czy naprawdę odeszły od rakiety
            if (aoJettWatch.Count > 0)
            {
                double dt = met - aoJettWatchT;
                if (dt >= aoJettNext)
                {
                    // 1.77: środek masy odrzuconej części względem osi rakiety (początek modelu połówki osłony leży na osi rakiety – mylił pomiar)
                    Vector3d ax = vessel.ReferenceTransform.up, c0 = vessel.CoMD; double latMin = double.MaxValue, axl = 0; int n = 0;
                    foreach (Part p in aoJettWatch) if (p != null && p.vessel != vessel && p.rb != null)
                    {
                        Vector3d d = (Vector3d)p.rb.worldCenterOfMass - c0; double a = Vector3d.Dot(d, ax); double lat = (d - ax * a).magnitude;
                        if (lat < latMin) { latMin = lat; axl = a; } n++;
                    }
                    if (n > 0) FlightLogger.Event("Start na orbitę: odrzucone części po " + dt.ToString("F0", Inv) + " s – najbliższa " + latMin.ToString("F0", Inv) + " m od osi rakiety, " +
                        (axl >= 0 ? axl.ToString("F0", Inv) + " m przed" : (-axl).ToString("F0", Inv) + " m za") + " środkiem masy" + (latMin < 6 && Math.Abs(axl) < 80 ? " – UWAGA: nie odeszły!" : ""));
                    aoJettNext = aoJettNext < 2 ? 2 : aoJettNext < 5 ? 5 : aoJettNext < 10 ? 10 : 1e9;
                    if (aoJettNext > 1e8) { aoJettWatch.Clear(); aoJettNext = 1; }
                }
            }
            // KSP po każdej zmianie statków (odłączenie) przelicza ignorowanie kolizji i potrafi je przywrócić – lot 18:06:
            // połówka walca uderzyła w Blok V mimo „przenikania”. Dlatego ignorowanie ponawiane w każdym kroku fizyki.
            if (aoGhost.Count > 0 && met < aoGhostUntil)
                foreach (var g in aoGhost) if (g.Key != null && g.Value != null) Physics.IgnoreCollision(g.Key, g.Value, true);
            if (aoGhost.Count > 0 && met >= aoGhostUntil)
            {
                foreach (var g in aoGhost) if (g.Key != null && g.Value != null) Physics.IgnoreCollision(g.Key, g.Value, false);
                aoGhost.Clear();
            }
            // 1.75: po gorącym rozdzieleniu – przywrócenie niszczenia strumieniem silnikom nowego stopnia
            for (int i = aoDamageOff.Count - 1; i >= 0; i--)
            {
                if (met < aoDamageOff[i].Key) continue;
                foreach (ModuleEngines e in aoDamageOff[i].Value) if (e != null) e.exhaustDamage = true;
                aoDamageOff.RemoveAt(i);
            }
        }

        /// <summary>
        /// 1.75: MechJeb (autostage) odpala każdy stage, który nie zrzuca pracującego silnika ani paliwa – w N1 zaraz po gorącym
        /// rozdzieleniu Bloku B odpalił też wieżę SAS i osłonę (lot 28.12 03:46, T+116 s, 52 km, q 1,7 kPa), choć wzorzec chciał T+130 s.
        /// Dopóki czeka zdarzenie „o czasie / na wysokości” dla stage'u X, limit autostage MechJeba = X+1 (nie odpali X).
        /// </summary>
        private void HoldMjAutostage()
        {
            int lim = aoLastStage;
            foreach (FlightPrograms.StageEv ev in aoStageAt)
                if (!ev.done && (ev.kind == 't' || ev.kind == 'a') && ev.stage >= aoLastStage && ev.stage < vessel.currentStage)
                    lim = Math.Max(lim, ev.stage + 1);
            if (lim == aoMjLimit) return;
            aoMjLimit = lim;
            foreach (Part p in vessel.parts)
                foreach (PartModule pm in p.Modules)
                    if (pm.GetType().Name == "MechJebCore")
                    {
                        object st = Module(pm, "MechJebModuleStagingController"); string err;
                        if (st != null) MechJebPresets.SetMember(st, "AutostageLimit", lim.ToString(Inv), out err);
                    }
            FlightLogger.Event("Start na orbitę: limit autostage MechJeba = " + lim + (lim > aoLastStage ? " (stage " + (lim - 1) + " czeka na swój czas/wysokość)" : ""));
        }

        private void StageEventsTick()
        {
            foreach (FlightPrograms.StageEv ev in aoStageAt)
            {
                if (ev.done) continue;
                int next = vessel.currentStage - 1;
                if (next < ev.stage)
                {
                    ev.done = true;
                    FlightLogger.Event("Start na orbitę: zdarzenie " + ev.kind + ev.v.ToString("0.#", Inv) + ":" + ev.stage + " pominięte – stage " + ev.stage + " już odpalony");
                    continue;
                }
                if (next != ev.stage || ev.stage < aoLastStage) continue;
                bool fire = false; string why = "";
                if (ev.kind == 't') { fire = vessel.missionTime >= ev.v; why = "T+" + vessel.missionTime.ToString("F0", Inv) + " s"; }
                else if (ev.kind == 'a') { fire = vessel.altitude >= ev.v * 1000; why = "wysokość " + (vessel.altitude / 1000).ToString("F1", Inv) + " km"; }
                else if (ev.kind == 'h')
                {
                    // 1.75: gorące rozdzielenie jak w prawdziwej rakiecie – najpierw zapłon silników nowego stopnia PRZY
                    // połączonych stopniach (gazy uchodzą przez kratownicę), odrzut dopiero, gdy niższy stopień się wypali.
                    // Wcześniej stage zapłonu odpalał od razu też odłączacz (w N1 są w jednym stage'u): Blok A z 24 NK-15 na pełnym
                    // ciągu dostawał wolną drogę i wbijał się w Blok B (lot 28.12 03:46: „rn.n1.blocka Exploded” 0,4 s po rozdzieleniu).
                    if (!ev.hotLit)
                    {
                        double rem = BurnRemaining();
                        if (rem < 0 || rem > ev.v) continue;
                        ev.hotLit = true; ev.hotT = vessel.missionTime;
                        ev.hotNew = new List<ModuleEngines>(); ev.hotOld = new List<ModuleEngines>();
                        foreach (Part p in vessel.parts)
                            foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                            {
                                bool solid = e.propellants != null && e.propellants.Exists(pr => pr.name == "SolidFuel");
                                // 1.76: także silniki stage'u już zapalone przez kogoś innego – i tak czekamy na wypalenie niższego
                                if (p.inverseStage == ev.stage && !solid) ev.hotNew.Add(e);
                                else if (e.EngineIgnited && !e.flameout && !solid) ev.hotOld.Add(e);
                            }
                        if (ev.hotNew.Count == 0) { fire = true; why = "gorące rozdzielenie (stage " + ev.stage + " bez silników do zapłonu), zostało " + rem.ToString("F1", Inv) + " s"; }
                        else
                        {
                            foreach (ModuleEngines e in ev.hotNew) { e.exhaustDamage = false; if (!e.EngineIgnited) e.Activate(); }
                            // strumień nowego stopnia nie niszczy niższego (połączonego, a potem odlatującego) przez 12 s
                            aoDamageOff.Add(new KeyValuePair<double, List<ModuleEngines>>(vessel.missionTime + ev.v + 12, new List<ModuleEngines>(ev.hotNew)));
                            FlightLogger.Event("Start na orbitę: gorące rozdzielenie – zapłon " + ev.hotNew.Count + " silników stage'u " + ev.stage +
                                " przy połączonych stopniach, niższemu zostało " + rem.ToString("F1", Inv) + " s");
                            continue;
                        }
                    }
                    else
                    {
                        bool oldOn = false;
                        foreach (ModuleEngines e in ev.hotOld)
                            if (e != null && e.vessel == vessel && e.EngineIgnited && !e.flameout && e.finalThrust > 0.02f * e.maxThrust) oldOn = true;
                        double since = vessel.missionTime - ev.hotT;
                        fire = !oldOn || since > ev.v + 4;
                        why = "gorące rozdzielenie – odrzut " + since.ToString("F1", Inv) + " s po zapłonie (" + (oldOn ? "limit czasu" : "niższy stopień wypalony") + ")";
                    }
                }
                if (!fire) continue;
                ev.done = true;
                StageManager.ActivateNextStage();
                FlightLogger.Event("Start na orbitę: stage " + ev.stage + " – " + why);
                return;   // jeden stage na klatkę
            }
        }

        /// <summary>Najkrótszy pozostały czas pracy pracujących silników, które zostaną odrzucone: paliwo za ich odłączaczem ÷ obecny przepływ.
        /// −1 = nic nie pracuje.</summary>
        private double BurnRemaining()
        {
            float thr = vessel.ctrlState != null ? vessel.ctrlState.mainThrottle : 1f;
            if (thr <= 0.01f) return -1;
            var byDec = new Dictionary<Part, List<Part>>();
            foreach (Part p in vessel.parts)
            {
                bool on = false;
                foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                    if (e.EngineIgnited && !e.flameout && e.propellants != null && !e.propellants.Exists(pr => pr.name == "SolidFuel")) on = true;
                if (!on) continue;
                Part d = EngineGroups.JettisonDecoupler(p);
                if (d == null) continue;
                List<Part> l; if (!byDec.TryGetValue(d, out l)) byDec[d] = l = new List<Part>();
                l.Add(p);
            }
            double best = -1;
            foreach (var kv in byDec)
            {
                double flow = 0;
                foreach (Part p in kv.Value) flow += EngineGroups.MassFlow(p);
                flow *= thr;
                if (flow <= 0) continue;
                double rem = EngineGroups.FuelMass(vessel.parts, kv.Key, EngineGroups.PropellantNames(kv.Value)) / flow;
                if (best < 0 || rem < best) best = rem;
            }
            return best;
        }

        /// <summary>1.71: stan prowadzenia MechJeba („Stable Guidance…”, „Guidance not converged”…) – do dziennika.</summary>
        private string AscentStatus()
        {
            try
            {
                object core = Core(); object st = core != null ? Module(core, "MechJebModuleAscentSettings") : null;
                PropertyInfo ap = st != null ? st.GetType().GetProperty("AscentAutopilot", Flags) : null;
                object a = ap != null ? ap.GetValue(st, null) : null;
                if (a == null) return "?";
                FieldInfo f = a.GetType().GetField("Status", Flags);
                return f != null ? (f.GetValue(a) as string ?? "") : "?";
            }
            catch { return "?"; }
        }

        private void AutoOrbitTick()
        {
            CelestialBody b = vessel.mainBody; Orbit o = vessel.orbit;
            double now = Planetarium.GetUniversalTime();
            double atmTop = b.atmosphere ? b.atmosphereDepth : 0;
            if (aoPhase == AO.Ascent)
            {
                AutoOrbitInfo = "wznoszenie: apogeum " + (o.ApA / 1000).ToString("F0", Inv) + " km, perygeum " + (o.PeA / 1000).ToString("F0", Inv) + " km, cel " + aoAlt.ToString("F0", Inv) + " km";
                if (now > nextAoLog) { nextAoLog = now + 20; FlightLogger.Event("Start na orbitę: " + AutoOrbitInfo + " | MechJeb: " + AscentStatus()); }
                // Stage o czasie (np. wieża SAS T+114 s, owiewka T+157 s – MechJeb ich nie odpali, bo nic się wtedy nie wypala).
                // Odpala tylko, gdy NASTĘPNY stage to dokładnie ten z listy – jeśli już poszedł (MechJeb, ręcznie), pomija.
                StageEventsTick();
                PartEventsTick();
                HoldMjAutostage();
                // 1.71.3: strażnik – MechJeb włączony, silnik zapalony, a ciągu brak (gaz 0) przez 8 s poniżej orbity: jednorazowy restart
                // MechJeba (lot 27.12 03:05: PVG z niepoliczonymi stopniami trzymał gaz 0 przez cały lot II stopnia)
                if (aoPhase == AO.Ascent && now - aoStartUT > 5 && AscentEnabled() && AnyEngineLit() && EngineThrustKN() < 0.01 && o.PeA < atmTop)
                {
                    if (double.IsNaN(aoNoThrustSince)) aoNoThrustSince = now;
                    else if (now - aoNoThrustSince > 8 && !aoRestarted)
                    {
                        aoRestarted = true; aoNoThrustSince = double.NaN;
                        FlightLogger.Event("Start na orbitę: MechJeb trzyma gaz 0 przy zapalonym silniku (" + AscentStatus() + ") – restart MechJeba");
                        MechJebAscent(false); MechJebAscent(true); aoStartUT = now;
                    }
                }
                else aoNoThrustSince = double.NaN;
                bool mjOff = now - aoStartUT > 10 && !AscentEnabled();
                bool fuelOut = now - aoStartUT > 30 && EngineThrustKN() < 0.01 && vessel.currentStage <= aoLastStage && vessel.altitude > atmTop;
                bool inOrbit = o.PeA > atmTop + 5000 && EngineThrustKN() < 0.01 && now - aoStartUT > 30;
                // 1.42.2 (Sojuz 7K-T 25.11): MechJeb wszedł na orbitę 200 km i nie wyłączył silnika – Blok I palił do końca
                // paliwa i zrobił 200 × 3079 km. Gdy perygeum jest już nad atmosferą, a apogeum doszło do celu – wyłączamy sami,
                // resztę (podniesienie perygeum do celu) robi „domykanie orbity”.
                // tylko awaryjnie: apogeum UCIEKA ponad cel (lot 16:20: 209 → 297 km w 2 s). Gdy apogeum stoi przy celu, MechJeb
                // sam kończy (lot 17:13: wyłączenie przy 141 × 222 km było za wczesne – jemu brakowało 1–2 s).
                bool overshoot = now - aoStartUT > Tun.D("ao.overshootAfter") && o.PeA > atmTop && o.ApA >= aoAp * 1000 + Math.Max(Tun.D("ao.overshootMinKm") * 1000, aoAp * 1000 * Tun.D("ao.overshootFrac")) && EngineThrustKN() > 0.01;
                if (!(mjOff || fuelOut || inOrbit || overshoot)) return;
                MechJebAscent(false);
                if (overshoot)
                {
                    vessel.ctrlState.mainThrottle = 0f; FlightInputHandler.state.mainThrottle = 0f;
                    FlightLogger.Event("Start na orbitę: apogeum doszło do celu przy perygeum nad atmosferą (" + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km) – wyłączam silnik, MechJeb nie wyłączył");
                }
                bool good = o.PeA > atmTop + 5000 && Math.Abs(o.ApA / 1000 - aoAp) < aoAp * 0.1 + 10 && Math.Abs(o.PeA / 1000 - aoAlt) < aoAlt * 0.1 + 10 && Math.Abs(o.inclination - aoInc) < 1.0;
                if (good)
                {
                    aoPhase = AO.Done; AutoOrbitInfo = "na orbicie " + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km, " + o.inclination.ToString("F1", Inv) + "°";
                    FlightLogger.Event("Start na orbitę: " + AutoOrbitInfo + ", Δv zostało " + (StockDeltaV.TotalVacFrom(aoLastStage, out double rest) ? rest.ToString("F0", Inv) : "?") + " m/s");
                    ScreenMessages.PostScreenMessage("Na orbicie: " + AutoOrbitInfo, 6f, ScreenMessageStyle.UPPER_CENTER);
                    SeparatePayload();
                    return;
                }
                if (o.eccentricity >= 1 || vessel.altitude < atmTop * 0.6) { aoPhase = AO.Failed; AutoOrbitInfo = "wznoszenie przerwane nisko – rakieta nie dała rady"; FlightLogger.Event("Start na orbitę: " + AutoOrbitInfo); return; }
                FlightLogger.Event("Start na orbitę: MechJeb skończył przy " + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km – domykam orbitę");
                aoPhase = AO.Finish;
                // 1.47.3 (lot 27.11 15:28): Blok I wypalony przy −562 × 193 km, tuż za apogeum. Domykanie czekało na NASTĘPNE
                // apogeum (za ~80 min, po drodze atmosfera) – statek spadł, choć KTDU miało 386 m/s. Teraz: tor suborbitalny
                // i rakieta pusta → od razu oddzielenie statku i domykanie jego silnikiem; ОДУ-1 natychmiast, gdy już po apogeum.
                if (o.PeA < atmTop && aoLastStage > 0 && vessel.currentStage == aoLastStage && (fuelOut || EngineThrustKN() < 0.01 && !RocketHasFuel()))
                {
                    FlightLogger.Event("Start na orbitę: rakieta bez paliwa na torze suborbitalnym – oddzielam statek, orbitę domknie jego silnik (od razu)");
                    SeparatePayload();
                    aoFinishAfterSep = true;
                    return;
                }
                double incT = Math.Abs(o.inclination - aoInc) < 1.0 ? o.inclination : aoInc;
                StartManeuver(aoAlt, aoAp, incT);
                return;
            }
            if (aoPhase == AO.Finish)
            {
                if (aoFinishAfterSep)
                {
                    AutoOrbitInfo = "oddzielanie statku – potem domknięcie orbity jego silnikiem";
                    if (!double.IsNaN(sepPayloadUT) || vessel.currentStage >= aoLastStage) return;
                    aoFinishAfterSep = false; mUrgent = true;
                    StartManeuver(aoAlt, aoAp, Math.Abs(o.inclination - aoInc) < 1.0 ? o.inclination : aoInc);
                    return;
                }
                AutoOrbitInfo = "domykanie orbity: " + ManeuverInfo;
                if (mph == MPh.Done)
                {
                    aoPhase = AO.Done; AutoOrbitInfo = "na orbicie " + (o.PeA / 1000).ToString("F0", Inv) + " × " + (o.ApA / 1000).ToString("F0", Inv) + " km, " + o.inclination.ToString("F1", Inv) + "°";
                    FlightLogger.Event("Start na orbitę: " + AutoOrbitInfo);
                    ScreenMessages.PostScreenMessage("Na orbicie: " + AutoOrbitInfo, 6f, ScreenMessageStyle.UPPER_CENTER);
                    SeparatePayload();
                }
            }
        }
    }
}
