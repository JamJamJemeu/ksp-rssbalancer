using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Ustawienia algorytmów programu lotu – wszystko, co da się zmienić bez nowego DLL.
    /// Źródła (późniejsze wygrywa):
    ///   1) wartości domyślne z katalogu poniżej,
    ///   2) PluginData/Ustawienia.cfg  (USTAWIENIA { klucz = wartość }) – dla wszystkich programów,
    ///   3) plik programu: FLIGHT_PROGRAM { klucz = wartość } – tylko dla tego programu.
    /// Czytane od nowa przy każdym „Start programu” – zmiana bez restartu KSP.
    /// Pełna lista z opisami: PluginData/USTAWIENIA_lista.txt (zapisywana przy każdym starcie programu).
    /// Dodatkowo dowolne pole MechJeba: „mj.ascent.Pole”, „mj.rendezvous.Pole”, „mj.docking.Pole” = wartość.
    /// </summary>
    public static class Tun
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public class Def { public string key, def, unit, desc, group; }
        static readonly List<Def> catalog = new List<Def>();
        static readonly Dictionary<string, Def> byKey = new Dictionary<string, Def>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> vals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, double> cacheD = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public static readonly List<KeyValuePair<string, string>> Extra = new List<KeyValuePair<string, string>>();   // mj.* i nieznane klucze z kropką

        static void A(string group, string key, string def, string unit, string desc)
        {
            var d = new Def { group = group, key = key, def = def, unit = unit, desc = desc };
            catalog.Add(d); byKey[key] = d;
        }

        static Tun()
        {
            // --- odejście od odrzuconego stopnia ---
            A("Odejście od stopnia", "sep.safeDist", "50", "m", "do tej odległości od odrzuconego stopnia: bez warpa i bez manewrów, RCS od niego");
            A("Odejście od stopnia", "sep.lateral", "40", "m", "… chyba że jest już tyle w bok od kierunku lotu");
            A("Odejście od stopnia", "sep.openSpeed", "1.0", "m/s", "prędkość rozchodzenia się, do której pcha RCS");
            A("Odejście od stopnia", "sep.far", "500", "m", "dalej niż tyle stopień nie przeszkadza (bez względu na kierunek)");
            A("Odejście od stopnia", "sep.maxTime", "300", "s", "najdłużej tyle trwa odchodzenie");
            A("Odejście od stopnia", "sep.stuckTime", "30", "s", "1.75: po tylu sekundach bez zmiany odległości (RCS za słabe) – dalej manewr");

            // --- impulsy ---
            A("Impulsy", "burn.attTol", "3", "°", "silnik pracuje dopiero, gdy nos jest tak blisko kierunku impulsu");
            A("Impulsy", "burn.axisSoftM", "5000", "m", "impuls na wysokość: przepustnica spada liniowo w ostatnich tylu metrach");
            A("Impulsy", "burn.vectorSoftK", "1.5", "s", "impuls wektorowy: przepustnica = Δv / (przyspieszenie × tyle)");
            A("Impulsy", "burn.minThrottle", "0.02", "", "najmniejsza przepustnica przy końcówce impulsu");
            A("Impulsy", "burn.warpStopLead", "30", "s", "tyle przed impulsem warp jest zawsze zatrzymany");
            A("Impulsy", "burn.autoWarp", "1", "", "1 = przed impulsem spotkania/klocka program sam przyspiesza czas (przyciski warpu nadal działają – wtedy sterujesz Ty), 0 = tylko Ty");
            A("Impulsy", "burn.warpRealSec", "5", "s", "warp zwalnia tak, żeby do zatrzymania zostało co najmniej tyle sekund czasu rzeczywistego");
            A("Impulsy", "burn.warpTo", "90", "s", "(od 1.47.3 nieużywane przy klockach – warp idzie do burn.warpStopLead)");
            A("Impulsy", "burn.alignedTol", "5", "°", "warunek „aligned” i stały ciąg „burn” – tolerancja kierunku");

            // --- start na orbitę (autoOrbit) ---
            A("Start na orbitę", "ao.overshootMinKm", "10", "km", "awaryjne wyłączenie silnika, gdy apogeum przekroczy cel o tyle …");
            A("Start na orbitę", "ao.overshootFrac", "0.05", "", "… albo o taką część celu (większa wartość wygrywa)");
            A("Start na orbitę", "ao.overshootAfter", "30", "s", "awaryjne wyłączenie dopiero po tylu sekundach od startu");
            A("Start na orbitę", "ao.payloadSepDelay", "3", "s", "po wyłączeniu silników rakiety: tyle do oddzielenia statku");
            A("Start na orbitę", "ao.pitchStartK", "55", "m/s", "początek zakrętu PVG = tyle / TWR …");
            A("Start na orbitę", "ao.pitchStartMin", "25", "m/s", "… ale nie mniej niż");
            A("Start na orbitę", "ao.pitchStartMax", "70", "m/s", "… i nie więcej niż");
            A("Start na orbitę", "ao.pitchRate", "0.75", "°/s", "MechJeb PitchRate");
            A("Start na orbitę", "ao.maxAccel", "39.2", "m/s²", "MechJeb – ograniczenie przyspieszenia (39,2 = 4 g)");
            A("Start na orbitę", "ao.minTwr", "1.15", "", "ostrzeżenie: za mały TWR na starcie");
            A("Start na orbitę", "ao.clearTarget", "1", "", "1 = na czas wznoszenia odznacz cel w KSP (MechJeb PVG), po wejściu na orbitę zaznacz z powrotem");
            A("Start na orbitę", "ao.limitQa", "2000", "Pa·rad", "ogranicznik kąta natarcia PVG MechJeba (q × α) – po przejściu maks. ciśnienia pozwala rakiecie się podnieść");

            // --- spotkanie i dokowanie ---
            A("Spotkanie", "rdv.planeMinDeg", "0.1", "°", "mniejszej różnicy płaszczyzn nie korygujemy osobnym impulsem (wyrówna MechJeb przy zbliżaniu)");
            A("Spotkanie", "rdv.nodeLateSec", "90", "s", "korekta płaszczyzny najpóźniej tyle po węźle, inaczej czeka na następny");
            A("Spotkanie", "rdv.burnTolMs", "0.05", "m/s", "impuls w apsydzie kończy się, gdy zostało mniej niż tyle Δv");
            A("Spotkanie", "rdv.b1AfterRevs", "3", "obiegi", "impuls 1 po tylu obiegach od wstawienia (3 → 4. okrążenie)");
            A("Spotkanie", "rdv.b3Orbit", "17", "okrążenie", "zbliżenie (Hohmann pod cel), profil jednodobowy");
            A("Spotkanie", "rdv.b3OrbitSlow", "33", "okrążenie", "zbliżenie, profil dwudobowy");
            A("Spotkanie", "rdv.arriveBehindKm", "10", "km", "przybycie tyle za celem – dalej MechJeb");
            A("Spotkanie", "rdv.transferReplanSec", "600", "s", "Hohmann pod cel przeliczany jeszcze raz z bieżącej orbity tyle przed impulsem (orbita mogła się zmienić od planu, np. RCS przy obrotach); 0 = bez");
            A("Spotkanie", "rdv.rcsCoastOff", "1", "", "1 = RCS wyłączony w czasie czekania na impuls (obroty z RCS przesuwają orbitę), jeśli koła reakcyjne same dają radę; wraca przy impulsie, zbliżaniu i dokowaniu");
            A("Spotkanie", "rdv.rcsCoastMaxTurnSec", "120", "s", "… „dają radę” = obrót o 180° samymi kołami krócej niż tyle");
            A("Spotkanie", "rdv.profile", "historyczny", "", "profil zbliżania wybrany na starcie w oknie: historyczny | krotki | doba | minimum (w oknie startowym można zmienić)");
            A("Spotkanie", "rdv.historicalProfile", "doba", "", "„historyczny” dla tej rakiety (wzorzec w PluginData/Rakiety): doba | krotki | minimum");
            A("Spotkanie", "rdv.fastB1Revs", "1", "obiegi", "profil krótki: impuls 1 po tylu obiegach od wstawienia (1 → 2. okrążenie)");
            A("Spotkanie", "rdv.fastOrbits", "4,5,6", "", "profil krótki: okrążenia zbliżenia do wyboru (4 ≈ 6 h od startu, jak Sojuz-TMA/MS)");
            A("Spotkanie", "rdv.fastWindowDays", "45", "doby", "profil krótki: jak daleko szukać okna (pasuje tylko, gdy cel jest tuż przed nami)");
            A("Spotkanie", "rdv.minOrbitMax", "50", "okrążenie", "profil minimum Δv: najpóźniejsze okrążenie zbliżenia, jakie rozważamy");
            A("Spotkanie", "rdv.matchMaxKm", "40", "km", "wyrównanie prędkości tylko, gdy statek będzie bliżej celu; dalej program staje zamiast psuć orbitę; 0 = bez limitu");
            A("Spotkanie", "rdv.phasingMinKm", "195", "km", "orbita fazująca nie niżej");
            A("Spotkanie", "rdv.windowDays", "30", "doby", "jak daleko szukać okna startowego");
            A("Spotkanie", "rdv.windowLeadMin", "20", "min", "tylko warp do okna (program i mapa ЦУП): zatrzymaj czas tyle przed startem; ≥ 10 min, żeby program spotkania znalazł potem to samo okno");
            A("Spotkanie", "rdv.check", "1", "", "1 = przed oknem startowym bilans Δv: czy rakieta doleci do celu i czy statkowi starczy na powrót");
            A("Spotkanie", "rdv.ascentNeedK", "0.87", "", "szacunek Δv na wynoszenie × tyle (szacunek jest ostrożny: Sojuz 25.11 zużył 8310 z szacowanych 9535 m/s)");
            A("Spotkanie", "rdv.planeMaxDv", "150", "m/s", "korekta płaszczyzny droższa niż tyle – program staje (zamiast spalić paliwo); 0 = bez limitu");
            A("Spotkanie", "rdv.dvMargin", "60", "m/s", "bilans: zapas na korektę płaszczyzny, zbliżanie i dokowanie (ponad manewry z planu)");
            A("Spotkanie", "rdv.returnPeKm", "30", "km", "bilans: powrót = impuls z orbity celu na perygeum tej wysokości");
            A("Spotkanie", "rdv.returnDv", "0", "m/s", "bilans: Δv na powrót podane wprost (> 0 zastępuje rdv.returnPeKm)");
            A("Spotkanie", "rdv.engineDelay", "3", "s", "po oddzieleniu: stage silnika statku (KTDU + panele); −1 = nie odpalaj");
            A("Spotkanie", "rdv.mechjebDistance", "100", "m", "MechJeb Rendezvous: zatrzymaj się tyle od celu");
            A("Spotkanie", "rdv.mechjebMaxSpeed", "5", "m/s", "MechJeb Rendezvous: maks. prędkość zbliżania");
            A("Spotkanie", "rdv.dockStartDistance", "200", "m", "dokowanie zaczyna się poniżej tej odległości …");
            A("Spotkanie", "rdv.dockStartSpeed", "0.5", "m/s", "… i prędkości względnej");
            A("Spotkanie", "rdv.openTargetAnims", "OPEN, OPEN DockPort", "", "animacje otwierane na celu przed dokowaniem (nazwy animationName, po przecinku) – Buran: drzwi ładowni i podstawa portu");
            A("Spotkanie", "rdv.portWaitSec", "60", "s", "najdłużej tyle czekamy na wysunięcie portów dokujących");
            A("Spotkanie", "rdv.dockSpeed", "0.3", "m/s", "MechJeb Docking: prędkość podejścia („Igła”: 0,1–0,35)");
            A("Spotkanie", "rdv.ascentTime", "498", "s", "model wynoszenia do okna startowego: czas do wstawienia");
            A("Spotkanie", "rdv.insertionDLat", "5.0781", "°", "przesunięcie punktu wstawienia względem wyrzutni (szerokość)");
            A("Spotkanie", "rdv.insertionDLon", "22.6763", "°", "… (długość)");

            // --- powrót / okno startowe pod lądowanie ---
            A("Okno startowe pod lądowanie", "lw.lag", "18", "s", "zapas czasu w modelu okna startowego");
            A("Okno startowe pod lądowanie", "lw.landAfterEntry", "1900", "s", "od wejścia w atmosferę do przyziemienia");
            A("Okno startowe pod lądowanie", "lw.sunDeg", "12", "°", "„w dzień” = Słońce co najmniej tyle nad horyzontem");
            A("Okno startowe pod lądowanie", "lw.maxHours", "30", "h", "jak daleko szukać okna");

            // --- podejście i lądowanie (Buran / OK-GLI) ---
            A("Podejście i lądowanie", "pat.bank", "30", "°", "przechylenie w zakrętach kręgu");
            A("Podejście i lądowanie", "pat.alt", "4000", "m", "wysokość kręgu nad pasem");
            A("Podejście i lądowanie", "ab.offLimit", "24.4", "", "hamulec aerodynamiczny – limit");
            A("Podejście i lądowanie", "hac.ldp", "4.0", "", "HAC – parametr LDP");
            A("Podejście i lądowanie", "hac.em", "600", "m", "HAC – zapas energii");
            A("Podejście i lądowanie", "taem.v", "800", "m/s", "TAEM – prędkość początku");
            A("Podejście i lądowanie", "taem.dist", "100000", "m", "TAEM – odległość początku");
            // --- 1.69.3: nosiciel (GSR Spirali, Tu-95KM) – wznoszenie do zrzutu, „pattern = release”
            A("Zrzut z nosiciela", "rel.mach", "6", "", "koniec rozpędzania: Mach (próba: 4)");
            A("Zrzut z nosiciela", "rel.alt", "27700", "m", "… albo wysokość n.p.m. (próba: 24000)");
            A("Zrzut z nosiciela", "rel.inc", "51.6", "°", "nachylenie orbity docelowej – kurs liczony na bieżąco z szerokości (Bajkonur 51,6° → ~62°)");
            A("Zrzut z nosiciela", "rel.south", "0", "", "1 = gałąź południowa (kurs na południowy wschód)");
            A("Zrzut z nosiciela", "rel.q0", "22", "kPa", "zadane ciśnienie dynamiczne do rel.qMach0");
            A("Zrzut z nosiciela", "rel.qMach0", "0.85", "", "do tego Macha q = rel.q0");
            A("Zrzut z nosiciela", "rel.q1", "42", "kPa", "zadane q od rel.qMach1 (GSR: trasa projektowa, zwolnienie przy ~42 kPa)");
            A("Zrzut z nosiciela", "rel.qMach1", "2", "", "od tego Macha q = rel.q1");
            A("Zrzut z nosiciela", "rel.qCapK", "1.15", "", "automat prędkości nie daje q ponad tyle × zadane");
            A("Zrzut z nosiciela", "rel.kH", "0.02", "1/s", "prędkość pionowa na metr uchybu wysokości");
            A("Zrzut z nosiciela", "rel.vsMax", "60", "m/s", "najwyższa prędkość pionowa");
            A("Zrzut z nosiciela", "rel.vsMin", "-15", "m/s", "najmniejsza (zniżanie, gdy za wysoko)");
            A("Zrzut z nosiciela", "rel.turnMach", "0.9", "", "zakręt na kurs zrzutu do tego Macha z przechyleniem rel.bankLow, wyżej najwyżej rel.bankHigh");
            A("Zrzut z nosiciela", "rel.bankLow", "20", "°", "przechylenie zakrętu przed rel.turnMach");
            A("Zrzut z nosiciela", "rel.bankHigh", "8", "°", "przechylenie poprawek kursu powyżej rel.turnMach");
            A("Zrzut z nosiciela", "rel.endGamma", "10", "°", "na końcu tor tyle stopni w górę (zwolnienie)");
            A("Zrzut z nosiciela", "rel.pullRate", "0.25", "°/s", "tempo podciągania toru na końcu (0,25°/s przy Mach 6 ≈ 1,8 g); „gotowy” po osiągnięciu rel.endGamma − 1°");
            A("Zrzut z nosiciela", "rel.endTime", "60", "s", "po „gotowy” tor w górę najdłużej tyle, potem trzymanie wysokości");
            A("Zrzut z nosiciela", "rel.sepVs", "-20", "m/s", "po wykryciu zwolnienia nosiciel: gaz jałowy i tyle pionowo (zniżanie – odejście od rakiety)");
            A("Zrzut z nosiciela", "burn.rcsReserve", "8", "jedn.", "zapas monopropelentu na RCS doliczany do paliwa impulsu hamującego (sprawdzenie przed warpem do okna)");
            A("Zrzut z nosiciela", "rel.blockUncontrolled", "1", "", "1 = blokada SPACJI, gdy odłączany statek nie będzie sterowalny (np. MiG bez pilota przy minimumCrew 1); 0 = tylko ostrzeżenie");
            A("Zrzut z nosiciela", "rel.sepTime", "20", "s", "… przez tyle sekund, potem trzymanie wysokości");
            A("Zrzut z nosiciela", "rel.save", "1", "", "1 = zapis gry „przed_zwolnieniem” na końcu rozpędzania");
            A("Autopilot samolotu", "ap.yawDamper", "0", "", "tłumik odchylenia: 0 = wył., 1 = MechJeb YawKp 3 / YawKd 1,5 (ślizg), samoczynnie słabszy przy bujaniu");
            A("Ogranicznik prędkości", "lim.bypassSec", "60", "s", "obejście ogranicznika kasuje się samo po tylu sekundach (i po rozdzieleniu statku)");
            A("Ekrany", "tv.fps", "25", "1/s", "Ekrany TV КУРС/ПУМ – klatek na sekundę (0 = każda klatka gry)");
        }

        public static string GlobalFile
        {
            get { return Paths.InPluginData("Ustawienia.cfg"); }
        }
        public static string ListFile
        {
            get { return Paths.InPluginData("USTAWIENIA_lista.txt"); }
        }

        static bool IsSettingKey(string k) { return k.IndexOf('.') > 0 && !k.StartsWith("thrust.", StringComparison.OrdinalIgnoreCase); }

        /// <summary>Wczytuje ustawienia: domyślne → Ustawienia.cfg → plik programu → rakiety.cfg (węzeł RAKIETA statku). Zwraca opis zmienionych.</summary>
        public static string Load(ConfigNode program, ConfigNode ship = null, ConfigNode template = null, ConfigNode vehicle = null)
        {
            vals.Clear(); cacheD.Clear(); Extra.Clear();
            var changed = new List<string>();
            try
            {
                if (File.Exists(GlobalFile))
                {
                    ConfigNode root = ConfigNode.Load(GlobalFile);
                    ConfigNode n = root != null ? (root.GetNode("USTAWIENIA") ?? root) : null;
                    if (n != null) foreach (ConfigNode.Value v in n.values) Put(v.name, v.value, "Ustawienia.cfg", changed);
                }
            }
            catch (Exception e) { Debug.Log("[RSSBalancer] Ustawienia.cfg: " + e.Message); }
            // 1.67: profil samolotu (PluginData/Vehicles, np. pat.alt = 500) – przed programem: program ma pierwszeństwo
            if (vehicle != null)
                foreach (ConfigNode.Value v in vehicle.values) if (v.name.IndexOf('.') > 0 && (IsSettingKey(v.name) || byKey.ContainsKey(v.name))) Put(v.name, v.value, "profil samolotu", changed);
            if (program != null)
            {
                foreach (ConfigNode.Value v in program.values) if (IsSettingKey(v.name) || byKey.ContainsKey(v.name)) Put(v.name, v.value, "program", changed);
                // zgodność wstecz
                if (program.HasValue("separationFar")) Put("sep.far", program.GetValue("separationFar"), "program", changed);
            }
            // 1.60.1: ustawienia jednej rakiety (rakiety.cfg, np. mj.ascent.PitchRate = 0.5 dla Protona z Kvantem-2) –
            // ten sam program „dowolna rakieta” leci każdą rakietą z jej własnymi liczbami, bez kopii programu.
            // 1.60.1: ustawienia wzorca rakiety (PluginData/Rakiety, węzeł ROCKET) – dla każdego statku z tym wzorcem, przed rakiety.cfg
            if (template != null)
                foreach (ConfigNode.Value v in template.values) if (IsSettingKey(v.name) || byKey.ContainsKey(v.name)) Put(v.name, v.value, "wzorzec rakiety", changed);
            if (ship != null)
                foreach (ConfigNode.Value v in ship.values) if (IsSettingKey(v.name) || byKey.ContainsKey(v.name)) Put(v.name, v.value, "rakiety.cfg", changed);
            WriteList();
            return changed.Count == 0 ? "" : "Ustawienia zmienione: " + string.Join(", ", changed.ToArray());
        }

        static void Put(string k, string v, string src, List<string> changed)
        {
            k = k.Trim(); v = (v ?? "").Trim();
            if (k.Length == 0) return;
            if (byKey.ContainsKey(k)) { vals[k] = v; if (v != byKey[k].def) changed.Add(k + " = " + v + " (" + src + ")"); }
            else
            {
                Extra.RemoveAll(e => string.Equals(e.Key, k, StringComparison.OrdinalIgnoreCase));
                Extra.Add(new KeyValuePair<string, string>(k, v));
                if (!k.StartsWith("mj.", StringComparison.OrdinalIgnoreCase)) Debug.Log("[RSSBalancer] Ustawienia: nieznany klucz " + k + " (" + src + ")");
                changed.Add(k + " = " + v + " (" + src + ")");
            }
        }

        public static double D(string key)
        {
            double x;
            if (cacheD.TryGetValue(key, out x)) return x;
            string s;
            Def d; byKey.TryGetValue(key, out d);
            if (!vals.TryGetValue(key, out s)) s = d != null ? d.def : "0";
            if (!double.TryParse(s.Replace(',', '.'), NumberStyles.Float, Inv, out x))
            { x = d != null ? double.Parse(d.def, Inv) : 0; Debug.Log("[RSSBalancer] Ustawienia: zła liczba „" + s + "” dla " + key); }
            cacheD[key] = x;
            return x;
        }
        public static int I(string key) { return (int)Math.Round(D(key)); }
        public static string S(string key)
        {
            string s; if (vals.TryGetValue(key, out s)) return s.Replace(',', '.');
            Def d; return byKey.TryGetValue(key, out d) ? d.def : "";
        }

        /// <summary>Pola MechJeba z ustawień: prefix „mj.ascent.” itd.</summary>
        public static List<KeyValuePair<string, string>> Mj(string module)
        {
            string pre = "mj." + module + ".";
            var r = new List<KeyValuePair<string, string>>();
            foreach (var e in Extra) if (e.Key.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) r.Add(new KeyValuePair<string, string>(e.Key.Substring(pre.Length), e.Value));
            return r;
        }

        public static void WriteList()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("RSSBalancer – ustawienia programu lotu (bez nowego DLL i bez restartu KSP)");
                sb.AppendLine("Plik tworzony automatycznie przy każdym „Start programu” – nie edytuj go, tylko kopiuj wiersze.");
                sb.AppendLine();
                sb.AppendLine("Gdzie wpisać:");
                sb.AppendLine("  • dla jednego programu: w jego pliku PluginData/Programs/*.cfg, wewnątrz FLIGHT_PROGRAM { … }, np.  rdv.dockSpeed = 0.2");
                sb.AppendLine("  • dla wszystkich programów: PluginData/Ustawienia.cfg:   USTAWIENIA { sep.far = 300 }");
                sb.AppendLine("  Plik programu wygrywa z Ustawienia.cfg. Zmiana działa od następnego „Start programu”.");
                sb.AppendLine();
                sb.AppendLine("Dowolne pole MechJeba (nazwa jak w MechJebie, ustawiane po wartościach programu):");
                sb.AppendLine("  mj.ascent.<pole> = …       moduły Ascent (np. mj.ascent.PitchRate = 0.6)");
                sb.AppendLine("  mj.rendezvous.<pole> = …   MechJebModuleRendezvousAutopilot (np. mj.rendezvous.maxPhasingOrbits = 10)");
                sb.AppendLine("  mj.docking.<pole> = …      MechJebModuleDockingAutopilot (np. mj.docking.overrideSafeDistance = True)");
                sb.AppendLine();
                sb.AppendLine("KLOCKI – czynności do składania misji w krokach programu (STEP { … }), bez nowego DLL:");
                sb.AppendLine("  target = NAZWA                 wybór celu (statek z NAZWĄ w nazwie; nigdy własne stopnie)");
                sb.AppendLine("  engine = ready                 silnik statku gotowy (następny stage, jeśli to sam silnik)");
                sb.AppendLine("  planeBurn = target             korekta płaszczyzny w węźle; w kroku: minDeg = 1 (mniejszej nie robi)");
                sb.AppendLine("  phasingPlan = target           plan orbity fazującej; w kroku: b1Orbit, b3Orbit, b3OrbitSlow, behindKm, minKm");
                sb.AppendLine("  apsisBurn = KIEDY DOKĄD        KIEDY: b1 | pe | ap (+ orbit = N), DOKĄD: km | phasing | arrival | circular");
                sb.AppendLine("  transferBurn = target          Hohmann pod cel; w kroku: orbit = N, behindKm = 10");
                sb.AppendLine("  matchVelocity = ap | now       wyrównanie prędkości z celem");
                sb.AppendLine("  approach = target              zbliżanie jak „Igła” (własne, bez MechJeba); w kroku: stopDist 200, rateK 0.002,");
                sb.AppendLine("                                 vmin 0.3, vmax 10, tolFar 0.5, tolNear 0.1, maxDv 80, doneSpeed 0.15");
                sb.AppendLine("  openParts = target             otwarcie animacji celu (anims = …) i wysunięcie portów obu statków");
                sb.AppendLine("  mechjeb = rendezvous on|off    w kroku: distance, maxSpeed, mj.rendezvous.<pole>");
                sb.AppendLine("  mechjeb = docking on|off       w kroku: speed, mj.docking.<pole>");
                sb.AppendLine("Warunki (when = …): done (poprzedni klocek skończony), targetdist [m], relspeed [m/s], docked,");
                sb.AppendLine("  oraz dotychczasowe: met, alt, apo, peri, stage, timetoap, timetope, autoorbit, orbitdone, aligned …  (łączenie: „a & b”)");
                sb.AppendLine("Błąd klocka zatrzymuje program – statek zostaje na orbicie. Przed każdym impulsem warp jest zatrzymany.");
                sb.AppendLine();
                string g = null;
                foreach (Def d in catalog)
                {
                    if (d.group != g) { g = d.group; sb.AppendLine("--- " + g + " ---"); }
                    string cur = vals.ContainsKey(d.key) ? vals[d.key] : d.def;
                    sb.AppendLine(string.Format(Inv, "{0,-24} = {1,-8} {2,-9} {3}{4}", d.key, d.def, d.unit, d.desc, cur != d.def ? "   [teraz: " + cur + "]" : ""));
                }
                File.WriteAllText(ListFile, sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception e) { Debug.Log("[RSSBalancer] USTAWIENIA_lista.txt: " + e.Message); }
        }
    }
}
