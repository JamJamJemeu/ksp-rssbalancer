using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Programy lotu (cyklogramy) z plików GameData/RSSBalancer/PluginData/Programs/*.cfg.
    /// Program to lista kroków wykonywanych po kolei: krok czeka na swój warunek (when), potem jednorazowo
    /// wykonuje akcje (log, staging, ciąg grup silników, preset/autopilot MechJeba, trzymanie kursu, SAS/RCS).
    ///
    ///   FLIGHT_PROGRAM
    ///   {
    ///       name = …
    ///       description = …
    ///       STEP
    ///       {
    ///           name = Max-Q
    ///           when = q > 25 & met > 20        // warunki łączone „&”; zmienne niżej
    ///           delay = 0                        // s od aktywacji poprzedniego kroku, zanim sprawdzimy warunek
    ///           log = …                          // wpis do dziennika lotu
    ///           thrust.boosters = 80             // % ciągu grupy (boosters / core / upper / all)
    ///           throttle = 1                     // główna przepustnica 0–1
    ///           stage = 1                        // ile razy wcisnąć spację
    ///           stageTo = 2                      // stage'uj, dopóki obecny stage > 2
    ///           mechjebPreset = nazwa            // preset z zakładki MechJeb
    ///           mechjebInc = target | <°>        // nachylenie PVG MechJeba (po mechjebPreset), target = cel z wyrzutni
    ///           mechjebAscent = on / off         // włącz / wyłącz Ascent Guidance MechJeba
    ///           autoOrbit = auto auto [dopasuj]  // dowolna rakieta na orbitę: analiza stopni, PVG MechJeba, domknięcie orbity
    ///                                            // (wys. km / nachylenie °, „auto” = niska orbita / szerokość startu; „dopasuj” – ignorowane, program nie zmienia rakiety)
    ///           attitude = 90 85 / off           // kurs i pochylenie [°] przez MechJeba (powierzchniowo), off = zwolnij
    ///           orient = retrograde | prograde | normal | antinormal | radialout | radialin | srfvel <AoA> <odchylenie> <przechylenie> | off
    ///           burn = on / off                  // pełny ciąg, gdy statek jest ustawiony (błąd < 5°)
    ///           warp = stop
    ///           sas = on / off,  rcs = on / off
    ///       }
    ///   }
    ///
    /// Zmienne w „when”: met [s], alt [km], speed [m/s pow.], vspeed, orbspeed, apo [km], peri [km], q [kPa],
    /// qfalling (1 po minięciu max-Q), g, stage, boosters / core / upper (ile silników grupy pracuje), always,
    /// timetoap, timetope [s], lat, lon, mach, aligned, siteangle [°], sitexrange [km] (miejsce „site = lat lon” w programie).
    /// </summary>
    public static class FlightPrograms
    {
        public class Step
        {
            public string name;
            public ConfigNode node;
            public double activatedAt = -1;
            // „delay” i „when” czytane raz przy wczytaniu (sprawdzane w każdej klatce fizyki)
            public double delay;
            public string when = "always";
        }

        private static double StepDelay(ConfigNode s)
        {
            string v = s.GetValue("delay"); double d;
            return v != null && double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        public class Program
        {
            public string name, file;
            public ConfigNode node;
            public readonly List<string> description = new List<string>();
            public readonly List<Step> steps = new List<Step>();
            /// <summary>1.72.4: „requires = regex” (może być kilka) – części, które statek musi mieć, żeby program do niego pasował.</summary>
            public readonly List<string> requires = new List<string>();
        }

        /// <summary>Wpisy „requires” programu, których statek nie spełnia (pusta lista = pasuje albo program nic nie wymaga).</summary>
        public static List<string> MissingParts(Program p, Vessel v)
        {
            List<string> miss = new List<string>();
            if (p == null || v == null) return miss;
            foreach (string r in p.requires)
            {
                System.Text.RegularExpressions.Regex rx;
                try { rx = new System.Text.RegularExpressions.Regex(r, System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
                catch { miss.Add(r + " (zły regex)"); continue; }
                if (!v.parts.Exists(x => x != null && x.partInfo != null && rx.IsMatch(x.partInfo.name))) miss.Add(r);
            }
            return miss;
        }

        public static readonly List<Program> Programs = new List<Program>();
        /// <summary>Rośnie przy każdym Reload – okna trzymające kopię listy (np. nazwy programów) wiedzą, kiedy ją odświeżyć.</summary>
        public static int Version { get; private set; }

        /// <summary>Orbita wpisana w zakładce Program („pe-ap nachylenie”, puste = jak w pliku) – zastępuje wartość „autoOrbit” z pliku.</summary>
        public static string AutoOrbitOverride = "";
        /// <summary>Ostatni stage rakiety wpisany w zakładce Program (−1 = jak w pliku programu / zapamiętany dla statku).</summary>
        public static int LastStageOverride = -1;
        /// <summary>Zdarzenia „stage o czasie” wpisane w zakładce Program, np. „114:8 157:6” (null = jak zapamiętane / w pliku).</summary>
        public static string StageAtOverride = null;
        /// <summary>Wzorzec rakiety wybrany w zakładce Program (null = zapamiętany dla statku / rozpoznany).</summary>
        public static string TemplateOverride = null;

        public static string SavedStageAt(string ship)
        {
            try
            {
                if (string.IsNullOrEmpty(ship) || !File.Exists(ShipsFile)) return null;
                ConfigNode root = ConfigNode.Load(ShipsFile);
                if (root == null) return null;
                foreach (ConfigNode n in root.GetNodes("RAKIETA"))
                    if (n.GetValue("ship") == ship) return n.GetValue("stageAt");
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] rakiety.cfg: " + e.Message); }
            return null;
        }

        /// <summary>1.60.1: węzeł RAKIETA danego statku z rakiety.cfg (albo null). Klucze z kropką (ao.*, mj.ascent.*, rdv.* …)
        /// to ustawienia programu tylko dla tej rakiety – Tun.Load stosuje je po pliku programu.</summary>
        public static ConfigNode SavedShipNode(string ship)
        {
            try
            {
                if (string.IsNullOrEmpty(ship) || !File.Exists(ShipsFile)) return null;
                ConfigNode root = ConfigNode.Load(ShipsFile);
                if (root == null) return null;
                foreach (ConfigNode n in root.GetNodes("RAKIETA"))
                    if (n.GetValue("ship") == ship) return n;
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] rakiety.cfg: " + e.Message); }
            return null;
        }

        public static void SaveStageAt(string ship, string stageAt)
        {
            if (string.IsNullOrEmpty(ship) || stageAt == null) return;
            try
            {
                ConfigNode root = File.Exists(ShipsFile) ? (ConfigNode.Load(ShipsFile) ?? new ConfigNode()) : new ConfigNode();
                ConfigNode hit = null;
                foreach (ConfigNode n in root.GetNodes("RAKIETA")) if (n.GetValue("ship") == ship) hit = n;
                if (hit == null) { hit = root.AddNode("RAKIETA"); hit.AddValue("ship", ship); }
                hit.SetValue("stageAt", stageAt.Trim(), true);
                root.Save(ShipsFile);
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] rakiety.cfg: " + e.Message); }
        }

        /// <summary>Zdarzenie stagingu: kind 't' = czas lotu [s], 'a' = wysokość [km], 'h' = gorące rozdzielenie (zostało ≤ v s pracy stopnia).</summary>
        public class StageEv { public char kind; public double v; public int stage; public bool done;
            // 1.75: gorące rozdzielenie w dwóch krokach – najpierw zapłon (hotLit), potem odrzut po wypaleniu niższego stopnia
            public bool hotLit; public double hotT; public List<ModuleEngines> hotNew, hotOld; }

        /// <summary>„114:8 a110:6 h1.5:7” → zdarzenia (bez litery = czas lotu). Błędne pozycje pomija.</summary>
        public static List<StageEv> ParseStageAt(string txt)
        {
            var list = new List<StageEv>();
            if (string.IsNullOrEmpty(txt)) return list;
            foreach (string w0 in txt.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string w = w0.Trim();
                char k = 't';
                if (w.Length > 0 && char.IsLetter(w[0])) { k = char.ToLowerInvariant(w[0]); w = w.Substring(1); }
                if (k != 't' && k != 'a' && k != 'h') continue;
                string[] a = w.Split(':');
                double t; int st;
                if (a.Length == 2 && double.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out t) && int.TryParse(a[1], out st) && t > 0 && st >= 0)
                    list.Add(new StageEv { kind = k, v = t, stage = st });
            }
            // kolejność: od najwyższego stage'a (najwcześniejszego)
            list.Sort((x, y) => y.stage != x.stage ? y.stage.CompareTo(x.stage) : x.v.CompareTo(y.v));
            return list;
        }

        public static string SavedTemplate(string ship)
        {
            try
            {
                if (string.IsNullOrEmpty(ship) || !File.Exists(ShipsFile)) return null;
                ConfigNode root = ConfigNode.Load(ShipsFile);
                if (root == null) return null;
                foreach (ConfigNode n in root.GetNodes("RAKIETA"))
                    if (n.GetValue("ship") == ship) return n.GetValue("template");
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] rakiety.cfg: " + e.Message); }
            return null;
        }

        public static void SaveTemplate(string ship, string template)
        {
            if (string.IsNullOrEmpty(ship) || template == null) return;
            try
            {
                ConfigNode root = File.Exists(ShipsFile) ? (ConfigNode.Load(ShipsFile) ?? new ConfigNode()) : new ConfigNode();
                ConfigNode hit = null;
                foreach (ConfigNode n in root.GetNodes("RAKIETA")) if (n.GetValue("ship") == ship) hit = n;
                if (hit == null) { hit = root.AddNode("RAKIETA"); hit.AddValue("ship", ship); }
                hit.SetValue("template", template.Trim(), true);
                root.Save(ShipsFile);
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] rakiety.cfg: " + e.Message); }
        }

        // Ostatni stage rakiety zapamiętany dla każdego statku (nazwa) – PluginData/rakiety.cfg, zapisywany sam przy starcie.
        // Nie da się go wykryć automatycznie: Blok L pod Mołnią i silnik Sojuza pod kapsułą wyglądają w drzewie części tak samo,
        // a pierwszy jest rakietą, drugi statkiem. Dlatego wpisuje się raz w oknie, bez plików i bez restartu.
        private static string ShipsFile { get { return Paths.InPluginData("rakiety.cfg"); } }

        public static int SavedLastStage(string ship)
        {
            try
            {
                if (string.IsNullOrEmpty(ship) || !File.Exists(ShipsFile)) return -1;
                ConfigNode root = ConfigNode.Load(ShipsFile);
                if (root == null) return -1;
                foreach (ConfigNode n in root.GetNodes("RAKIETA"))
                {
                    int v;
                    if (n.GetValue("ship") == ship && int.TryParse((n.GetValue("lastStage") ?? "").Trim(), out v)) return Math.Max(0, v);
                }
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] rakiety.cfg: " + e.Message); }
            return -1;
        }

        public static void SaveLastStage(string ship, int stage)
        {
            if (string.IsNullOrEmpty(ship)) return;
            try
            {
                ConfigNode root = File.Exists(ShipsFile) ? (ConfigNode.Load(ShipsFile) ?? new ConfigNode()) : new ConfigNode();
                ConfigNode hit = null;
                foreach (ConfigNode n in root.GetNodes("RAKIETA")) if (n.GetValue("ship") == ship) hit = n;
                if (hit == null) { hit = root.AddNode("RAKIETA"); hit.AddValue("ship", ship); }
                hit.SetValue("lastStage", stage.ToString(CultureInfo.InvariantCulture), true);
                root.Save(ShipsFile);
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] rakiety.cfg: " + e.Message); }
        }
        /// <summary>Start w oknie startowym pod lądowanie w dzień – program powrotu wtedy szuka przelotu w dzień.</summary>
        public static bool DaylightMission;

        public static bool HasAutoOrbit(Program p)
        {
            if (p == null) return false;
            foreach (Step s in p.steps) if (s.node.HasValue("autoOrbit") || s.node.HasValue("autoorbit")) return true;
            return false;
        }

        /// <summary>„lastStage = N” przy autoOrbit: rakieta to stage'e ≥ N (MechJeb nie odpali niższych, Δv liczone bez statku).</summary>
        public static int LastStageFromFile(Program p)
        {
            if (p == null) return 0;
            foreach (Step s in p.steps)
            {
                string v = s.node.GetValue("lastStage") ?? s.node.GetValue("laststage");
                int n; if (v != null && int.TryParse(v.Trim(), out n) && n > 0) return n;
            }
            return 0;
        }

        public static string AutoOrbitFromFile(Program p)
        {
            if (p == null) return "";
            foreach (Step s in p.steps) { string v = s.node.GetValue("autoOrbit") ?? s.node.GetValue("autoorbit"); if (v != null) return v; }
            return "";
        }

        /// <summary>Rozbiór „autoOrbit”: „pe[-ap|xap] [nachylenie]”, „auto” = niska orbita / szerokość startu.
        /// Zwraca perygeum i apogeum [km] (ap ≥ pe) i nachylenie [°] (NaN = auto).</summary>
        public static void ParseAutoOrbit(string val, CelestialBody b, out double peKm, out double apKm, out double inc)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            string[] w = (val ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            peKm = 0; apKm = 0; inc = double.NaN;
            if (w.Length > 0 && w[0].ToLowerInvariant() != "auto")
            {
                string[] pa = w[0].Split(new[] { '-', 'x', 'X', '×', '/' }, StringSplitOptions.RemoveEmptyEntries);
                double v;
                if (pa.Length > 0 && double.TryParse(pa[0], NumberStyles.Float, inv, out v)) peKm = v;
                if (pa.Length > 1 && double.TryParse(pa[1], NumberStyles.Float, inv, out v)) apKm = v;
            }
            if (peKm <= 0) peKm = b.atmosphere ? Math.Max(b.atmosphereDepth / 1000 + 60, Math.Round(b.atmosphereDepth / 1000 * 1.4)) : DeltaVPlanner.LowOrbitAlt(b) / 1000;
            if (apKm < peKm) { if (apKm > 0) { double t = apKm; apKm = peKm; peKm = t; } else apKm = peKm; }
            double iv;
            if (w.Length > 1 && w[1].ToLowerInvariant() != "auto" && double.TryParse(w[1], NumberStyles.Float, inv, out iv)) inc = iv;
        }

        public static string Folder
        {
            get { return Paths.InPluginData("Programs"); }
        }

        public static void Reload()
        {
            VehicleProfile.Reload();
            Version++;
            Programs.Clear();
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (string f in Directory.GetFiles(Folder, "*.cfg"))
                {
                    ConfigNode root = ConfigNode.Load(f);
                    if (root == null) continue;
                    foreach (ConfigNode n in root.GetNodes("FLIGHT_PROGRAM"))
                    {
                        Program p = new Program { node = n, file = Path.GetFileName(f), name = n.GetValue("name") ?? Path.GetFileNameWithoutExtension(f) };
                        foreach (string d in n.GetValues("description")) p.description.Add(d);
                        foreach (string r in n.GetValues("requires")) { string t = r.Split(new[] { "//" }, StringSplitOptions.None)[0].Trim(); if (t.Length > 0) p.requires.Add(t); }
                        int i = 0;
                        foreach (ConfigNode s in n.GetNodes("STEP"))
                            p.steps.Add(new Step { node = s, name = s.GetValue("name") ?? ("krok " + (++i)), delay = StepDelay(s), when = s.GetValue("when") ?? "always" });
                        Programs.Add(p);
                    }
                }
            }
            catch (Exception e) { Debug.Log("[RSSBalancer] FlightPrograms.Reload: " + e); }
        }
    }
}
