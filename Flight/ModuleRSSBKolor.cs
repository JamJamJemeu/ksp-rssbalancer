using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.63: jeden przełącznik „Kolor” dla części modów z osobnymi teksturami kolorów (Tantares). Kolory danej części to
    /// wszystkie warianty, jakie mod ma dla tekstur, z których ta część jest zrobiona – zebrane z całej paczki:
    ///  • przełączniki B9PartSwitch z teksturami (Tantares, TantaresRecolors) – po nazwie tekstury bazowej (currentTexture),
    ///  • warianty stock (ModulePartVariants) bez zmiany modelu – po teksturach części / materiale (materialName),
    ///  • pliki obok tekstury bazowej z dopiskiem koloru (np. texture_aquila_general_1_green obok texture_aquila_general_1).
    /// Tekstura bazowa, której kolor ma jakakolwiek część moda, daje go każdej części z tą teksturą. Nazwy kolorów z różnych
    /// zestawów są ujednolicane (tantares_green, c_green, Green → Zielony). Dotychczasowe przełączniki samych kolorów są
    /// chowane (zostają w części, więc stare statki wczytują się bez błędów, a wybór startowy bierze się z ich stanu);
    /// warianty stock, które zmieniają też model (np. rozmiar osłony), zostają – kolor z tego modułu kładzie się na nie.
    /// Foldery modów: węzły RSSB_KOLORY { folder = … } w cfg. Raport: PluginData/kolory.txt (po pierwszym otwarciu edytora).
    /// </summary>
    public class ModuleRSSBKolor : PartModule
    {
        [KSPField(isPersistant = true, guiActiveEditor = true, guiName = "Kolor")]
        [UI_ChooseOption(scene = UI_Scene.Editor, affectSymCounterparts = UI_Scene.Editor, options = new[] { "" }, display = new[] { "Domyślny" })]
        public string kolor = "";

        [KSPField(isPersistant = true)] public bool ustalony = false;    // wybór startowy już odczytany ze stanu starych przełączników

        private readonly List<string> bases = new List<string>();
        private bool mixedVariants;     // część ma warianty stock zmieniające model – „Domyślny” = nie ruszam tekstur
        private readonly HashSet<int> owned = new HashSet<int>();
        private float checkT;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ indeks kolorów (raz na grę)
        private class BaseInfo { public readonly Dictionary<string, string> opt = new Dictionary<string, string>(); }   // klucz koloru → url tekstury
        private static Dictionary<string, BaseInfo> index;                 // url tekstury bazowej → kolory
        private static Dictionary<string, string> variantToBase;           // url tekstury wariantu → url bazy
        private static Dictionary<string, string> display;                 // klucz koloru → nazwa
        private static HashSet<string> mixedParts;                         // nazwy części z wariantami stock zmieniającymi model
        private static Dictionary<string, List<string>> partBases;         // nazwa części → tekstury bazowe (z prefabrykatu)
        // Tantares kopiuje atlasy do folderów części (texture_lepus_general_1 jest i przy nodze, i przy antenie LK) – tekstura
        // bazowa to więc „atlas”: ta sama nazwa pliku i rozmiar w dowolnym folderze. Krótkie nazwy (a1, n1, a2e) są w każdym
        // folderze inne – tam liczy się pełna ścieżka.
        private static Dictionary<string, string> idOfUrl, repUrl;          // url → id atlasu, id → pierwszy url
        private static Dictionary<string, List<string>> urlsOfId;

        private static readonly HashSet<string> NonColour = new HashSet<string> { "nrm", "normal", "norm", "n", "emi", "emissive", "emit", "em", "s", "spec", "specular", "glow", "mask", "ao", "bump", "alpha", "mat", "metal", "rough", "illum", "light", "lights" };
        private static readonly Dictionary<string, string> Pl = new Dictionary<string, string>
        {
            { "green", "Zielony" }, { "white", "Biały" }, { "black", "Czarny" }, { "grey", "Szary" }, { "dark grey", "Ciemnoszary" },
            { "light grey", "Jasnoszary" }, { "red", "Czerwony" }, { "navy", "Granatowy" }, { "blue", "Niebieski" }, { "tan", "Piaskowy" },
            { "cream", "Kremowy" }, { "yellow", "Żółty" }, { "orange", "Pomarańczowy" }, { "mint", "Miętowy" }, { "pink", "Różowy" },
            { "beige", "Beżowy" }, { "mustard", "Musztardowy" }, { "violet", "Fioletowy" }, { "alt", "Alternatywny" }, { "white grey", "Biało-szary" },
            { "all black", "Cały czarny" }, { "all white", "Cały biały" }, { "all blue", "Cały niebieski" }, { "full grey", "Cały szary" }, { "full white", "Cały biały" }
        };

        private static string Url(Texture t) { return t != null ? t.name.Replace('\\', '/') : null; }
        private static readonly System.Text.RegularExpressions.Regex Generic = new System.Text.RegularExpressions.Regex(@"^[a-z]{0,3}[0-9]+[a-z]?$");
        private static string Id(string url)
        {
            if (url == null) return null;
            string id; if (idOfUrl.TryGetValue(url, out id)) return id;
            string sh = Short(url).ToLowerInvariant();
            Texture2D t = GameDatabase.Instance.GetTexture(url, false);
            id = t != null && !Generic.IsMatch(sh) && sh.Length >= 6 ? "~" + sh + "@" + t.width + "x" + t.height : url;
            idOfUrl[url] = id;
            if (!repUrl.ContainsKey(id)) repUrl[id] = url;
            List<string> l; if (!urlsOfId.TryGetValue(id, out l)) urlsOfId[id] = l = new List<string>();
            if (!l.Contains(url)) l.Add(url);
            return id;
        }
        private static string Short(string url) { int i = url.LastIndexOf('/'); return i >= 0 ? url.Substring(i + 1) : url; }

        /// <summary>Nazwa koloru → klucz wspólny dla zestawów (tantares_green, c_green, Green, TantaresLV Green → green).</summary>
        private static string Key(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.StartsWith("#") ? KSP.Localization.Localizer.Format(raw) : raw;
            if (s.StartsWith("#LOC_")) s = s.Substring(s.LastIndexOf('_') + 1);
            s = s.Trim().ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            foreach (string pre in new[] { "tantareslv ", "tantares lv ", "tantares ", "c " }) if (s.StartsWith(pre)) s = s.Substring(pre.Length);
            s = s.Replace("gray", "grey").Replace("darkgrey", "dark grey").Replace("lightgrey", "light grey").Trim();
            return s.Length == 0 ? null : s;
        }

        private static string Show(string key, string raw)
        {
            string pl; if (Pl.TryGetValue(key, out pl)) return pl;
            int sp = key.LastIndexOf(' ');                      // „green 2” → „Zielony 2”
            if (sp > 0 && Pl.TryGetValue(key.Substring(0, sp), out pl) && int.TryParse(key.Substring(sp + 1), out _)) return pl + key.Substring(sp);
            if (!string.IsNullOrEmpty(raw) && !raw.StartsWith("#") && !raw.Contains("_"))
            {
                string r = raw.Trim();
                foreach (string pre in new[] { "TantaresLV ", "Tantares " }) if (r.StartsWith(pre)) r = r.Substring(pre.Length);
                if (r.Length > 0) return r;
            }
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key);
        }

        private static void Add(string baseUrl, string raw, string texUrl)
        {
            string k = Key(raw);
            if (k == null || string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(texUrl)) return;
            if (GameDatabase.Instance.GetTexture(texUrl, false) == null) return;   // wariant bez pliku – pomijam
            BaseInfo bi; if (!index.TryGetValue(baseUrl, out bi)) index[baseUrl] = bi = new BaseInfo();
            if (!bi.opt.ContainsKey(k)) bi.opt[k] = texUrl;
            if (Id(texUrl) != baseUrl && !variantToBase.ContainsKey(texUrl)) variantToBase[texUrl] = baseUrl;
            if (!display.ContainsKey(k)) display[k] = Show(k, raw);
        }

        private static bool InFolders(AvailablePart ap, List<string> folders)
        {
            string u = (ap.partUrl ?? "").Replace('\\', '/');
            foreach (string f in folders) if (u.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void Build()
        {
            index = new Dictionary<string, BaseInfo>(); variantToBase = new Dictionary<string, string>(); display = new Dictionary<string, string>();
            mixedParts = new HashSet<string>(); partBases = new Dictionary<string, List<string>>();
            idOfUrl = new Dictionary<string, string>(); repUrl = new Dictionary<string, string>(); urlsOfId = new Dictionary<string, List<string>>();
            var folders = new List<string>();
            foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("RSSB_KOLORY")) foreach (string f in n.GetValues("folder")) folders.Add(f.Trim().TrimEnd('/'));
            var allTex = new List<string>();
            foreach (GameDatabase.TextureInfo ti in GameDatabase.Instance.databaseTexture) if (ti != null && ti.name != null) allTex.Add(ti.name.Replace('\\', '/'));
            allTex.Sort(StringComparer.Ordinal);
            int nParts = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                if (ap == null || ap.partPrefab == null || !InFolders(ap, folders)) continue;
                nParts++;
                // tekstury bazowe części: główne tekstury materiałów modelu prefabrykatu, z nazwą materiału
                var mats = new List<KeyValuePair<string, string>>();
                Transform root = ap.partPrefab.transform.Find("model") ?? ap.partPrefab.transform;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || !m.HasProperty("_MainTex")) continue;
                        string u = Url(m.GetTexture("_MainTex"));
                        if (!string.IsNullOrEmpty(u)) mats.Add(new KeyValuePair<string, string>(m.name.Replace(" (Instance)", ""), u));
                    }
                var pb = new List<string>(); foreach (var kv in mats) { Id(kv.Value); if (!pb.Contains(kv.Value)) pb.Add(kv.Value); }
                partBases[ap.name] = pb;
                ConfigNode pc = ap.partConfig;
                if (pc == null) continue;
                foreach (ConfigNode mod in pc.GetNodes("MODULE"))
                {
                    string mn = mod.GetValue("name");
                    if (mn == "ModuleB9PartSwitch")
                        foreach (ConfigNode st in mod.GetNodes("SUBTYPE"))
                        {
                            string raw = st.GetValue("title") ?? st.GetValue("name");
                            foreach (ConfigNode tx in st.GetNodes("TEXTURE"))
                            {
                                string tex = tx.GetValue("texture"), cur = tx.GetValue("currentTexture");
                                string sp = tx.GetValue("shaderProperty");
                                if (string.IsNullOrEmpty(tex) || !string.IsNullOrEmpty(sp) && sp != "_MainTex" || tx.GetValue("isNormalMap") == "true") continue;
                                foreach (var kv in mats) if (string.IsNullOrEmpty(cur) || Short(kv.Value) == cur) Add(Id(kv.Value), raw, tex);
                            }
                        }
                    else if (mn == "ModulePartVariants")
                    {
                        bool mixed = false;
                        foreach (ConfigNode v in mod.GetNodes("VARIANT")) if (v.HasNode("GAMEOBJECTS") || v.HasNode("NODES")) mixed = true;
                        if (mixed) { mixedParts.Add(ap.name); continue; }
                        foreach (ConfigNode v in mod.GetNodes("VARIANT"))
                        {
                            string raw = v.GetValue("displayName") ?? v.GetValue("name");
                            if (raw != null && raw.StartsWith("#")) raw = v.GetValue("themeName") ?? v.GetValue("name");
                            foreach (ConfigNode tx in v.GetNodes("TEXTURE"))
                            {
                                string tex = tx.GetValue("mainTextureURL"), mat = tx.GetValue("materialName");
                                if (string.IsNullOrEmpty(tex)) continue;
                                foreach (var kv in mats) if (string.IsNullOrEmpty(mat) || kv.Key == mat) Add(Id(kv.Value), raw, tex);
                            }
                        }
                        string braw = mod.GetValue("baseThemeName");
                        if (!string.IsNullOrEmpty(braw)) foreach (var kv in mats) Add(Id(kv.Value), braw, kv.Value);
                    }
                }
            }
            // pliki obok bazy: <baza>_<kolor> (bez map normalnych, emisji, połysku i samych numerów)
            var bl = new List<string>();
            foreach (var kv in partBases) foreach (string u in kv.Value) if (!bl.Contains(u)) bl.Add(u);
            foreach (string bu in bl)
            {
                if (variantToBase.ContainsKey(bu)) continue;        // na prefabrykacie był już wariant innej tekstury
                string b = Id(bu), pre = bu + "_";
                int i = allTex.BinarySearch(pre, StringComparer.Ordinal); if (i < 0) i = ~i;
                for (; i < allTex.Count && allTex[i].StartsWith(pre, StringComparison.Ordinal); i++)
                {
                    string suf = allTex[i].Substring(pre.Length), sl = suf.ToLowerInvariant();
                    if (sl.Length == 0 || suf.Contains("/") || sl.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').Length == 0) continue;
                    bool nonc = false; foreach (string w in sl.Split('_')) if (NonColour.Contains(w)) nonc = true;
                    if (nonc) continue;
                    Add(b, suf, allTex[i]);
                }
            }
            Report(nParts, folders);
        }

        private static void Report(int nParts, List<string> folders)
        {
            try
            {
                var sb = new StringBuilder();
                int withOpt = 0;
                var lines = new List<string>();
                foreach (var kv in partBases)
                {
                    var keys = new SortedSet<string>(StringComparer.Ordinal);
                    foreach (string u in kv.Value) { string bb = BaseOf(u); if (bb != null) b2(bb, keys); }
                    if (keys.Count > 0) withOpt++;
                    lines.Add(kv.Key + (mixedParts.Contains(kv.Key) ? " [warianty modelu]" : "") + " | " + keys.Count + " | " + string.Join(", ", keys) + " | bazy: " + string.Join(", ", kv.Value.ToArray()));
                }
                lines.Sort(StringComparer.Ordinal);
                sb.AppendLine("RSSBalancer – kolory części (" + string.Join(", ", folders.ToArray()) + "), " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv));
                sb.AppendLine("części: " + nParts + ", z kolorami: " + withOpt + ", tekstur bazowych z kolorami: " + index.Count + ", kolorów: " + display.Count);
                sb.AppendLine("część | liczba kolorów | kolory | tekstury bazowe");
                foreach (string l in lines) sb.AppendLine(l);
                sb.AppendLine(); sb.AppendLine("tekstura bazowa → kolory");
                var bk = new List<string>(index.Keys); bk.Sort(StringComparer.Ordinal);
                foreach (string b in bk) { var o = new List<string>(); foreach (var kv in index[b].opt) o.Add(kv.Key + "=" + kv.Value); sb.AppendLine(b + " → " + string.Join("; ", o.ToArray())); }
                File.WriteAllText(Path.Combine(Paths.PluginData, "kolory.txt"), sb.ToString());
                Debug.Log("[RSSBalancer] Kolory: " + nParts + " części, " + withOpt + " z kolorami, " + index.Count + " tekstur bazowych, " + display.Count + " kolorów (PluginData/kolory.txt)");
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] Kolory: raport – " + e.Message); }
        }
        private static void b2(string b, SortedSet<string> keys) { BaseInfo bi; if (index.TryGetValue(b, out bi)) foreach (string k in bi.opt.Keys) keys.Add(k); }

        // ------------------------------------------------------------------ część

        private IEnumerable<Renderer> Renderers()
        {
            Transform root = part.transform.Find("model") ?? part.transform;
            return root.GetComponentsInChildren<Renderer>(true);
        }

        /// <summary>Baza dla tekstury obecnej na materiale (sama baza albo baza wariantu).</summary>
        private static string BaseOf(string url)
        {
            if (url == null) return null;
            string b; if (variantToBase.TryGetValue(url, out b)) return b;
            string id = Id(url);
            return index.ContainsKey(id) ? id : null;
        }

        public override void OnStart(StartState state)
        {
            if (!HighLogic.LoadedSceneIsEditor && !HighLogic.LoadedSceneIsFlight) return;
            if (index == null) { try { Build(); } catch (Exception e) { Debug.LogException(e); index = new Dictionary<string, BaseInfo>(); variantToBase = new Dictionary<string, string>(); display = new Dictionary<string, string>(); mixedParts = new HashSet<string>(); partBases = new Dictionary<string, List<string>>(); idOfUrl = new Dictionary<string, string>(); repUrl = new Dictionary<string, string>(); urlsOfId = new Dictionary<string, List<string>>(); } }
            mixedVariants = part.partInfo != null && mixedParts.Contains(part.partInfo.name);
            bases.Clear();
            List<string> pb;
            if (part.partInfo != null && partBases.TryGetValue(part.partInfo.name, out pb)) foreach (string b in pb) { string bb = BaseOf(b) ?? b; if (index.ContainsKey(bb) && !bases.Contains(bb)) bases.Add(bb); }
            var keys = new List<string>();
            foreach (string b in bases) foreach (string k in index[b].opt.Keys) if (!keys.Contains(k)) keys.Add(k);
            keys.Sort((a, c) => string.Compare(display[a], display[c], StringComparison.CurrentCulture));
            BaseField f = Fields["kolor"];
            if (keys.Count == 0) { f.guiActiveEditor = false; return; }
            var opts = new List<string> { "" }; var disp = new List<string> { mixedVariants ? "Wg wariantu" : "Domyślny" };
            foreach (string k in keys) { opts.Add(k); disp.Add(display[k]); }
            var ui = (UI_ChooseOption)f.uiControlEditor;
            ui.options = opts.ToArray(); ui.display = disp.ToArray();
            ui.onFieldChanged = (fld, old) => Apply();
            if (!opts.Contains(kolor)) kolor = "";
            HideOldSwitchers();
            if (HighLogic.LoadedSceneIsEditor) GameEvents.onEditorVariantApplied.Add(OnVariant);
        }

        public override void OnStartFinished(StartState state)
        {
            if (bases.Count == 0) return;
            if (!ustalony) { kolor = Detect(); ustalony = true; }
            Apply();
            HideOldSwitchers();
        }

        private void OnDestroy() { GameEvents.onEditorVariantApplied.Remove(OnVariant); }
        private void OnVariant(Part p, PartVariant v) { if (p == part && bases.Count > 0) Apply(); }

        /// <summary>Wybór startowy ze stanu części (stare przełączniki już nałożyły tekstury): kolor najczęstszego wariantu.</summary>
        private string Detect()
        {
            var cnt = new Dictionary<string, int>();
            foreach (Renderer r in Renderers())
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || !m.HasProperty("_MainTex")) continue;
                    string u = Url(m.GetTexture("_MainTex")), b = BaseOf(u);
                    if (b == null || u == b) continue;
                    foreach (var kv in index[b].opt) if (kv.Value == u) { int c; cnt.TryGetValue(kv.Key, out c); cnt[kv.Key] = c + 1; break; }
                }
            string best = ""; int bc = 0;
            foreach (var kv in cnt) if (kv.Value > bc) { best = kv.Key; bc = kv.Value; }
            return best;
        }

        private void Apply()
        {
            if (bases.Count == 0) return;
            if (kolor == "" && mixedVariants) return;            // tekstury zostają takie, jak ustawił wariant
            foreach (Renderer r in Renderers())
            {
                Material[] ms = r.sharedMaterials; bool changed = false;
                for (int i = 0; i < ms.Length; i++)
                {
                    Material m = ms[i];
                    if (m == null || !m.HasProperty("_MainTex")) continue;
                    string u = Url(m.GetTexture("_MainTex")), b = BaseOf(u);
                    if (b == null || !bases.Contains(b)) continue;
                    string want;
                    if (kolor == "" || !index[b].opt.TryGetValue(kolor, out want)) want = Id(u) == b ? u : repUrl[b];   // domyślnie: atlas bazowy
                    if (want == u) continue;
                    Texture t = GameDatabase.Instance.GetTexture(want, false);
                    if (t == null) continue;
                    if (!owned.Contains(m.GetInstanceID())) { m = new Material(m); owned.Add(m.GetInstanceID()); ms[i] = m; changed = true; }
                    m.SetTexture("_MainTex", t);
                }
                if (changed) r.sharedMaterials = ms;
            }
        }

        /// <summary>Chowa przełączniki samych kolorów (B9 z teksturami na bazach tej części, warianty stock bez zmiany modelu).</summary>
        private void HideOldSwitchers()
        {
            foreach (PartModule pm in part.Modules)
            {
                if (pm == this) continue;
                string mn = pm.moduleName;
                ConfigNode cfg = ModuleCfg(pm);
                if (mn == "ModuleB9PartSwitch" && cfg != null)
                {
                    bool tex = false, other = false;
                    foreach (ConfigNode st in cfg.GetNodes("SUBTYPE"))
                        foreach (ConfigNode c in st.nodes) { if (c.name == "TEXTURE") tex = true; else other = true; }
                    foreach (ConfigNode st in cfg.GetNodes("SUBTYPE")) foreach (ConfigNode.Value v in st.values) if (v.name == "tankType" || v.name == "addedMass" || v.name == "volumeAdded" || v.name == "transform" || v.name == "node") other = true;
                    if (!tex || other) continue;
                    Hide(pm, "currentSubtypeIndex"); Hide(pm, "currentSubtypeTitle");
                    BaseEvent e = pm.Events["ShowSubtypesWindow"]; if (e != null) { e.guiActiveEditor = false; e.guiActive = false; }
                }
                else if (mn == "ModulePartVariants" && !mixedVariants) Hide(pm, "variantIndex");
            }
        }

        private static void Hide(PartModule pm, string field) { BaseField f = pm.Fields[field]; if (f != null) { f.guiActiveEditor = false; f.guiActive = false; } }

        private ConfigNode ModuleCfg(PartModule pm)
        {
            ConfigNode pc = part.partInfo != null ? part.partInfo.partConfig : null;
            if (pc == null) return null;
            int idx = part.Modules.IndexOf(pm), k = 0;
            ConfigNode byName = null;
            foreach (ConfigNode m in pc.GetNodes("MODULE"))
            {
                if (m.GetValue("name") == pm.moduleName)
                {
                    if (byName == null) byName = m;
                    string id = m.GetValue("moduleID"), pid = pm.Fields["moduleID"] != null ? pm.Fields["moduleID"].GetValue(pm) as string : null;
                    if (id != null && pid != null && id == pid) return m;
                }
                k++;
            }
            return idx >= 0 && idx < pc.GetNodes("MODULE").Length && pc.GetNodes("MODULE")[idx].GetValue("name") == pm.moduleName ? pc.GetNodes("MODULE")[idx] : byName;
        }

        public void Update()
        {
            // inne moduły potrafią nałożyć swoje tekstury po zmianie (warianty modelu, przełączniki z teksturą i czymś jeszcze)
            if (!HighLogic.LoadedSceneIsEditor || bases.Count == 0 || Time.time - checkT < 0.5f) return;
            checkT = Time.time;
            Apply();
        }
    }
}
