using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Stałe statku do wejścia w atmosferę i podejścia (1.41.3). Algorytmy są wspólne (równowagowy lot ślizgowy przy
    /// wejściu, okrąg HAC, stroma ścieżka) – zmieniają się tylko liczby, które opisują dany statek. Pliki:
    /// GameData/RSSBalancer/PluginData/Vehicles/*.cfg (węzeł VEHICLE), program lotu wybiera „vehicle = nazwa”.
    /// Bez „vehicle” albo przy brakującym kluczu – wartości Burana (te same, co wcześniej były w kodzie).
    /// Tabele: pary „x:y” rozdzielone spacjami, rosnąco po x.
    /// </summary>
    public class VehicleProfile
    {
        public string name = "Buran (wbudowany)";
        public double stallEas = 70, stallMass = 75;                // prędkość przeciągnięcia EAS [m/s] przy masie [t]
        public double[] aoaX = { 2, 5, 12 }, aoaY = { 10, 22, 39 };  // kąt natarcia przy wejściu od Macha [°]
        public double[] entLdX = { 0, 320, 580, 900, 1240, 1650, 2600, 3000, 3400, 3900, 4900, 5700, 6500, 7600 };   // prędkość [m/s]
        public double[] entLdY = { 1.4, 1.42, 1.73, 1.67, 1.54, 1.52, 1.55, 1.45, 1.15, 1.0, 1.0, 0.9, 0.82, 0.78 }; // doskonałość przy wejściu
        public double[] entBetaX = null, entBetaY = null;   // 1.71.3: współczynnik balistyczny m/(Cd·S) [kg/m²] od prędkości – jest: zasięg całkowaniem toru
        public bool entLdOwn;                                // tabela entryLD z profilu (nie Burana)
        public double[] glideX = { 70, 90, 130, 170, 220 }, glideY = { 4.6, 5.2, 3.8, 3.0, 2.3 };                    // EAS → doskonałość (poddźwiękowo)
        public double[] machX = { 0.5, 0.55, 0.6, 0.9, 0.95, 1.05, 1.3 }, machY = { 1.0, 0.97, 0.75, 0.7, 0.5, 0.4, 0.4 }; // mnożnik od Macha
        public double steepDeg = 19, steepAim = 2500;               // stroma ścieżka [°], punkt celowania przed progiem [m]
        public double hacBank = 28;                                 // przechylenie na okręgu HAC [°]
        // --- samolot: krąg, start, podejście (1.66). Domyślne = liczby Burana/OK-GLI, które dotąd były w kodzie.
        public bool powered = false;                                // podejście z silnikiem i automatem ciągu (MiG-105), zamiast szybowania (Buran)
        public double appEas = 140, appEasK = 1.6;                  // EAS na ścieżce: max(appEas, appEasK × przeciągnięcie) [m/s]
        public double brakeEas = 155;                               // hamulec aerodynamiczny powyżej tej EAS [m/s]
        public double belowPathDeg = 10;                            // poniżej ścieżki: najwyżej takie opadanie [°] (0 = lot poziomy)
        public double flareH = 450, flareDeg = 1.5, flareTd = 600;  // wyrównanie wstępne od wysokości [m] na ścieżkę [°], przyziemienie za progiem [m]
        public double flareFinal = 30, tdVs = 1.5;                  // wyrównanie końcowe od [m], najmniejsze opadanie przy przyziemieniu [m/s]
        public double flareEasK = 1.15;                             // EAS w wyrównaniu = × przeciągnięcie
        public double flareTime = 0, flareFinalTime = 0;            // 1.67.1: wyrównanie najpóźniej tyle s przed ziemią przy bieżącym opadaniu (0 = tylko wysokości)
        public double wheelBrakeV = 70;                             // hamulce kół i spadochron poniżej tej prędkości [m/s]
        public double gearH = 300;                                  // podwozie wypuszczane poniżej [m nad terenem]
        public double patSpeedK = 1.9;                              // prędkość w kręgu = × przeciągnięcie (EAS)
        public double patWidthPad = 6000, patUpwind = 3000, patBasePad = 3000;   // krąg: zapas szerokości, prosta za pasem, baza przed wejściem na ścieżkę [m]
        public double patPathLead = 350;                            // wejście na ścieżkę z lotu poziomego zaczyna się tyle m poniżej ścieżki
        public double vrK = 0.95, rotDeg = 7;                       // start: obrót od × przeciągnięcie, kąt pochylenia przy oderwaniu [°]
        public double handoverH = 40, handoverHMax = 120;           // start: oddanie autopilotowi od [m] (spokojnie) / najpóźniej [m]
        public double gearUpH = 150;                                // podwozie chowane powyżej [m]
        public double climbK = 1.55, climbMax = 25;                 // wznoszenie tylko z nadmiaru prędkości ponad × przeciągnięcie, najwyżej [m/s]
        public bool thrustLineFix = true;                           // moment ciągu przez środek masy (gondole AL-31 OK-GLI)
        public string foldAnim = "";                                // animacja składanych skrzydeł – przed startem rozłożone (czas animacji 0)
        public string file = "";
        public string[] parts = new string[0];                      // 1.67: autorozpoznanie – początki nazw części (np. MiG105)
        public string craft = "";                                   // 1.67: autorozpoznanie – dokładna nazwa statku (pierwszeństwo przed częściami)
        public ConfigNode node;                                     // węzeł z pliku – klucze z kropką (pat.alt, pat.bank…) idą do ustawień programu
        public string estimateInfo = "";                            // profil szacunkowy: skąd liczby
        public FlapsCfg flaps;                                      // 1.68: węzeł FLAPS – klapy w АП-105 (null = autopilot nie rusza klap)
        public ReverseCfg reverse;                                  // 1.68: węzeł REVERSE – hamowanie śmigłami/odwracaczem ciągu
        public bool baseEstimate;
        public readonly Dictionary<string, string> mjAirplane = new Dictionary<string, string>();   // 1.68.1: mj.airplane.<pole> – nastawy autopilota samolotowego MechJeba (PitKp…)
        public double thrustReduceH = 300, throttleDownRate = 0.1;
        // 1.70: ogranicznik prędkości – ciśnienie dynamiczne [kPa] (zalecane / ostrzeżenie / czerwone), Mach (0 = bez), temperatura części [% limitu]
        public double limitQ = 50, limitQWarn = 45, limitQRed = 60, limitMach = 0, limitTemp = 90;
        public string[] engineParts = new string[0];                // 1.70: silniki włączane przez autopilot – tylko części o tych początkach nazw (GSR: bez silnika MiG-a)
        public double minMass = 0, maxMass = 0;                     // 1.70: autorozpoznanie tylko w tym zakresie masy [t] (GSR4 po zrzucie rakiety → GSR)
        public double rotGain = 0.06, rotLimit = 0.4;               // 1.70: obrót przy starcie – ster wysokości na stopień uchybu / granica steru    // 1.69.2: po starcie pełny ciąg do [m] nad pasem; potem przepustnica w dół najwyżej [1/s] (0,1 = 10 %/s)
        public double rolloutRudder;                                // 1.68.1: ster kierunku na pasie (0 = jak dotąd, tylko przednie koło)                                   // 1.68: „base = szacunek” – brakujące klucze z szacunku samolotu, nie z Burana

        public static readonly VehicleProfile Default = new VehicleProfile();
        public static readonly List<VehicleProfile> List = new List<VehicleProfile>();
        public static VehicleProfile Current = Default;

        public static string Folder
        {
            get { return Paths.InPluginData("Vehicles"); }
        }

        public static double Interp(double x, double[] xs, double[] ys)
        {
            if (xs == null || xs.Length == 0) return 0;
            if (x <= xs[0]) return ys[0];
            for (int i = 1; i < xs.Length; i++) if (x <= xs[i]) return ys[i - 1] + (ys[i] - ys[i - 1]) * (x - xs[i - 1]) / (xs[i] - xs[i - 1]);
            return ys[ys.Length - 1];
        }

        private static double Num(string s, double def)
        {
            if (s == null) return def;
            int c = s.IndexOf("//"); if (c >= 0) s = s.Substring(0, c);
            double v; return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static bool Flag(string s, bool def)
        {
            if (s == null) return def;
            int c = s.IndexOf("//"); if (c >= 0) s = s.Substring(0, c);
            s = s.Trim().ToLowerInvariant();
            return s == "true" || s == "1" || s == "on" ? true : s == "false" || s == "0" || s == "off" ? false : def;
        }

        /// <summary>„x:y x:y …” → dwie tablice; zła składnia – zostają wartości domyślne.</summary>
        private static void Table(ConfigNode n, string key, ref double[] xs, ref double[] ys)
        {
            string s = n.GetValue(key);
            if (s == null) return;
            int c = s.IndexOf("//"); if (c >= 0) s = s.Substring(0, c);
            List<double> X = new List<double>(), Y = new List<double>();
            foreach (string w in s.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = w.Split(':');
                double a, b;
                if (kv.Length != 2 || !double.TryParse(kv[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a) ||
                    !double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b))
                { Debug.Log("[RSSBalancer] VEHICLE " + key + ": zła para „" + w + "” – zostaje tabela domyślna"); return; }
                X.Add(a); Y.Add(b);
            }
            for (int i = 1; i < X.Count; i++) if (X[i] <= X[i - 1]) { Debug.Log("[RSSBalancer] VEHICLE " + key + ": x musi rosnąć – zostaje tabela domyślna"); return; }
            if (X.Count == 0) return;
            xs = X.ToArray(); ys = Y.ToArray();
        }

        public static VehicleProfile FromNode(ConfigNode n, string file)
        {
            VehicleProfile v = new VehicleProfile { file = file, node = n };
            v.name = n.GetValue("name") ?? Path.GetFileNameWithoutExtension(file);
            string bs = n.GetValue("base"); if (bs != null) { int cb = bs.IndexOf("//"); bs = (cb >= 0 ? bs.Substring(0, cb) : bs).Trim().ToLowerInvariant(); }
            v.baseEstimate = bs == "szacunek" || bs == "estimate" || bs == "auto";
            return Apply(n, v);
        }

        /// <summary>Klucze węzła VEHICLE na profil (te, których brak – zostają).</summary>
        private static VehicleProfile Apply(ConfigNode n, VehicleProfile v)
        {
            string cr = n.GetValue("craft"); if (cr != null) { int c1 = cr.IndexOf("//"); v.craft = (c1 >= 0 ? cr.Substring(0, c1) : cr).Trim(); }
            string pp = n.GetValue("parts");
            if (pp != null) { int c0 = pp.IndexOf("//"); if (c0 >= 0) pp = pp.Substring(0, c0); v.parts = pp.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries); }
            v.stallEas = Num(n.GetValue("stallSpeed"), v.stallEas);
            v.stallMass = Num(n.GetValue("stallMass"), v.stallMass);
            Table(n, "entryAoA", ref v.aoaX, ref v.aoaY);
            if (n.GetValue("entryLD") != null) { Table(n, "entryLD", ref v.entLdX, ref v.entLdY); v.entLdOwn = true; }
            if (n.GetValue("entryBeta") != null) { double[] bx = new double[0], by = new double[0]; Table(n, "entryBeta", ref bx, ref by); if (bx.Length > 1 && bx.Length == by.Length) { v.entBetaX = bx; v.entBetaY = by; } }
            Table(n, "glideLD", ref v.glideX, ref v.glideY);
            Table(n, "glideMach", ref v.machX, ref v.machY);
            v.steepDeg = Num(n.GetValue("steepPath"), v.steepDeg);
            v.steepAim = Num(n.GetValue("steepAim"), v.steepAim);
            v.hacBank = Num(n.GetValue("hacBank"), v.hacBank);
            v.powered = Flag(n.GetValue("poweredApproach"), v.powered);
            v.appEas = Num(n.GetValue("approachEas"), v.appEas);
            v.appEasK = Num(n.GetValue("approachEasK"), v.appEasK);
            v.brakeEas = Num(n.GetValue("airbrakeEas"), v.brakeEas);
            v.belowPathDeg = Num(n.GetValue("belowPathDeg"), v.belowPathDeg);
            v.flareH = Num(n.GetValue("flareHeight"), v.flareH);
            v.flareDeg = Num(n.GetValue("flarePath"), v.flareDeg);
            v.flareTd = Num(n.GetValue("flareTouchdown"), v.flareTd);
            v.flareFinal = Num(n.GetValue("flareFinal"), v.flareFinal);
            v.tdVs = Num(n.GetValue("touchdownVs"), v.tdVs);
            v.flareEasK = Num(n.GetValue("flareEasK"), v.flareEasK);
            v.flareTime = Num(n.GetValue("flareTime"), v.flareTime);
            v.flareFinalTime = Num(n.GetValue("flareFinalTime"), v.flareFinalTime);
            v.wheelBrakeV = Num(n.GetValue("wheelBrakeSpeed"), v.wheelBrakeV);
            v.gearH = Num(n.GetValue("gearDownHeight"), v.gearH);
            v.patSpeedK = Num(n.GetValue("patternSpeedK"), v.patSpeedK);
            v.patWidthPad = Num(n.GetValue("patternWidthPad"), v.patWidthPad);
            v.patUpwind = Num(n.GetValue("patternUpwind"), v.patUpwind);
            v.patBasePad = Num(n.GetValue("patternBasePad"), v.patBasePad);
            v.patPathLead = Num(n.GetValue("patternPathLead"), v.patPathLead);
            v.vrK = Num(n.GetValue("rotateK"), v.vrK);
            v.rotDeg = Num(n.GetValue("rotatePitch"), v.rotDeg);
            v.handoverH = Num(n.GetValue("handoverHeight"), v.handoverH);
            v.handoverHMax = Num(n.GetValue("handoverHeightMax"), v.handoverHMax);
            v.gearUpH = Num(n.GetValue("gearUpHeight"), v.gearUpH);
            v.climbK = Num(n.GetValue("climbK"), v.climbK);
            v.climbMax = Num(n.GetValue("climbMax"), v.climbMax);
            v.thrustLineFix = Flag(n.GetValue("thrustLineFix"), v.thrustLineFix);
            string fa = n.GetValue("foldAnim"); if (fa != null) { int c = fa.IndexOf("//"); v.foldAnim = (c >= 0 ? fa.Substring(0, c) : fa).Trim(); }
            ConfigNode fn = n.GetNode("FLAPS"); if (fn != null) v.flaps = ParseFlaps(fn);
            foreach (ConfigNode.Value cv in n.values)
                if (cv.name.StartsWith("mj.airplane.")) { string val = Str(cv.value); if (!string.IsNullOrEmpty(val)) v.mjAirplane[cv.name.Substring(12)] = val; }
            v.rolloutRudder = Num(n.GetValue("rolloutRudder"), v.rolloutRudder);
            v.thrustReduceH = Num(n.GetValue("thrustReduceHeight"), v.thrustReduceH);
            v.limitQ = Num(n.GetValue("limit.q"), v.limitQ);
            v.limitQWarn = Num(n.GetValue("limit.qWarn"), n.HasValue("limit.q") && !n.HasValue("limit.qWarn") ? 0.9 * v.limitQ : v.limitQWarn);
            v.limitQRed = Num(n.GetValue("limit.qRed"), n.HasValue("limit.q") && !n.HasValue("limit.qRed") ? 1.2 * v.limitQ : v.limitQRed);
            v.limitMach = Num(n.GetValue("limit.mach"), v.limitMach);
            v.limitTemp = Num(n.GetValue("limit.temp"), v.limitTemp);
            string ep = Str(n.GetValue("engineParts")); if (ep != null) v.engineParts = ep.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            v.minMass = Num(n.GetValue("minMass"), v.minMass);
            v.maxMass = Num(n.GetValue("maxMass"), v.maxMass);
            v.rotGain = Num(n.GetValue("rotateGain"), v.rotGain);
            v.rotLimit = Num(n.GetValue("rotateLimit"), v.rotLimit);
            v.throttleDownRate = Num(n.GetValue("throttleDownRate"), v.throttleDownRate);
            ConfigNode rn = n.GetNode("REVERSE"); if (rn != null) v.reverse = ParseReverse(rn);
            return v;
        }

        private static string Str(string s) { if (s == null) return null; int c = s.IndexOf("//"); return (c >= 0 ? s.Substring(0, c) : s).Trim(); }

        private static FlapsCfg ParseFlaps(ConfigNode n)
        {
            FlapsCfg f = new FlapsCfg();
            string ps = Str(n.GetValue("positions"));
            if (ps != null)
            {
                var l = new List<double>();
                foreach (string w in ps.Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                { double a; if (double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out a)) l.Add(a); }
                if (l.Count > 0) { l.Sort(); if (l.Count > 3) l.RemoveRange(3, l.Count - 3); f.positions = l.ToArray(); }
            }
            f.refMass = Num(n.GetValue("refMass"), f.refMass);
            f.takeoff = Num(n.GetValue("takeoff"), f.takeoff);
            f.retractSpeed = Num(n.GetValue("retractSpeed"), f.retractSpeed);
            f.retractHeight = Num(n.GetValue("retractHeight"), f.retractHeight);
            f.app1 = Num(n.GetValue("approach1"), f.app1);
            f.app1Speed = Num(n.GetValue("approach1Speed"), f.app1Speed);
            f.app2 = Num(n.GetValue("approach2"), f.app2);
            f.app2Speed = Num(n.GetValue("approach2Speed"), f.app2Speed);
            f.hyst = Num(n.GetValue("hysteresis"), f.hyst);
            f.touchdownTime = Num(n.GetValue("touchdownTime"), f.touchdownTime);
            f.taxiSpeed = Num(n.GetValue("taxiSpeed"), f.taxiSpeed);
            f.rate = Num(n.GetValue("rate"), f.rate);
            f.gaThrottle = Num(n.GetValue("goAroundThrottle"), f.gaThrottle);
            f.gaVs = Num(n.GetValue("goAroundVs"), f.gaVs);
            f.gaTime = Num(n.GetValue("goAroundTime"), f.gaTime);
            foreach (string ls in n.GetValues("limit"))
            {
                string[] w = (Str(ls) ?? "").Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                double a, b, c;
                if (w.Length == 3 && double.TryParse(w[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
                    double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b) && double.TryParse(w[2], NumberStyles.Float, CultureInfo.InvariantCulture, out c))
                    f.limits.Add(new[] { a, b, c });
                else Debug.Log("[RSSBalancer] FLAPS limit: zła linia „" + ls + "” (kąt prędkość na_kąt)");
            }
            f.limits.Sort((x, y) => y[0].CompareTo(x[0]));                // od największego kąta
            if (n.HasValue("trimUp")) { double[] tx = null, ty = null; Table(n, "trimUp", ref tx, ref ty); f.trimX = tx; f.trimY = ty; f.trimUp = true; }
            else if (n.HasValue("trim")) { double[] tx = null, ty = null; Table(n, "trim", ref tx, ref ty); f.trimX = tx; f.trimY = ty; }
            f.trimWash = Num(n.GetValue("trimWashout"), f.trimWash);
            f.trimMax = Num(n.GetValue("trimMax"), f.trimMax);
            f.asymDeg = Num(n.GetValue("asymmetry"), f.asymDeg);
            f.rollStop = Num(n.GetValue("rollStop"), f.rollStop);
            f.rollCtrl = Num(n.GetValue("rollControlStop"), f.rollCtrl);
            return f;
        }

        private static ReverseCfg ParseReverse(ConfigNode n)
        {
            ReverseCfg r = new ReverseCfg();
            r.anim = Str(n.GetValue("animationName")) ?? "";
            r.offSpeed = Num(n.GetValue("offSpeed"), r.offSpeed);
            r.throttle = Math.Max(0, Math.Min(1, Num(n.GetValue("throttle"), r.throttle)));
            r.auto = Flag(n.GetValue("auto"), r.auto);
            r.maxSpeed = Num(n.GetValue("maxSpeed"), r.maxSpeed);
            r.groundTime = Num(n.GetValue("groundTime"), r.groundTime);
            r.pitchStop = Num(n.GetValue("pitchStop"), r.pitchStop);
            r.yawRateStop = Num(n.GetValue("yawRateStop"), r.yawRateStop);
            return r.anim.Length > 0 ? r : null;
        }

        public static void Reload()
        {
            string selName = Selected != null ? Selected.name : null, curName = Current != null && Current != Default ? Current.name : null;
            ReloadFiles();
            // edycja pliku w trakcie gry: wybrany i bieżący (lecący program) profil dostają nowe liczby od razu
            if (selName != null) Selected = List.Find(x => string.Equals(x.name, selName, StringComparison.OrdinalIgnoreCase));
            if (curName != null && Current.file.Length > 0)
            {
                VehicleProfile nv = List.Find(x => string.Equals(x.name, curName, StringComparison.OrdinalIgnoreCase));
                if (nv != null) Current = nv.baseEstimate ? Merged(nv, FlightGlobals.ActiveVessel) : nv;
            }
            sig = Signature();
        }

        private static void ReloadFiles()
        {
            List.Clear();
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (string f in Directory.GetFiles(Folder, "*.cfg"))
                {
                    ConfigNode root = ConfigNode.Load(f);
                    if (root == null) continue;
                    foreach (ConfigNode n in root.GetNodes("VEHICLE")) List.Add(FromNode(n, Path.GetFileName(f)));
                }
            }
            catch (Exception e) { Debug.Log("[RSSBalancer] VehicleProfile.Reload: " + e); }
        }

        /// <summary>Profil o danej nazwie (bez rozróżniania wielkości liter); null/pusty – Buran wbudowany.</summary>
        public static VehicleProfile Find(string name, out bool found)
        {
            found = true;
            if (string.IsNullOrEmpty(name)) return Default;
            int c = name.IndexOf("//"); if (c >= 0) name = name.Substring(0, c);
            name = name.Trim();
            if (List.Count == 0) Reload();
            foreach (VehicleProfile v in List) if (string.Equals(v.name, name, StringComparison.OrdinalIgnoreCase)) return v;
            found = false; return Default;
        }

        // ------------------------------------------------------------------ 1.67: wybór, autorozpoznanie, szacunek, pliki

        /// <summary>Profil wybrany ręcznie w oknie АП-105 (null = autorozpoznanie).</summary>
        public static VehicleProfile Selected;
        private static string sig = "";
        private static float nextCheck;

        private static string Signature()
        {
            try
            {
                if (!Directory.Exists(Folder)) return "";
                var sb = new System.Text.StringBuilder();
                foreach (string f in Directory.GetFiles(Folder, "*.cfg")) sb.Append(f).Append(File.GetLastWriteTimeUtc(f).Ticks).Append(';');
                return sb.ToString();
            }
            catch { return sig; }
        }

        /// <summary>Co 2 s: zmieniony/nowy plik w PluginData/Vehicles → przeładowanie (bez restartu KSP).</summary>
        public static bool CheckReload()
        {
            if (Time.realtimeSinceStartup < nextCheck) return false;
            nextCheck = Time.realtimeSinceStartup + 2f;
            string s = Signature();
            if (s == sig) return false;
            bool first = sig.Length == 0 && List.Count == 0;
            Reload();
            if (!first) Debug.Log("[RSSBalancer] Profile samolotów przeładowane (" + List.Count + ")");
            return !first;
        }

        /// <summary>Profil z pliku pasujący do statku: najwięcej części o nazwach zaczynających się od „parts”.</summary>
        public static VehicleProfile Detect(Vessel v)
        {
            if (v == null) return null;
            if (List.Count == 0) Reload();
            double mt = v.totalMass;
            foreach (VehicleProfile p in List)
                if (p.craft.Length > 0 && p.MassOk(mt) && string.Equals(p.craft, v.vesselName, StringComparison.OrdinalIgnoreCase)) return p;
            VehicleProfile best = null; int bestN = 0;
            foreach (VehicleProfile p in List)
            {
                if (p.parts.Length == 0 || !p.MassOk(mt)) continue;
                int n = 0;
                foreach (Part pt in v.parts)
                {
                    string pn = pt.partInfo != null ? pt.partInfo.name.Replace('.', '_') : "";
                    foreach (string pre in p.parts)
                        if (pn.StartsWith(pre.Replace('.', '_'), StringComparison.OrdinalIgnoreCase)) { n++; break; }
                }
                if (n > bestN) { bestN = n; best = p; }
            }
            return best;
        }

        private static VehicleProfile estCache; private static Vessel estVessel; private static int estParts; private static float estT;

        /// <summary>Profil dla statku: wybrany ręcznie, albo rozpoznany po częściach, albo szacunek z danych samolotu.</summary>
        public static VehicleProfile ForVessel(Vessel v)
        {
            VehicleProfile d = Selected ?? Detect(v);
            if (d != null) return d.baseEstimate ? Merged(d, v) : d;
            if (v == null) return Default;
            if (estCache == null || estVessel != v || estParts != v.parts.Count || Time.realtimeSinceStartup - estT > 10f)
            { estCache = Estimate(v); estVessel = v; estParts = v.parts.Count; estT = Time.realtimeSinceStartup; }
            return estCache;
        }

        private static VehicleProfile mergeCache, mergeSrc; private static Vessel mergeVessel; private static int mergeParts; private static float mergeT;

        /// <summary>1.68: profil z pliku z „base = szacunek”: najpierw szacunek z danych samolotu (jak bez pliku), na to klucze
        /// z pliku (FLAPS, REVERSE, pat.alt…). Ta sama nazwa i plik – wybór w oknie i przeładowanie działają jak zwykle.</summary>
        public static VehicleProfile Resolve(VehicleProfile src, Vessel v) { return src != null && src.baseEstimate ? Merged(src, v) : src; }

        private static VehicleProfile Merged(VehicleProfile src, Vessel v)
        {
            if (v == null) return src;
            if (mergeCache != null && mergeSrc == src && mergeVessel == v && mergeParts == v.parts.Count && Time.realtimeSinceStartup - mergeT < 10f) return mergeCache;
            VehicleProfile e = Estimate(v);
            ConfigNode en = e.node;
            Apply(src.node, e);
            e.name = src.name; e.file = src.file; e.parts = src.parts; e.craft = src.craft; e.baseEstimate = true;
            e.flaps = src.flaps; e.reverse = src.reverse;               // te same obiekty – klapy nie zaczynają od nowa co 10 s
            ConfigNode nn = en != null ? en.CreateCopy() : new ConfigNode("VEHICLE");
            foreach (ConfigNode.Value cv in src.node.values) { nn.RemoveValues(cv.name); }
            foreach (ConfigNode.Value cv in src.node.values) nn.AddValue(cv.name, cv.value);
            e.node = nn;
            e.estimateInfo = "plik " + src.file + " + " + e.estimateInfo;
            mergeCache = e; mergeSrc = src; mergeVessel = v; mergeParts = v.parts.Count; mergeT = Time.realtimeSinceStartup;
            return e;
        }

        public const double EstAoA = 12;                            // kąt natarcia „przeciągnięcia” w szacunku [°] (MiG-105: 48 m/s – zgodne z lotem)

        /// <summary>Siła nośna całego samolotu [kN] przy ciśnieniu dynamicznym q [Pa] i kącie natarcia [°] – liczona funkcjami
        /// samego KSP (ModuleLiftingSurface.SetupCoefficients/GetLiftVector) dla każdej powierzchni nośnej, z jej ustawieniem
        /// na statku. Siła nośna kadłubów bez modułu skrzydła (z kostek oporu) nie jest liczona – szacunek ostrożny.</summary>
        public static double LiftKN(Vessel v, double aoaDeg, double qPa, double mach)
        {
            Vector3 nose = v.ReferenceTransform.up;
            Vector3 up = (v.CoMD - v.mainBody.position).normalized;
            Vector3 top = (up - nose * Vector3.Dot(up, nose));
            if (top.sqrMagnitude < 1e-4f) top = -v.ReferenceTransform.forward;
            top.Normalize();
            float a = (float)(aoaDeg * Math.PI / 180);
            Vector3 flow = nose * Mathf.Cos(a) - top * Mathf.Sin(a);         // samolot leci nosem, lekko „w dół” względem kadłuba = kąt natarcia +
            Vector3 liftDir = top * Mathf.Cos(a) + nose * Mathf.Sin(a);
            double L = 0;
            foreach (Part p in v.parts)
            {
                if (p.ShieldedFromAirstream) continue;
                foreach (ModuleLiftingSurface m in p.FindModulesImplementing<ModuleLiftingSurface>())
                {
                    try
                    {
                        Vector3 nVel, lv; float ld, ad;
                        m.SetupCoefficients(flow * 100f, out nVel, out lv, out ld, out ad);
                        Vector3 f = m.GetLiftVector(lv, ld, ad, qPa, (float)mach);
                        L += Vector3.Dot(f, liftDir);
                    }
                    catch { }
                }
            }
            return L;
        }

        /// <summary>Szacunek profilu z danych samolotu (masa, skrzydła, silniki, postawa na kołach) – liczby jak MiG-105, który latał.</summary>
        public static VehicleProfile Estimate(Vessel v)
        {
            VehicleProfile e = new VehicleProfile();
            double m = Math.Max(0.1, v.totalMass), W = m * 9.81;
            double Lq = LiftKN(v, EstAoA, 1000.0, 0.2) / 1000.0;             // kN na Pa
            double vst = Lq > 1e-6 ? Math.Sqrt(2 * (W / Lq) / 1.225) : 999;
            vst = Math.Max(20, Math.Min(150, vst));
            double thr = 0; bool air = false, rocket = false;
            Vector3d com = v.CoMD, mom = Vector3d.zero;
            foreach (Part p in v.parts)
                foreach (ModuleEngines en in p.FindModulesImplementing<ModuleEngines>())
                {
                    bool ab = en.propellants.Exists(x => x.name == "IntakeAir" || x.name == "IntakeAtm");
                    bool solid = en.propellants.Exists(x => x.name == "SolidFuel");
                    if (solid) continue;
                    thr += en.maxThrust * (ab ? 1.0 : 0.0);
                    air |= ab; rocket |= !ab;
                    // 1.69: ramię ciągu względem środka masy (moment pochylający przy zmianie gazu)
                    if (ab && en.thrustTransforms != null)
                    {
                        int n = en.thrustTransforms.Count;
                        for (int i = 0; i < n; i++)
                        {
                            Transform t = en.thrustTransforms[i]; if (t == null) continue;
                            float mult = en.thrustTransformMultipliers != null && en.thrustTransformMultipliers.Count == n ? en.thrustTransformMultipliers[i] : 1f / n;
                            mom += Vector3d.Cross((Vector3d)t.position - com, -(Vector3d)t.forward * en.maxThrust * mult);
                        }
                    }
                }
            double pitchArm = thr > 0 ? Math.Abs(Vector3d.Dot(mom, (Vector3d)v.ReferenceTransform.right)) / thr : 0;   // [m]
            double tw = thr / W;
            e.name = "AUTO: " + v.vesselName;
            e.file = "";
            e.stallEas = Math.Round(vst, 1); e.stallMass = Math.Round(m, 2);
            e.parts = new string[0];
            e.powered = air && tw > 0.12;
            if (e.powered) ApplyPoweredDefaults(e);
            // ustawienia programu z profilu (jak pat.alt w pliku): krąg samolotu nisko, szybowca jak Buran
            e.node = new ConfigNode("VEHICLE");
            e.node.AddValue("pat.alt", e.powered ? "500" : "4000");
            e.node.AddValue("pat.bank", e.powered ? (m > 30 ? "25" : "30") : "30");
            // 1.69: silniki daleko od osi środka masy (GSR Spirali 24.12 13:35: pełny gaz → nos w górę o 12° w sekundę, gaz 0 →
            // nos w dół; bujanie co ~6 s aż do rozbicia) – moment ciągu kompensowany jak w OK-GLI
            if (e.powered && pitchArm > 0.3) e.thrustLineFix = true;
            e.estimateInfo = "szacunek: masa " + m.ToString("F2", Inv) + " t, nośność " + (Lq * 1000).ToString("F3", Inv) + " kN/kPa przy " + EstAoA.ToString("F0", Inv) +
                             "° → przeciągnięcie ≈ " + vst.ToString("F0", Inv) + " m/s EAS; silniki odrzutowe " + thr.ToString("F0", Inv) + " kN (T/W " + tw.ToString("F2", Inv) + ")" +
                             (e.powered ? " → lot z silnikiem (jak MiG-105)" : " → szybowanie (jak Buran/OK-GLI)") +
                             (air ? "; ramię ciągu " + pitchArm.ToString("F2", Inv) + " m" + (e.thrustLineFix ? " → kompensacja momentu ciągu" : "") : "");
            return e;
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Liczby samolotu z silnikiem – z profilu MiG-105, który przeleciał krąg (23.12.2026).</summary>
        public static void ApplyPoweredDefaults(VehicleProfile e)
        {
            e.steepDeg = 3; e.steepAim = -300; e.hacBank = 30;   // 3° jak zwykła ścieżka schodzenia: MiG-105 (doskonałość ~4,5) latał 6°, ale Tu-95 na 6° przyspieszał na jałowym do 560 km/h
            e.flareTime = 4; e.flareFinalTime = 1.5;
            e.appEas = 0; e.appEasK = 1.35; e.brakeEas = 999; e.belowPathDeg = 0;
            e.flareH = 30; e.flareDeg = 1.5; e.flareTd = 450; e.flareFinal = 8; e.tdVs = 0.8; e.flareEasK = 1.18;
            e.wheelBrakeV = Math.Round(0.75 * e.stallEas); e.gearH = 250;
            e.patSpeedK = 1.6; e.patWidthPad = 2000; e.patUpwind = 1500; e.patBasePad = 1500; e.patPathLead = 25;
            e.vrK = 1.05; e.rotDeg = 8; e.handoverH = 30; e.handoverHMax = 80; e.gearUpH = 50; e.climbK = 1.3; e.climbMax = 15;
            e.thrustLineFix = false;
            e.glideX = new double[] { 55, 70, 90, 120, 160, 200 }; e.glideY = new double[] { 3.6, 4.5, 4.3, 3.6, 2.8, 2.2 };
        }

        private static string Sanitize(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in s ?? "") sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            string r = sb.ToString().Trim('_');
            return r.Length == 0 ? "Samolot" : r;
        }

        /// <summary>Zapisuje profil (zwykle szacunek) do PluginData/Vehicles/&lt;nazwa&gt;.cfg – do edycji w trakcie gry.
        /// Nie nadpisuje istniejącego pliku. Zwraca ścieżkę albo komunikat błędu (zaczyna się od „!”).</summary>
        public static string WriteFile(Vessel v, VehicleProfile e)
        {
            string nm = Sanitize(v.vesselName);
            string path = Path.Combine(Folder, nm + ".cfg");
            if (File.Exists(path)) return "!plik " + nm + ".cfg już jest – edytuj go (zmiany działają bez restartu)";
            // autorozpoznanie: części, które są tylko w tym samolocie (kabina = część główna, plus pozostałe nazwy)
            var names = new List<string>();
            if (v.rootPart != null && v.rootPart.partInfo != null) names.Add(v.rootPart.partInfo.name);
            Func<double, string> F = x => x.ToString("0.###", Inv);
            var b = new System.Text.StringBuilder();
            b.AppendLine("// Profil samolotu dla autopilota АП-105 / programów lotu RSSBalancer – utworzony " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv) + " ze statku „" + v.vesselName + "”.");
            b.AppendLine("// " + e.estimateInfo);
            b.AppendLine("// Edytuj śmiało – zapis pliku działa od razu w grze (balancer sprawdza pliki co 2 s), restart KSP niepotrzebny.");
            b.AppendLine("// Po pierwszym locie najważniejsze jest stallSpeed: prędkość EAS, przy której samolot sam się odrywa na postawie z kół, ≈ 1,15× przeciągnięcia.");
            b.AppendLine("// Brakujący klucz = wartość domyślna (Buran). Opis wszystkich kluczy: MiG105.cfg.");
            b.AppendLine("VEHICLE");
            b.AppendLine("{");
            b.AppendLine("\tname = " + nm);
            b.AppendLine("\tcraft = " + v.vesselName + "   // autorozpoznanie: statek o tej nazwie …");
            b.AppendLine("\t// parts = " + string.Join(" ", names.ToArray()) + "   // … albo (odkomentuj) każdy statek z częścią o nazwie zaczynającej się od tego");
            b.AppendLine("\tstallSpeed = " + F(e.stallEas) + "   // EAS przeciągnięcia [m/s] przy masie stallMass");
            b.AppendLine("\tstallMass = " + F(e.stallMass));
            b.AppendLine("\tpoweredApproach = " + (e.powered ? "true" : "false") + "   // true: krąg i podejście z silnikiem (jak MiG-105); false: szybowanie (jak Buran)");
            if (e.powered)
            {
                b.AppendLine("\tpat.alt = 500        // wysokość kręgu nad pasem [m]");
                b.AppendLine("\tpat.bank = 30        // przechylenie w kręgu [°]");
                b.AppendLine("\tsteepPath = " + F(e.steepDeg) + "   // ścieżka podejścia [°]");
                b.AppendLine("\tsteepAim = " + F(e.steepAim) + "   // punkt celowania (ujemny = za progiem) [m]");
                b.AppendLine("\tapproachEas = " + F(e.appEas));
                b.AppendLine("\tapproachEasK = " + F(e.appEasK) + "   // EAS na ścieżce = × przeciągnięcie");
                b.AppendLine("\tairbrakeEas = " + F(e.brakeEas));
                b.AppendLine("\tbelowPathDeg = " + F(e.belowPathDeg));
                b.AppendLine("\tflareHeight = " + F(e.flareH));
                b.AppendLine("\tflarePath = " + F(e.flareDeg));
                b.AppendLine("\tflareTouchdown = " + F(e.flareTd));
                b.AppendLine("\tflareFinal = " + F(e.flareFinal));
                b.AppendLine("\ttouchdownVs = " + F(e.tdVs));
                b.AppendLine("\tflareEasK = " + F(e.flareEasK));
                b.AppendLine("\tflareTime = " + F(e.flareTime) + "   // wyrównanie najpóźniej tyle s przed ziemią przy bieżącym opadaniu");
                b.AppendLine("\tflareFinalTime = " + F(e.flareFinalTime));
                b.AppendLine("\twheelBrakeSpeed = " + F(e.wheelBrakeV));
                b.AppendLine("\tgearDownHeight = " + F(e.gearH));
                b.AppendLine("\tpatternSpeedK = " + F(e.patSpeedK) + "   // prędkość w kręgu = × przeciągnięcie");
                b.AppendLine("\tpatternWidthPad = " + F(e.patWidthPad));
                b.AppendLine("\tpatternUpwind = " + F(e.patUpwind));
                b.AppendLine("\tpatternBasePad = " + F(e.patBasePad));
                b.AppendLine("\tpatternPathLead = " + F(e.patPathLead));
                b.AppendLine("\trotateK = " + F(e.vrK) + "   // obrót przy × przeciągnięcie");
                b.AppendLine("\trotatePitch = " + F(e.rotDeg));
                b.AppendLine("\thandoverHeight = " + F(e.handoverH));
                b.AppendLine("\thandoverHeightMax = " + F(e.handoverHMax));
                b.AppendLine("\tgearUpHeight = " + F(e.gearUpH));
                b.AppendLine("\tclimbK = " + F(e.climbK));
                b.AppendLine("\tclimbMax = " + F(e.climbMax));
                b.AppendLine("\tthrustReduceHeight = " + F(e.thrustReduceH) + "   // po starcie pełny ciąg do tej wysokości nad pasem [m]");
                b.AppendLine("\tthrottleDownRate = " + F(e.throttleDownRate) + "   // potem przepustnica w dół najwyżej tyle na sekundę (0,1 = 10 %/s)");
                b.AppendLine("\tthrustLineFix = false");
            }
            else b.AppendLine("\tpat.alt = 4000       // szybowiec: punkt kluczowy jak Buran/OK-GLI");
            b.AppendLine("}");
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(path, b.ToString(), new System.Text.UTF8Encoding(false));
            }
            catch (Exception ex) { return "!zapis nieudany: " + ex.Message; }
            Reload();
            return path;
        }

        public bool MassOk(double t) { return (minMass <= 0 || t >= minMass) && (maxMass <= 0 || t <= maxMass); }

        /// <summary>1.70: czy autopilot może sam włączyć silnik tej części (engineParts puste = każdy).</summary>
        public bool EngineOk(Part p)
        {
            if (engineParts.Length == 0 || p == null || p.partInfo == null) return true;
            string pn = p.partInfo.name.Replace('.', '_');
            foreach (string pre in engineParts) if (pn.StartsWith(pre.Replace('.', '_'), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public double StallEas(double massT) { return stallEas * Math.Sqrt(Math.Max(0.3, massT) / stallMass); }
        public float AoA(double mach) { return (float)Interp(mach, aoaX, aoaY); }
        public double EntryLD(double v) { return Interp(v, entLdX, entLdY); }
        public double EntryBeta(double v) { return entBetaX != null ? Interp(v, entBetaX, entBetaY) : double.NaN; }
        public double GlideLD(double eas, double mach) { return Interp(eas, glideX, glideY) * Interp(mach, machX, machY); }
    }
}
