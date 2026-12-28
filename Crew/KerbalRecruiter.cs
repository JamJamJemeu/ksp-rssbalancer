using System;
using System.Collections.Generic;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.73: zakładka „Kerbale” – nowi kerbale z wybraną płcią, specjalnością i pochodzeniem imienia i nazwiska (jedna albo kilka kultur,
    /// losowanie z zaznaczonych). Lista propozycji do poprawienia ręcznie, potem „Zatrudnij” (do Kompleksu Astronautów)
    /// albo w locie od razu na wolne miejsca aktywnego statku. W karierze płaci się jak przy zwykłym zatrudnieniu.
    /// KerbalRenamer zmienia imię (i cechy) każdego nowego kerbala – przez 5 s pilnujemy, żeby zostało nasze.
    /// Okno: zakładka „Kerbale” w RSSBalancerze (F8, VAB/hangar i lot), w Centrum Kosmicznym osobne okienko pod F8.
    /// </summary>
    public static class KerbalRecruiter
    {
        public class Proposal
        {
            public string name;
            public bool female;
            public string trait;        // Pilot, Engineer, Scientist, Tourist
            public int culture;         // indeks w KerbalNames.Cultures
        }

        static readonly string[] GenderOpts = { "Losowo", "Mężczyzna", "Kobieta" };
        static readonly string[] TraitOpts = { "Losowo", "Pilot", "Inżynier", "Naukowiec", "Turysta" };
        static readonly string[] TraitIds = { "", "Pilot", "Engineer", "Scientist", "Tourist" };
        static readonly HashSet<int> selected = new HashSet<int>();
        static readonly List<Proposal> proposals = new List<Proposal>();
        static readonly System.Random rnd = new System.Random();
        static int gender, trait = 1, count = 1;
        static bool badass, board;
        static string search = "", status;
        static Vector2 cultScroll, propScroll;

        class Guard { public ProtoCrewMember pcm; public string name, trait; public ProtoCrewMember.Gender gender; public bool badass; public float until; }
        static readonly List<Guard> guards = new List<Guard>();

        static string TraitPl(string id)
        {
            int i = Array.IndexOf(TraitIds, id);
            return i > 0 ? TraitOpts[i] : id;
        }

        static KerbalRoster Roster { get { return HighLogic.CurrentGame != null ? HighLogic.CurrentGame.CrewRoster : null; } }

        static bool NameTaken(string n)
        {
            KerbalRoster r = Roster;
            if (r != null && r[n] != null) return true;
            return proposals.Exists(p => p.name == n);
        }

        static Proposal Make()
        {
            List<int> pool = new List<int>(selected);
            if (pool.Count == 0) return null;
            Proposal p = new Proposal();
            p.culture = pool[rnd.Next(pool.Count)];
            p.female = gender == 0 ? rnd.Next(2) == 1 : gender == 2;
            p.trait = trait == 0 ? TraitIds[1 + rnd.Next(3)] : TraitIds[trait];
            KerbalNames.Culture c = KerbalNames.Cultures[p.culture];
            for (int i = 0; i < 60; i++)
            {
                p.name = KerbalNames.Generate(c, p.female, rnd);
                if (!NameTaken(p.name)) break;
            }
            return p;
        }

        // ------------------------------------------------------------------ okno
        public static void Draw()
        {
            KerbalNames.EnsureLoaded();
            List<KerbalNames.Culture> cs = KerbalNames.Cultures;
            if (cs.Count == 0) { GUILayout.Label("Brak list imion (PluginData/Imiona.cfg)."); return; }
            if (Roster == null) { GUILayout.Label("Kerbali można dodawać tylko w wczytanej grze."); return; }

            GUILayout.Label("Pochodzenie imion – zaznacz jedno albo kilka (losowanie z zaznaczonych):");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Szukaj:", GUILayout.Width(50f));
            search = GUILayout.TextField(search ?? "", GUILayout.MinWidth(120f));
            if (GUILayout.Button("Wszystkie", GUILayout.Width(80f))) for (int i = 0; i < cs.Count; i++) selected.Add(i);
            if (GUILayout.Button("Żadna", GUILayout.Width(60f))) selected.Clear();
            GUILayout.EndHorizontal();
            cultScroll = GUILayout.BeginScrollView(cultScroll, GUILayout.Height(150f));
            string q = (search ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < cs.Count; i++)
            {
                if (q.Length > 0 && !cs[i].name.ToLowerInvariant().Contains(q)) continue;
                bool on = selected.Contains(i);
                string lab = cs[i].name + "  (" + cs[i].male.Count + "/" + cs[i].femaleNames.Count + " imion, " + cs[i].surnames.Count + " nazwisk" + (cs[i].fromRenamer ? ", KerbalRenamer" : "") + ")";
                bool nv = GUILayout.Toggle(on, lab);
                if (nv != on) { if (nv) selected.Add(i); else selected.Remove(i); }
            }
            GUILayout.EndScrollView();
            if (selected.Count > 0)
            {
                List<string> names = new List<string>();
                foreach (int i in selected) if (i < cs.Count) names.Add(cs[i].name);
                names.Sort();
                GUILayout.Label("Wybrane: " + string.Join(", ", names.ToArray()));
            }

            GUILayout.Label("Płeć:");
            gender = GUILayout.Toolbar(gender, GenderOpts);
            GUILayout.Label("Specjalność:");
            trait = GUILayout.Toolbar(trait, TraitOpts);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Ilu:", GUILayout.Width(40f));
            if (GUILayout.Button("–", GUILayout.Width(26f))) count = Math.Max(1, count - 1);
            GUILayout.Label(count.ToString(), GUILayout.Width(26f));
            if (GUILayout.Button("+", GUILayout.Width(26f))) count = Math.Min(30, count + 1);
            badass = GUILayout.Toggle(badass, "Twardziel (badass)");
            GUILayout.EndHorizontal();

            GUI.enabled = selected.Count > 0;
            if (GUILayout.Button(proposals.Count == 0 ? "Losuj" : "Losuj od nowa"))
            {
                proposals.Clear();
                for (int i = 0; i < count; i++) { Proposal p = Make(); if (p != null) proposals.Add(p); }
                status = null;
            }
            GUI.enabled = true;

            if (proposals.Count > 0)
            {
                GUILayout.Label("Propozycje (imię i nazwisko można poprawić):");
                propScroll = GUILayout.BeginScrollView(propScroll, GUILayout.Height(Mathf.Min(220f, 28f * proposals.Count + 8f)));
                for (int i = 0; i < proposals.Count; i++)
                {
                    Proposal p = proposals[i];
                    GUILayout.BeginHorizontal();
                    p.name = GUILayout.TextField(p.name ?? "", GUILayout.MinWidth(150f));
                    GUILayout.Label((p.female ? "K" : "M") + ", " + TraitPl(p.trait) + ", " + (p.culture < cs.Count ? cs[p.culture].name : "?"), GUILayout.Width(170f));
                    if (GUILayout.Button(new GUIContent("↻", "Inne imię i nazwisko"), GUILayout.Width(26f)))
                    {
                        Proposal np = Make();
                        if (np != null) { np.female = p.female; np.trait = p.trait; np.culture = p.culture; np.name = null; for (int k = 0; k < 60 && (np.name == null || NameTaken(np.name)); k++) np.name = KerbalNames.Generate(cs[np.culture], np.female, rnd); proposals[i] = np; }
                    }
                    if (GUILayout.Button(new GUIContent("⚥", "Zmień płeć"), GUILayout.Width(26f)))
                    {
                        p.female = !p.female;
                        for (int k = 0; k < 60; k++) { string n = KerbalNames.Generate(cs[p.culture], p.female, rnd); if (!NameTaken(n)) { p.name = n; break; } }
                    }
                    if (GUILayout.Button("x", GUILayout.Width(22f))) { proposals.RemoveAt(i); GUILayout.EndHorizontal(); break; }
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();

                Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
                int free = 0;
                if (v != null && v.loaded) foreach (Part pt in v.parts) free += Math.Max(0, pt.CrewCapacity - pt.protoModuleCrew.Count);
                if (v != null && v.loaded) board = GUILayout.Toggle(board, "Od razu na pokład „" + v.vesselName + "” (wolnych miejsc: " + free + ")");
                else board = false;

                double cost = 0;
                bool career = HighLogic.CurrentGame.Mode == Game.Modes.CAREER && Funding.Instance != null;
                if (career)
                {
                    int active = Roster.GetActiveCrewCount();
                    for (int i = 0; i < proposals.Count; i++) cost += GameVariables.Instance.GetRecruitHireCost(active + i);
                }
                if (GUILayout.Button("Zatrudnij (" + proposals.Count + ")" + (career ? " – " + cost.ToString("N0") + " √" : ""))) Hire(career, cost, board ? v : null);
            }
            if (!string.IsNullOrEmpty(status)) GUILayout.Label(status);
        }

        static void Hire(bool career, double cost, Vessel boardTo)
        {
            KerbalRoster r = Roster;
            if (career && Funding.Instance.Funds < cost) { status = "Za mało funduszy: potrzeba " + cost.ToString("N0") + " √."; return; }
            List<string> done = new List<string>(), bad = new List<string>();
            int seated = 0;
            foreach (Proposal p in proposals)
            {
                string n = (p.name ?? "").Trim();
                if (n.Length == 0 || r[n] != null) { bad.Add(n.Length == 0 ? "(puste)" : n + " (już jest)"); continue; }
                ProtoCrewMember.KerbalType kt = p.trait == "Tourist" ? ProtoCrewMember.KerbalType.Tourist : ProtoCrewMember.KerbalType.Crew;
                ProtoCrewMember pcm = r.GetNewKerbal(kt);
                if (pcm == null) { bad.Add(n + " (KSP nie utworzył)"); continue; }
                Apply(pcm, n, p.female ? ProtoCrewMember.Gender.Female : ProtoCrewMember.Gender.Male, p.trait, badass);
                guards.Add(new Guard { pcm = pcm, name = n, trait = p.trait, gender = pcm.gender, badass = badass, until = Time.realtimeSinceStartup + 5f });
                if (career) Funding.Instance.AddFunds(-GameVariables.Instance.GetRecruitHireCost(r.GetActiveCrewCount() - 1), TransactionReasons.CrewRecruited);
                if (boardTo != null)
                {
                    Part seat = boardTo.parts.Find(pt => pt.CrewCapacity > pt.protoModuleCrew.Count);
                    if (seat != null) { seat.AddCrewmember(pcm); pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned; seated++; }
                }
                done.Add(n);
            }
            if (seated > 0) { boardTo.CrewListSetDirty(); Vessel.CrewWasModified(boardTo); boardTo.SpawnCrew(); GameEvents.onVesselCrewWasModified.Fire(boardTo); }
            status = (done.Count > 0 ? "Zatrudnieni: " + string.Join(", ", done.ToArray()) + (seated > 0 ? " (na pokładzie: " + seated + ")" : "") : "Nikt nie został zatrudniony.") +
                     (bad.Count > 0 ? "\nPominięci: " + string.Join(", ", bad.ToArray()) : "");
            Debug.Log("[RSSBalancer] Kerbale: " + status.Replace("\n", " | "));
            proposals.Clear();
        }

        static void Apply(ProtoCrewMember pcm, string name, ProtoCrewMember.Gender g, string trait, bool tough)
        {
            if (pcm.name != name) pcm.ChangeName(name);
            pcm.gender = g;
            if (pcm.experienceTrait == null || pcm.experienceTrait.TypeName != trait) KerbalRoster.SetExperienceTrait(pcm, trait);
            pcm.isBadass = tough;
        }

        /// <summary>Co klatkę (KerbalRecruiterHost): KerbalRenamer przemianowuje nowych kerbali chwilę po dodaniu – przywracamy nasze dane.</summary>
        public static void Tick()
        {
            if (guards.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            for (int i = guards.Count - 1; i >= 0; i--)
            {
                Guard g = guards[i];
                if (g.pcm != null && (g.pcm.name != g.name || g.pcm.gender != g.gender || (g.pcm.experienceTrait != null && g.pcm.experienceTrait.TypeName != g.trait)))
                {
                    Debug.Log("[RSSBalancer] Kerbale: przywracam „" + g.name + "” (było „" + g.pcm.name + "”)");
                    Apply(g.pcm, g.name, g.gender, g.trait, g.badass);
                }
                if (now > g.until) guards.RemoveAt(i);
            }
        }
    }

    /// <summary>Pilnowanie nowych kerbali we wszystkich scenach i okienko „Kerbale” w Centrum Kosmicznym (F8).</summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class KerbalRecruiterHost : MonoBehaviour
    {
        bool show;
        Rect win = new Rect(200, 120, 470, 300);
        const int WinId = 0x5B4C11;
        const string LockId = "RSSBalancer_Kerbale";

        void Update()
        {
            KerbalRecruiter.Tick();
            if (HighLogic.LoadedScene == GameScenes.SPACECENTER && Input.GetKeyDown(KeyCode.F8)) show = !show;
            if (!show) InputLockManager.RemoveControlLock(LockId);
        }

        void OnDestroy() { InputLockManager.RemoveControlLock(LockId); }

        void OnGUI()
        {
            if (!show || HighLogic.LoadedScene != GameScenes.SPACECENTER || Hud.Hidden) { InputLockManager.RemoveControlLock(LockId); return; }
            float sc = Mathf.Clamp(BalancerSettings.WindowScale, 0.6f, 1.6f);
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(sc, sc, 1f));
            bool wrap = GUI.skin.label.wordWrap; GUI.skin.label.wordWrap = true;
            win = GUILayout.Window(WinId, win, id =>
            {
                KerbalRecruiter.Draw();
                GUILayout.Space(6f);
                PadFloodlights.DrawControls();   // 1.76
                if (GUILayout.Button("Zamknij (F8)")) show = false;
                GUI.DragWindow();
            }, "RSSBalancer – Kerbale", GUILayout.Width(470f));
            GUI.skin.label.wordWrap = wrap;
            if (win.Contains(Event.current.mousePosition)) InputLockManager.SetControlLock(ControlTypes.KSC_ALL, LockId);
            else InputLockManager.RemoveControlLock(LockId);
            GUI.matrix = old;
        }
    }
}
