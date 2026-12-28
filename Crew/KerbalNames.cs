using System;
using System.Collections.Generic;
using System.IO;

namespace RSSBalancer
{
    /// <summary>
    /// 1.73: imiona i nazwiska kerbali według pochodzenia. Własna lista: PluginData/Imiona.cfg (Polska, Rosja, Chiny, Korea,
    /// Japonia, Niemcy, USA, Francja, Czechy). Jeśli jest mod KerbalRenamer, jego kultury (z GameDatabase, węzeł KERBALRENAMER)
    /// dochodzą jako dodatkowe – a te same kraje dokładają imion i nazwisk do naszych list. Nazwiska kobiet: wpisane wprost
    /// (FEMALE_SURNAMES / FLASTNAME KerbalRenamera) albo tworzone regułą kraju (pl: -ski → -ska, ru: -ow → -owa, cz: -ý → -á, +ová…).
    /// </summary>
    public static class KerbalNames
    {
        public class Culture
        {
            public string name, id, female = "none";
            public bool familyFirst, fromRenamer;
            public readonly List<string> male = new List<string>(), femaleNames = new List<string>(), surnames = new List<string>(), femaleSurnames = new List<string>();
            public bool Usable { get { return (male.Count > 0 || femaleNames.Count > 0) && surnames.Count > 0; } }
        }

        public static readonly List<Culture> Cultures = new List<Culture>();
        static bool loaded;

        // kraje KerbalRenamera, które uzupełniają nasze listy; "" = pomijane (Rosja – u nas polska transkrypcja, tam angielska;
        // Chiny i Korea – imiona tam są pojedynczymi sylabami; Ukraina – wyłączona na życzenie)
        static readonly Dictionary<string, string> MergeInto = new Dictionary<string, string>
        {
            { "Poland", "pl" }, { "Germany", "de" }, { "USA", "us" }, { "France", "fr" }, { "Czech_Republic", "cz" }, { "Japan", "jp" },
            { "Russia", "" }, { "Ukraine", "" }, { "China", "" }, { "Korea", "" }
        };
        static readonly Dictionary<string, string> PlNames = new Dictionary<string, string>
        {
            { "SPQR", "Rzym (starożytny)" }, { "Denmark", "Dania" }, { "Norway", "Norwegia" }, { "Estonia", "Estonia" }, { "Finland", "Finlandia" },
            { "Israel", "Izrael" }, { "Kazakhstan_or_Uzbekistan", "Kazachstan / Uzbekistan" }, { "Arabia_or_Persia", "Arabia / Persja" },
            { "Bosnia_and_Herzegovina", "Bośnia i Hercegowina" }, { "Turkey", "Turcja" }, { "Portugal", "Portugalia" }, { "Greece", "Grecja" },
            { "Macedonia", "Macedonia" }, { "the_Netherlands", "Holandia" }, { "Great_Britain", "Wielka Brytania" }, { "Italy", "Włochy" },
            { "Iceland", "Islandia" }, { "Spain", "Hiszpania" }, { "Romania", "Rumunia" }, { "Lithuania", "Litwa" }, { "Austria", "Austria" },
            { "Kosovo", "Kosowo" }, { "Albania", "Albania" }, { "Azerbaijan", "Azerbejdżan" }, { "Swiss", "Szwajcaria" }, { "Moldova", "Mołdawia" },
            { "Ireland", "Irlandia" }, { "Slovakia", "Słowacja" }, { "Luxembourg", "Luksemburg" }, { "Hungary", "Węgry" }, { "Latvia", "Łotwa" },
            { "Belgium", "Belgia" }, { "Sweden", "Szwecja" }, { "Montenegro", "Czarnogóra" }, { "Armenia", "Armenia" },
            { "India_or_Sri_Lanka", "Indie / Sri Lanka" }, { "Georgia", "Gruzja" }, { "Belarus", "Białoruś" }, { "Bulgaria", "Bułgaria" },
            { "Malta", "Malta" }, { "Serbia", "Serbia" }, { "Slovenia", "Słowenia" }, { "Vietnam", "Wietnam" }, { "Croatia", "Chorwacja" }
        };
        // reguły nazwisk żeńskich dla pozostałych krajów KerbalRenamera
        static readonly Dictionary<string, string> RenamerFemale = new Dictionary<string, string>
        {
            { "Slovakia", "cz" }, { "Belarus", "ru" }, { "Kazakhstan_or_Uzbekistan", "ru" }, { "Azerbaijan", "ru" }
        };
        static readonly HashSet<string> RenamerFamilyFirst = new HashSet<string> { "Vietnam", "Hungary" };

        public static void EnsureLoaded() { if (!loaded) Reload(); }

        public static void Reload()
        {
            loaded = true;
            Cultures.Clear();
            try
            {
                string f = Paths.InPluginData("Imiona.cfg");
                ConfigNode root = File.Exists(f) ? ConfigNode.Load(f) : null;
                if (root != null)
                    foreach (ConfigNode n in root.GetNodes("NAME_CULTURE"))
                    {
                        Culture c = new Culture
                        {
                            name = n.GetValue("name") ?? "?",
                            id = n.GetValue("id") ?? (n.GetValue("name") ?? "?"),
                            female = (n.GetValue("female") ?? "none").Trim().ToLowerInvariant(),
                            familyFirst = (n.GetValue("familyFirst") ?? "").Trim().ToLowerInvariant() == "true"
                        };
                        Add(c.male, n.GetNode("MALE"), "n"); Add(c.femaleNames, n.GetNode("FEMALE"), "n");
                        Add(c.surnames, n.GetNode("SURNAMES"), "n"); Add(c.femaleSurnames, n.GetNode("FEMALE_SURNAMES"), "n");
                        if (c.Usable) Cultures.Add(c);
                    }
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[RSSBalancer] Imiona.cfg: " + e.Message); }

            // KerbalRenamer (jeśli zainstalowany)
            try
            {
                if (GameDatabase.Instance != null)
                    foreach (ConfigNode kr in GameDatabase.Instance.GetConfigNodes("KERBALRENAMER"))
                        foreach (ConfigNode n in kr.GetNodes("Culture"))
                        {
                            string nm = n.GetValue("name");
                            if (string.IsNullOrEmpty(nm)) continue;
                            string pl;
                            Culture c = new Culture { name = PlNames.TryGetValue(nm, out pl) ? pl : nm.Replace('_', ' '), id = "kr:" + nm, fromRenamer = true };
                            for (int i = 1; i <= 3; i++)
                            {
                                Add(c.male, n.GetNode("MFIRSTNAME" + i), "key"); Add(c.femaleNames, n.GetNode("FFIRSTNAME" + i), "key");
                                Add(c.surnames, n.GetNode("LASTNAME" + i), "key"); Add(c.femaleSurnames, n.GetNode("FLASTNAME" + i), "key");
                            }
                            string into;
                            if (MergeInto.TryGetValue(nm, out into))
                            {
                                Culture own = Cultures.Find(x => x.id == into);
                                if (own != null)
                                {
                                    Union(own.male, c.male); Union(own.femaleNames, c.femaleNames);
                                    // nazwiska: bez form żeńskich wpisanych przez KerbalRenamer między męskie (np. czeskie „Veselá”)
                                    foreach (string sn in c.surnames) if (!own.surnames.Contains(sn) && !(own.female == "cz" && (sn.EndsWith("á") || sn.EndsWith("ová")))) own.surnames.Add(sn);
                                    // nazwiska żeńskie z listy KerbalRenamera tylko tam, gdzie nie mamy reguły
                                    if (own.female == "none") Union(own.femaleSurnames, c.femaleSurnames);
                                }
                                continue;
                            }
                            string rule;
                            c.female = RenamerFemale.TryGetValue(nm, out rule) ? rule : "none";
                            c.familyFirst = RenamerFamilyFirst.Contains(nm);
                            if (c.Usable && !Cultures.Exists(x => x.name == c.name)) Cultures.Add(c);
                        }
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[RSSBalancer] KerbalRenamer – imiona: " + e.Message); }
        }

        static void Add(List<string> to, ConfigNode n, string key)
        {
            if (n == null) return;
            foreach (string v in n.GetValues(key)) { string t = v.Trim(); if (t.Length > 0 && !to.Contains(t)) to.Add(t); }
        }
        static void Union(List<string> to, List<string> from) { foreach (string s in from) if (!to.Contains(s)) to.Add(s); }

        /// <summary>Nazwisko kobiety z męskiego według reguły kraju.</summary>
        public static string FemaleSurname(string m, string rule)
        {
            if (string.IsNullOrEmpty(m)) return m;
            switch (rule)
            {
                case "pl":
                    if (m.EndsWith("ski") || m.EndsWith("cki") || m.EndsWith("dzki") || m.EndsWith("zki")) return m.Substring(0, m.Length - 1) + "a";
                    return m;
                case "ru":
                    if (m.EndsWith("skij") || m.EndsWith("ckij")) return m.Substring(0, m.Length - 2) + "aja";
                    if (m.EndsWith("ski") || m.EndsWith("cki")) return m.Substring(0, m.Length - 1) + "a";
                    if (m.EndsWith("oj") || m.EndsWith("yj")) return m.Substring(0, m.Length - 2) + "aja";
                    if (m.EndsWith("oŭ") || m.EndsWith("eŭ")) return m.Substring(0, m.Length - 1) + "va";   // białoruskie Ivanoŭ → Ivanova
                    if (m.EndsWith("ow") || m.EndsWith("ew") || m.EndsWith("iow") || m.EndsWith("in") || m.EndsWith("yn") ||
                        m.EndsWith("ov") || m.EndsWith("ev")) return m + "a";
                    return m;
                case "ua":
                    if (m.EndsWith("ski") || m.EndsWith("cki")) return m.Substring(0, m.Length - 1) + "a";
                    if (m.EndsWith("ow") || m.EndsWith("ew") || m.EndsWith("iow") || m.EndsWith("in") || m.EndsWith("yn")) return m + "a";
                    return m;                                        // -enko, -uk, -yk, -ar, -al – bez zmian
                case "cz":
                    if (m.EndsWith("í") || m.EndsWith("á")) return m;     // Krejčí; już żeńskie
                    if (m.EndsWith("ý")) return m.Substring(0, m.Length - 1) + "á";
                    if (m.EndsWith("ek")) return m.Substring(0, m.Length - 2) + "ková";
                    if (m.EndsWith("ec")) return m.Substring(0, m.Length - 2) + "cová";
                    if (m.EndsWith("a")) return m.Substring(0, m.Length - 1) + "ová";
                    if (m.EndsWith("e") || m.EndsWith("ě")) return m.Substring(0, m.Length - 1) + "ová";
                    return m + "ová";
            }
            return m;
        }

        /// <summary>Losowe imię i nazwisko z kultury; female – kobieta.</summary>
        public static string Generate(Culture c, bool female, Random rnd)
        {
            List<string> first = female && c.femaleNames.Count > 0 ? c.femaleNames : (!female && c.male.Count > 0 ? c.male : (c.male.Count > 0 ? c.male : c.femaleNames));
            string given = first[rnd.Next(first.Count)];
            string fam;
            if (female && c.femaleSurnames.Count > 0 && (c.female == "none" || rnd.Next(4) == 0)) fam = c.femaleSurnames[rnd.Next(c.femaleSurnames.Count)];
            else
            {
                fam = c.surnames[rnd.Next(c.surnames.Count)];
                if (female) fam = FemaleSurname(fam, c.female);
            }
            return c.familyFirst ? fam + " " + given : given + " " + fam;
        }
    }
}
