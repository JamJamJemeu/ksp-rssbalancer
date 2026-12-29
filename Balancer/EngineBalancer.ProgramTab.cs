using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Okno F8: zakładka Program lotu.</summary>
    public partial class EngineBalancer
    {
        // ================================================================== zakładka: Program lotu
        private bool airportsLoaded, airportsOpen;
        private Vector2 progListScroll;
        private string[] progNames; private int progNamesVer = -1;   // nazwy programów dla listy wyboru – budowane po Reload, nie co klatkę
        private Vector2 airportScroll;

        // Pola orbity dla programów z „autoOrbit”: puste = wartości z pliku programu.
        private string AutoOrbitText()
        {
            string pe = aoPe.Trim().Replace(',', '.'), ap = aoAp.Trim().Replace(',', '.'), inc = aoInc.Trim().Replace(',', '.');
            if (pe == "" && ap == "" && inc == "") return "";
            string alt = pe == "" ? (ap == "" ? "auto" : ap) : (ap == "" ? pe : pe + "-" + ap);
            return alt + " " + (inc == "" ? "auto" : inc);
        }

        private void DrawAutoOrbitFields(FlightPrograms.Program p)
        {
            if (aoFor != progSel)
            {
                aoFor = progSel; aoCheck = "";
                string f = FlightPrograms.AutoOrbitFromFile(p);
                string[] w = f.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                aoPe = aoAp = aoInc = "";
                if (w.Length > 0 && w[0].ToLowerInvariant() != "auto")
                {
                    string[] pa = w[0].Split(new[] { '-', 'x', 'X', '×', '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (pa.Length > 0) aoPe = pa[0];
                    if (pa.Length > 1) aoAp = pa[1];
                }
                if (w.Length > 1 && w[1].ToLowerInvariant() != "auto") aoInc = w[1];
                // ostatni stage rakiety: zapamiętany dla tego statku, inaczej z pliku programu, inaczej 0 (wszystkie)
                int saved = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? FlightPrograms.SavedLastStage(FlightGlobals.ActiveVessel.vesselName) : -1;
                int file = FlightPrograms.LastStageFromFile(p);
                aoLast = (saved >= 0 ? saved : file).ToString();
                string sat = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? FlightPrograms.SavedStageAt(FlightGlobals.ActiveVessel.vesselName) : null;
                aoStageAtTxt = sat ?? "";
                // rakieta: zapamiętana dla statku, inaczej rozpoznana; gdy dla statku nic nie zapamiętano – staging z wzorca od razu
                aoTpl = ""; aoTplHow = ""; aoPlanLines.Clear();
                string ship = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.vesselName : null;
                string st = ship != null ? FlightPrograms.SavedTemplate(ship) : null;
                if (!string.IsNullOrEmpty(st)) { aoTpl = st; aoTplHow = "zapamiętana dla statku"; }
                else
                {
                    Refresh();
                    RocketTemplates.RocketDef best = RocketTemplates.Best(groups);
                    if (best != null) { aoTpl = best.name; aoTplHow = "rozpoznana"; }
                }
                if (saved < 0 && sat == null && aoTpl.Length > 0 && aoTpl != "-") ApplyTplPlan(false);
            }
            GUILayout.Space(4f);
            GUILayout.Label("Orbita docelowa (puste = auto: niska orbita nad atmosferą, nachylenie = szerokość startu; apogeum puste = orbita kołowa):");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Perygeum [km]", GUILayout.Width(95f)); aoPe = GUILayout.TextField(aoPe, GUILayout.Width(60f));
            GUILayout.Label("  Apogeum [km]", GUILayout.Width(95f)); aoAp = GUILayout.TextField(aoAp, GUILayout.Width(60f));
            GUILayout.Label("  Nachylenie [°]", GUILayout.Width(100f)); aoInc = GUILayout.TextField(aoInc, GUILayout.Width(50f));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Ostatni stage rakiety", "Najniższy numer stage'a, który jest jeszcze rakietą. Niższe stage'e (statek: oddzielenie, silnik statku, lądowanie) MechJeb pominie i nie odpali, Δv liczone bez nich. 0 = wszystkie. Zapamiętuje się dla tego statku przy starcie."), GUILayout.Width(150f));
            aoLast = GUILayout.TextField(aoLast, GUILayout.Width(40f));
            GUILayout.Label(AoLastStage(p) > 0 ? "  stage'e < " + AoLastStage(p) + " to statek – MechJeb ich nie odpali" : "  0 = MechJeb stage'uje do końca (np. Blok L + satelita)");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Stage o czasie", "Zdarzenia czas:stage, np. „114:8 157:6” – wieża SAS i owiewka Sojuza; „a110:6” – na wysokości 110 km; „h1.5:7” – gorące rozdzielenie (stage 7, gdy pracującemu stopniowi zostanie 1,5 s). Program odpala stage, tylko jeśli jest następny w kolejce. Zapamiętuje się dla tego statku; „Staging z wzorca” wylicza to z konstrukcji."), GUILayout.Width(150f));
            aoStageAtTxt = GUILayout.TextField(aoStageAtTxt, GUILayout.Width(160f));
            int nEv = FlightPrograms.ParseStageAt(aoStageAtTxt).Count;
            GUILayout.Label(nEv > 0 ? "  " + nEv + " zdarzeń" : "  puste = brak");
            GUILayout.EndHorizontal();
            DrawAoRocket();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Sprawdź", GUILayout.Width(90f)))
                aoCheck = HighLogic.LoadedSceneIsFlight ? FlightProgramRunner.CheckAutoOrbit(AutoOrbitText() == "" ? FlightPrograms.AutoOrbitFromFile(p) : AutoOrbitText(), Math.Max(0, AoLastStage(p))) : "Sprawdzenie działa w locie (rakieta na wyrzutni).";
            if (GUILayout.Button("Jak w pliku", GUILayout.Width(100f))) { aoFor = -1; }
            if (GUILayout.Button("Auto", GUILayout.Width(60f))) { aoPe = aoAp = aoInc = ""; aoCheck = ""; }
            GUILayout.EndHorizontal();
            if (aoCheck != "") GUILayout.Label(aoCheck);
        }

        private RocketTemplates.RocketDef AoTplDef()
        {
            RocketTemplates.EnsureLoaded();
            return aoTpl.Length > 0 && aoTpl != "-" ? RocketTemplates.Defs.Find(x => x.name == aoTpl) : null;
        }

        /// <summary>Staging z wzorca wybranej rakiety → pola „Ostatni stage rakiety” i „Stage o czasie”.</summary>
        private bool ApplyTplPlan(bool report)
        {
            aoPlanLines.Clear();
            RocketTemplates.RocketDef d = AoTplDef();
            if (d == null) { if (report) status = "Wybierz rakietę z listy."; return false; }
            Refresh();
            List<Part> parts = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.parts : null;
            RocketTemplates.Plan pl = RocketTemplates.StagingPlan(d, groups, parts);
            if (!pl.ok) { aoPlanLines.Add("Wzorzec „" + d.name + "” nie pasuje do tej rakiety: " + pl.error); if (report) status = aoPlanLines[0]; return false; }
            aoLast = pl.lastStage.ToString(CultureInfo.InvariantCulture);
            aoStageAtTxt = pl.events;
            aoPlanLines.AddRange(pl.lines);
            if (report) status = "Staging z wzorca „" + d.name + "”: ostatni stage rakiety " + pl.lastStage + (pl.events.Length > 0 ? ", zdarzenia " + pl.events : ", bez zdarzeń (resztę stage'uje MechJeb po wypaleniu)");
            return true;
        }

        private void DrawAoRocket()
        {
            RocketTemplates.EnsureLoaded();
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Rakieta", "Wzorzec z PluginData/Rakiety: z niego program wylicza staging z obecnej konstrukcji (gorące rozdzielenie, wieża SAS, owiewka, odrzut boosterów, oddzielenie statku)."), GUILayout.Width(150f));
            string lbl = aoTpl == "-" ? "bez wzorca (tylko MechJeb)" : aoTpl.Length == 0 ? "nie rozpoznano – wybierz" : aoTpl;
            if (GUILayout.Button(lbl + (aoTplOpen ? "   ▲" : "   ▼"), GUILayout.Width(250f))) aoTplOpen = !aoTplOpen;
            if (aoTplHow.Length > 0) GUILayout.Label("  " + aoTplHow);
            GUILayout.EndHorizontal();
            if (aoTplOpen)
            {
                GUILayout.BeginVertical("box");
                GUILayout.BeginHorizontal();
                GUILayout.Label("Szukaj:", GUILayout.Width(52f));
                aoTplSearch = GUILayout.TextField(aoTplSearch ?? "", 40);
                GUILayout.EndHorizontal();
                string q = (aoTplSearch ?? "").Trim().ToLowerInvariant();
                aoTplScroll = GUILayout.BeginScrollView(aoTplScroll, GUILayout.Height(170f));
                if (GUILayout.Button((aoTpl == "-" ? "● " : "   ") + "Bez wzorca – staging tylko przez MechJeba", GUI.skin.label)) { aoTpl = "-"; aoTplHow = "wybrana"; aoTplOpen = false; aoPlanLines.Clear(); }
                foreach (RocketTemplates.RocketDef d in RocketTemplates.Defs)
                {
                    if (q.Length > 0 && d.name.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0 && d.aliases.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0) continue;
                    bool fits = RocketTemplates.Score(d, groups) > 0;
                    if (GUILayout.Button((d.name == aoTpl ? "● " : "   ") + d.name + (fits ? "   ✓ pasuje" : ""), GUI.skin.label))
                    { aoTpl = d.name; aoTplHow = "wybrana"; aoTplOpen = false; ApplyTplPlan(true); }
                }
                GUILayout.EndScrollView();
                GUILayout.EndVertical();
            }
            GUILayout.BeginHorizontal();
            GUI.enabled = AoTplDef() != null;
            if (GUILayout.Button(new GUIContent("Staging z wzorca", "Wylicza z obecnej konstrukcji ostatni stage rakiety i zdarzenia stagingu jak w prawdziwej rakiecie i wpisuje je w pola powyżej."), GUILayout.Width(140f))) { ApplyTplPlan(true); aoPlanShow = true; }
            GUI.enabled = true;
            if (aoPlanLines.Count > 0 && GUILayout.Button(aoPlanShow ? "Ukryj plan" : "Pokaż plan", GUILayout.Width(100f))) aoPlanShow = !aoPlanShow;
            GUILayout.EndHorizontal();
            if (aoPlanShow && aoPlanLines.Count > 0)
            {
                GUILayout.BeginVertical("box");
                foreach (string l in aoPlanLines) GUILayout.Label(l);
                GUILayout.EndVertical();
            }
        }

        /// <summary>Start programu z zakładki (pliki czytane od nowa – zmiany w .cfg działają bez restartu KSP).</summary>
        private int startStep;
        private List<string> nearbyRows = new List<string>();
        private List<int> nearbyLvl = new List<int>();

        /// <summary>1.77: do 6 najbliższych statków w zasięgu fizyki: nazwa, odległość, prędkość względna (+ oddala, − zbliża), masa,
        /// czy blokuje warp (bliżej niż sep.safeDist), czy pomijany jako drobny odłamek (&lt; 0,5 t i &lt; 3 % masy).</summary>
        private void DrawNearby()
        {
            Vessel me = FlightGlobals.ActiveVessel;
            if (me == null) return;
            if (Event.current.type == EventType.Layout)
            {
                nearbyRows.Clear(); nearbyLvl.Clear();
                double myM = me.GetTotalMass(), safe = FlightProgramRunner.SepSafeDist;
                var lst = new List<KeyValuePair<double, Vessel>>();
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                    if (o != null && o != me) lst.Add(new KeyValuePair<double, Vessel>((o.CoMD - me.CoMD).magnitude, o));
                lst.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (var kv in lst.Take(6))
                {
                    Vessel o = kv.Value; double d = kv.Key, om = o.GetTotalMass();
                    Vector3d away = (me.CoMD - o.CoMD).normalized;
                    double open = Vector3d.Dot(me.obt_velocity - o.obt_velocity, away);
                    bool small = om < 0.5 && om < 0.03 * myM;
                    int lvl = small ? 0 : d < safe ? 2 : d < 2 * safe ? 1 : 0;
                    nearbyRows.Add(o.vesselName + " – " + (d < 10000 ? d.ToString("F0", CultureInfo.InvariantCulture) + " m" : (d / 1000).ToString("F1", CultureInfo.InvariantCulture) + " km") +
                                   ", " + (open >= 0 ? "oddala się " : "zbliża się ") + Math.Abs(open).ToString("F2", CultureInfo.InvariantCulture) + " m/s, " +
                                   om.ToString(om < 10 ? "F2" : "F0", CultureInfo.InvariantCulture) + " t" +
                                   (small ? " (drobny – pomijany)" : d < safe ? " – BLOKUJE warp / odejście (< " + safe.ToString("F0", CultureInfo.InvariantCulture) + " m)" : ""));
                    nearbyLvl.Add(lvl);
                }
            }
            BeginSection("Obiekty w pobliżu");
            if (nearbyRows.Count == 0) GUILayout.Label("Brak innych statków w zasięgu fizyki.");
            for (int i = 0; i < nearbyRows.Count; i++)
            {
                Color oc = GUI.color;
                GUI.color = nearbyLvl[i] == 2 ? Color.red : nearbyLvl[i] == 1 ? Color.yellow : oc;
                GUILayout.Label(nearbyRows[i]);
                GUI.color = oc;
            }
            EndSection();
        }
        static readonly double[] OffsetSteps = { 0, 50, 100, 200, 300, 500, 1000, 2000, 5000 };
        static readonly string[] OffsetDirs = { "auto", "N", "E", "S", "W" };
        private void StartSelectedProgram() { StartSelectedProgram(0); }

        private void StartSelectedProgram(int fromStep)
        {
            FlightProgramRunner run = FlightProgramRunner.Instance;
            if (run == null || run.Active) return;
            string selName = FlightPrograms.Programs[progSel].name;
            FlightPrograms.Reload();
            int ix = FlightPrograms.Programs.FindIndex(x => x.name == selName);
            if (ix >= 0) progSel = ix; else progSel = Math.Min(progSel, FlightPrograms.Programs.Count - 1);
            bool hasAo = FlightPrograms.HasAutoOrbit(FlightPrograms.Programs[progSel]);
            FlightPrograms.AutoOrbitOverride = hasAo ? AutoOrbitText() : "";
            FlightPrograms.LastStageOverride = hasAo ? AoLastStage(FlightPrograms.Programs[progSel]) : -1;
            FlightPrograms.StageAtOverride = hasAo ? aoStageAtTxt : null;
            FlightPrograms.TemplateOverride = hasAo && aoTpl.Length > 0 ? aoTpl : null;
            if (hasAo && FlightGlobals.ActiveVessel != null && aoTpl.Length > 0) FlightPrograms.SaveTemplate(FlightGlobals.ActiveVessel.vesselName, aoTpl);
            FlightPrograms.Program sp = FlightPrograms.Programs[progSel];
            run.Begin(sp, fromStep > 0); status = run.LastMessage;
            if (fromStep > 0 && run.Active && fromStep < sp.steps.Count)
            {
                run.Current = fromStep;
                status = "Program „" + sp.name + "” od kroku " + (fromStep + 1) + ": " + sp.steps[fromStep].name;
                FlightLogger.Event("Program lotu: start od kroku „" + sp.steps[fromStep].name + "”");
            }
        }

        /// <summary>Rakieta nierozpoznana – okno z listą wzorców (wybór wylicza staging i startuje program).</summary>
        private void AskRocketThenStart()
        {
            var opts = new List<DialogGUIBase>();
            opts.Add(new DialogGUIContentSizer(UnityEngine.UI.ContentSizeFitter.FitMode.Unconstrained, UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize, true));
            Refresh();
            foreach (RocketTemplates.RocketDef d in RocketTemplates.Defs)
            {
                RocketTemplates.RocketDef dd = d;
                bool fits = RocketTemplates.Score(d, groups) > 0;
                opts.Add(new DialogGUIButton(d.name + (fits ? "   ✓ pasuje" : ""), () =>
                {
                    aoTpl = dd.name; aoTplHow = "wybrana";
                    if (!ApplyTplPlan(true)) { ScreenMessages.PostScreenMessage("„" + dd.name + "” nie pasuje do tej rakiety – staging bez zmian", 6f, ScreenMessageStyle.UPPER_CENTER); }
                    StartSelectedProgram();
                }, 520f, 24f, true));
            }
            opts.Add(new DialogGUIButton("Bez wzorca – staging tylko przez MechJeba", () => { aoTpl = "-"; aoTplHow = "wybrana"; StartSelectedProgram(); }, 520f, 24f, true));
            opts.Add(new DialogGUIButton("Anuluj", () => { }, 520f, 24f, true));
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RSSBalancerAskRocket", "Nie rozpoznano rakiety. Wybierz wzorzec – program wyliczy z konstrukcji staging jak w prawdziwej rakiecie (gorące rozdzielenie, wieża SAS, owiewka, oddzielenie statku).",
                    "Start na orbitę – jaka to rakieta?", HighLogic.UISkin, 560f,
                    new DialogGUIScrollList(new Vector2(540f, 360f), false, true,
                        new DialogGUIVerticalLayout(10, 100, 4, new RectOffset(6, 24, 6, 6), TextAnchor.UpperLeft, opts.ToArray()))),
                false, HighLogic.UISkin);
        }

        private string progSearch = "", progFilterKey;
        private readonly System.Collections.Generic.List<int> progFilter = new System.Collections.Generic.List<int>();
        private string[] progFilterNames = new string[0];

        /// <summary>Małe litery bez polskich znaków (wyszukiwanie programów: „zrzut” znajdzie „ZRZUT”, „lodz” – „łódź”).</summary>
        private static string Fold(string t)
        {
            if (string.IsNullOrEmpty(t)) return "";
            char[] c = t.ToLowerInvariant().ToCharArray();
            for (int i = 0; i < c.Length; i++)
            {
                switch (c[i]) { case 'ą': c[i] = 'a'; break; case 'ć': c[i] = 'c'; break; case 'ę': c[i] = 'e'; break; case 'ł': c[i] = 'l'; break; case 'ń': c[i] = 'n'; break; case 'ó': c[i] = 'o'; break; case 'ś': c[i] = 's'; break; case 'ź': case 'ż': c[i] = 'z'; break; case '–': c[i] = '-'; break; }
            }
            return new string(c);
        }

        private void DrawProgramTab()
        {
            if (!progLoaded) { FlightPrograms.Reload(); progLoaded = true; }
            FlightProgramRunner run = FlightProgramRunner.Instance;

            // ---- wybór programu
            BeginSection("Program lotu (PluginData/Programs/*.cfg)");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Kroki wykonują się po kolei, każdy czeka na swój warunek. Działa tylko w locie.");
            if (GUILayout.Button("Odśwież listę", GUILayout.Width(110f))) { FlightPrograms.Reload(); status = "Programów: " + FlightPrograms.Programs.Count; }
            GUILayout.EndHorizontal();
            if (FlightPrograms.Programs.Count == 0) { GUILayout.Label("Brak programów w folderze."); EndSection(); return; }

            if (progNames == null || progNamesVer != FlightPrograms.Version || progNames.Length != FlightPrograms.Programs.Count)
            { progNames = FlightPrograms.Programs.ConvertAll(x => x.name).ToArray(); progNamesVer = FlightPrograms.Version; progFilterKey = null; }
            string[] names = progNames;
            progSel = Mathf.Clamp(progSel, 0, names.Length - 1);
            bool busy = run != null && run.Active;
            // 1.71: wyszukiwanie – słowa (bez wielkości liter i polskich znaków) w nazwie albo opisie programu
            GUILayout.BeginHorizontal();
            GUILayout.Label("Szukaj:", GUILayout.Width(50f));
            progSearch = GUILayout.TextField(progSearch ?? "", GUILayout.MinWidth(160f));
            if (GUILayout.Button("X", GUILayout.Width(24f))) progSearch = "";
            GUILayout.EndHorizontal();
            Vessel pv = FlightGlobals.ActiveVessel;
            string fkey = progSearch + "|" + (pv != null ? pv.id.ToString() + ":" + pv.parts.Count : "");
            if (progFilterKey != fkey)
            {
                progFilterKey = fkey;
                progFilter.Clear();
                string[] words = Fold(progSearch).Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < names.Length; i++)
                {
                    string hay = Fold(names[i] + " " + string.Join(" ", FlightPrograms.Programs[i].description.ToArray()));
                    bool ok = true;
                    foreach (string w in words) if (!hay.Contains(w)) { ok = false; break; }
                    if (ok) progFilter.Add(i);
                }
                // 1.72.4: programy z „requires” pasujące do statku – na górze listy, z ✓
                Func<int, bool> fits = i => FlightPrograms.Programs[i].requires.Count > 0 && pv != null && FlightPrograms.MissingParts(FlightPrograms.Programs[i], pv).Count == 0;
                List<int> top = progFilter.FindAll(i => fits(i)), rest = progFilter.FindAll(i => !fits(i));
                progFilter.Clear(); progFilter.AddRange(top); progFilter.AddRange(rest);
                progFilterNames = progFilter.ConvertAll(i => (fits(i) ? "✓ " : "") + names[i]).ToArray();
            }
            GUI.enabled = !busy;
            if (progFilter.Count == 0) GUILayout.Label("Brak programów pasujących do „" + progSearch + "”.");
            else
            {
                int fsel = progFilter.IndexOf(progSel);
                progListScroll = GUILayout.BeginScrollView(progListScroll, GUILayout.Height(Mathf.Min(150f, 24f * progFilter.Count + 6f)));
                int nsel = GUILayout.SelectionGrid(fsel, progFilterNames, 1);
                GUILayout.EndScrollView();
                if (nsel != fsel && nsel >= 0 && nsel < progFilter.Count) progSel = progFilter[nsel];
            }
            GUI.enabled = true;
            FlightPrograms.Program p = busy ? run.Running : FlightPrograms.Programs[progSel];
            foreach (string d in p.description) GUILayout.Label("• " + d);
            if (p.requires.Count > 0 && FlightGlobals.ActiveVessel != null)
            {
                // 1.72.4: czy program pasuje do statku (wpisy „requires”)
                List<string> miss = FlightPrograms.MissingParts(p, FlightGlobals.ActiveVessel);
                Color c0 = GUI.contentColor;
                GUI.contentColor = miss.Count == 0 ? new Color(0.55f, 1f, 0.55f) : new Color(1f, 0.55f, 0.4f);
                GUILayout.Label(miss.Count == 0 ? "✓ Pasuje do tego statku" : "⚠ Nie pasuje do tego statku – brak części: " + string.Join(", ", miss.ToArray()));
                GUI.contentColor = c0;
            }
            EndSection();

            // ---- kroki
            BeginSection("Kroki" + (busy ? " – trwa: " + p.name : ""));
            progScroll = GUILayout.BeginScrollView(progScroll, GUILayout.Height(200f));
            for (int i = 0; i < p.steps.Count; i++)
            {
                FlightPrograms.Step st = p.steps[i];
                bool cur = run != null && run.Active && run.Running == p && run.Current == i;
                string mark = st.activatedAt >= 0 ? "✓ T+" + st.activatedAt.ToString("F0") + " s " : st.activatedAt == -2 ? "– pominięty " : cur ? "▶ " : "· ";
                GUILayout.BeginHorizontal();
                GUILayout.Label(mark + st.name + "   [" + (st.node.GetValue("when") ?? "always") + "]");
                if (run != null && run.Active && run.Running == p && i >= run.Current && st.activatedAt == -1)
                {
                    bool tgt = run.PhysWarpTarget == i;
                    if (GUILayout.Button(new GUIContent(tgt ? ">> ×3" : ">>", "Przyspiesz czas do tego kroku"), GUILayout.Width(50f))) status = run.WarpToStep(i);
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            // wynik przycisku „>>” widać od razu pod listą (wcześniej tylko na górze okna – wyglądało, jakby przycisk nie działał)
            if (run != null && run.Active && !string.IsNullOrEmpty(status)) GUILayout.Label("→ " + status);

            if (FlightPrograms.HasAutoOrbit(p) && !(run != null && run.Active)) DrawAutoOrbitFields(p);

            GUILayout.BeginHorizontal();
            if (run == null) GUILayout.Label("Program lotu działa tylko w locie.");
            else if (!run.Active)
            {
                if (GUILayout.Button("Start programu"))
                {
                    bool hasAo0 = FlightPrograms.HasAutoOrbit(FlightPrograms.Programs[progSel]);
                    if (hasAo0 && aoTpl.Length == 0 && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.situation == Vessel.Situations.PRELAUNCH) AskRocketThenStart();
                    else StartSelectedProgram();
                }
            }
            else
            {
                if (GUILayout.Button("Pomiń krok")) run.Skip();
                if (GUILayout.Button(">> Następny krok")) status = run.WarpToStep(run.Current);
                if (GUILayout.Button("Zatrzymaj")) { run.Stop(); status = "Program zatrzymany."; }
            }
            GUILayout.EndHorizontal();
            // 1.77: start od wybranego kroku – np. po wczytaniu quicksave'a w połowie lotu (programy nie są w zapisie gry)
            if (run != null && !run.Active && p.steps.Count > 1)
            {
                GUILayout.BeginHorizontal();
                if (startStep >= p.steps.Count) startStep = 0;
                GUILayout.Label("Od kroku:", GUILayout.Width(70f));
                if (GUILayout.Button("<", GUILayout.Width(26f))) startStep = Math.Max(0, startStep - 1);
                GUILayout.Label((startStep + 1) + ". " + p.steps[startStep].name, GUILayout.Width(260f));
                if (GUILayout.Button(">", GUILayout.Width(26f))) startStep = Math.Min(p.steps.Count - 1, startStep + 1);
                if (startStep > 0 && GUILayout.Button("Start od tego kroku")) StartSelectedProgram(startStep);
                GUILayout.EndHorizontal();
            }
            EndSection();

            // ---- lądowanie
            BeginSection("Lądowanie");
            // 1.77: miejsce lądowania misji (Księżyc / inne ciało) – wybrane na starcie albo tutaj; zmiana = przeliczenie Δv
            // 1.77: pulpit przerwania lądowania (sam się pokazuje < 10 km nad ciałem bez atmosfery przy opadaniu)
            if (GUILayout.Button(AbortWindow.ManualShow ? "Ukryj pulpit przerwania lądowania" : "Pulpit przerwania lądowania (ПРЕРЫВАНИЕ ПОСАДКИ)")) AbortWindow.ManualShow = !AbortWindow.ManualShow;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Lądowanie poza Ziemią: " + RssbLandingScenario.Describe());
            if (GUILayout.Button("Zmień / sprawdź", GUILayout.Width(120f)))
            {
                Vessel lv = FlightGlobals.ActiveVessel;
                CelestialBody lb = FlightGlobals.Bodies.FirstOrDefault(x => x.name == RssbLandingScenario.Body);
                if (lb == null && lv != null) lb = lv.mainBody != FlightGlobals.GetHomeBody() ? lv.mainBody : FlightGlobals.Bodies.FirstOrDefault(x => x.referenceBody == lv.mainBody && x != lv.mainBody);
                if (lb != null) LandingSites.Ask(lb, lv, chk => { if (chk != null) status = chk; });
            }
            GUILayout.EndHorizontal();
            if (RssbLandingScenario.Mode == "site")
            {
                // 1.77: odsunięcie od celu (znacznik, flaga, baza) – żeby nie usiąść komuś na głowie
                GUILayout.BeginHorizontal();
                GUILayout.Label("Od celu:", GUILayout.Width(60f));
                int oi = Array.IndexOf(OffsetSteps, RssbLandingScenario.OffsetM); if (oi < 0) oi = 3;
                if (GUILayout.Button("−", GUILayout.Width(26f)) && oi > 0) RssbLandingScenario.OffsetM = OffsetSteps[oi - 1];
                GUILayout.Label(RssbLandingScenario.OffsetM > 0 ? RssbLandingScenario.OffsetM.ToString("F0", CultureInfo.InvariantCulture) + " m" : "w punkcie", GUILayout.Width(70f));
                if (GUILayout.Button("+", GUILayout.Width(26f)) && oi < OffsetSteps.Length - 1) RssbLandingScenario.OffsetM = OffsetSteps[oi + 1];
                GUILayout.Label("strona:", GUILayout.Width(50f));
                int di = Array.IndexOf(OffsetDirs, RssbLandingScenario.OffsetDir); if (di < 0) di = 0;
                if (GUILayout.Button("<", GUILayout.Width(26f))) RssbLandingScenario.OffsetDir = OffsetDirs[(di + OffsetDirs.Length - 1) % OffsetDirs.Length];
                GUILayout.Label(RssbLandingScenario.DirName(RssbLandingScenario.OffsetDir), GUILayout.Width(120f));
                if (GUILayout.Button(">", GUILayout.Width(26f))) RssbLandingScenario.OffsetDir = OffsetDirs[(di + 1) % OffsetDirs.Length];
                GUILayout.EndHorizontal();
            }
            if (run != null)
            {
                bool day = GUILayout.Toggle(run.RequireDaylight, " Lądowanie w dzień (Słońce ≥ 10° nad lotniskiem)");
                if (day != run.RequireDaylight) { run.RequireDaylight = day; run.Replan(); status = day ? "Szukam przelotu z lądowaniem w dzień…" : "Najbliższy przelot, bez względu na porę dnia."; }
            }
            // lotnisko docelowe dla programów z „site = wybrane” (pasy z Lotniska.cfg i z Kerbal Konstructs)
            if (!airportsLoaded) { Airports.Refresh(); airportsLoaded = true; }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Lotnisko docelowe: " + (Airports.Selected != null ? Airports.Selected.name : "—"));
            if (GUILayout.Button(airportsOpen ? "▲ Zwiń" : "▼ Zmień", GUILayout.Width(90f))) airportsOpen = !airportsOpen;
            GUILayout.EndHorizontal();
            if (airportsOpen)
            {
                if (GUILayout.Button("Odśwież listę lotnisk", GUILayout.Width(180f))) { Airports.Refresh(); status = Airports.LastScan; }
                Vessel av = FlightGlobals.ActiveVessel;
                airportScroll = GUILayout.BeginScrollView(airportScroll, GUILayout.Height(160f));
                foreach (Airports.Airport a in Airports.List)
                {
                    string dist = av != null ? " · " + (Airports.GreatCircleM(av.latitude, av.longitude, a.Lat, a.Lon) / 1000).ToString("F0") + " km" : "";
                    string label = (a == Airports.Selected ? "● " : "○ ") + a.name + "  (" + a.Lat.ToString("F2") + "°, " + a.Lon.ToString("F2") + "°, pas " +
                                   (a.length / 1000).ToString("F1") + " km, kurs " + a.Heading.ToString("F0") + "°" + (a.approxHeading ? "?" : "") + ")" + dist;
                    if (GUILayout.Button(label, GUI.skin.label))
                    {
                        Airports.Select(a); airportsOpen = false;
                        status = run != null ? run.AirportChosen(a) : "Lotnisko: " + a.name;
                        if (run != null && run.Active) run.Replan();
                    }
                }
                GUILayout.EndScrollView();
                GUILayout.Label(Airports.LastScan + ". „?” przy kursie – kierunek pasa przybliżony (lepiej dopisać pas do Lotniska.cfg).");
            }
            EndSection();

            // ---- 1.77: obiekty w pobliżu – co zatrzymuje warp / odejście (odrzucone stopnie, osłony, inne statki)
            DrawNearby();

            // ---- stan programu
            if (run == null) return;
            bool anyInfo = !string.IsNullOrEmpty(run.SiteInfo) || !string.IsNullOrEmpty(run.PlanInfo) || !string.IsNullOrEmpty(run.EntryInfo) ||
                           !string.IsNullOrEmpty(run.ApproachInfo) || !string.IsNullOrEmpty(run.AutoOrbitInfo) || !string.IsNullOrEmpty(run.RendezvousInfo) ||
                           !string.IsNullOrEmpty(run.LandingVerdict) || !string.IsNullOrEmpty(run.StallInfo) || !string.IsNullOrEmpty(run.LastMessage);
            if (!anyInfo) return;
            BeginSection("Stan");
            if (run != null && !string.IsNullOrEmpty(run.SiteInfo)) GUILayout.Label(run.SiteInfo);
            if (run != null && !string.IsNullOrEmpty(run.PlanInfo)) GUILayout.Label("Zejście: " + run.PlanInfo);
            if (run != null && !string.IsNullOrEmpty(run.EntryInfo)) GUILayout.Label("Wejście: " + run.EntryInfo);
            if (run != null && !string.IsNullOrEmpty(run.ApproachInfo)) GUILayout.Label("Podejście: " + run.ApproachInfo);
            if (run != null && !string.IsNullOrEmpty(run.AutoOrbitInfo)) GUILayout.Label("Start na orbitę: " + run.AutoOrbitInfo);
            if (run != null && !string.IsNullOrEmpty(run.RendezvousInfo)) GUILayout.Label("Spotkanie: " + run.RendezvousInfo);
            if (run != null && !string.IsNullOrEmpty(run.LandingVerdict))
            {
                Color oc = GUI.color;
                GUI.color = run.LandingVerdict.StartsWith("NA PASIE") ? Color.green : Color.red;
                GUILayout.Label("Lądowanie: " + run.LandingVerdict);
                GUI.color = oc;
            }
            if (run != null && !string.IsNullOrEmpty(run.StallInfo))
            {
                Color old = GUI.color;
                GUI.color = run.StallLevel == 2 ? Color.red : run.StallLevel == 1 ? Color.yellow : old;
                GUILayout.Label("Przeciągnięcie: " + run.StallInfo);
                GUI.color = old;
            }
            if (run != null && !string.IsNullOrEmpty(run.LastMessage)) GUILayout.Label(run.LastMessage);
            EndSection();
        }

    }
}
