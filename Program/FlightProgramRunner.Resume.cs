using System;
using System.IO;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>1.71.3: po wczytaniu zapisu „przed_zwolnieniem” program nosiciela wraca sam, od razu w stanie „gotowy do zwolnienia”
    /// (27.12 14:08: programy nie są w zapisie gry – po wczytaniu nic nie działało, a uruchomiony ręcznie program zaczynał rozpędzanie
    /// od nowa: nosiciel zwolnił do Mach 4,35 i rakieta poszła 12° w dół – bez szans na orbitę).
    /// Plik PluginData/wznowienie.cfg: statek (persistentId), czas gry (UT) i nazwa programu z chwili zapisu.</summary>
    public partial class FlightProgramRunner
    {
        private static string ResumePath { get { return Path.Combine(Paths.PluginData, "wznowienie.cfg"); } }
        private bool resumeChecked, resumeReady, resumeSkipSave;
        private double loadUT = double.NaN;

        private void WriteResume() { WriteResume("przed_zwolnieniem", 0); }

        /// <summary>Wpis wznowienia dla zapisu <paramref name="save"/>: po wczytaniu tego zapisu (ten sam statek, ten sam czas gry)
        /// program wraca w kroku <paramref name="step"/>. Jeden wpis na nazwę zapisu.</summary>
        private void WriteResume(string save, int step)
        {
            try
            {
                ConfigNode root = File.Exists(ResumePath) ? ConfigNode.Load(ResumePath) : null;
                ConfigNode keep = new ConfigNode();
                if (root != null) foreach (ConfigNode o in root.GetNodes("WZNOWIENIE")) if (o.GetValue("save") != save) keep.AddNode(o);
                ConfigNode n = new ConfigNode("WZNOWIENIE");
                n.AddValue("save", save);
                n.AddValue("vessel", vessel.persistentId.ToString());
                n.AddValue("ut", Planetarium.GetUniversalTime().ToString("R", Inv));
                n.AddValue("program", Running != null ? Running.name : "");
                n.AddValue("step", step.ToString(Inv));
                keep.AddNode(n); keep.Save(ResumePath);
            }
            catch (Exception e) { FlightLogger.Event("Wznowienie: zapis pliku nie wyszedł – " + e.Message); }
        }

        /// <summary>„save = nazwa” w kroku programu: zapis gry pod stałą nazwą (wczytanie: Alt+F9) + wpis wznowienia w tym kroku.
        /// Przy wznowieniu z tego zapisu krok wykonuje się znowu, ale bez ponownego zapisu.</summary>
        private void SaveAtStep(string name)
        {
            name = name.Trim();
            if (name.Length == 0) return;
            if (resumeSkipSave) { resumeSkipSave = false; FlightLogger.Event("Wznowienie: zapis „" + name + "” pominięty (wczytany przed chwilą)"); return; }
            try
            {
                GamePersistence.SaveGame(HighLogic.CurrentGame.Updated(GameScenes.FLIGHT), name, HighLogic.SaveFolder, SaveMode.OVERWRITE);
                WriteResume(name, Current);
                FlightLogger.Event("Zapis gry: " + name + " (wczytanie: Alt+F9 → " + name + "; program wróci sam w kroku „" + Running.steps[Current].name + "”)");
                ScreenMessages.PostScreenMessage("Zapis gry: " + name, 4f, ScreenMessageStyle.UPPER_LEFT);
            }
            catch (Exception e) { FlightLogger.Event("Zapis gry „" + name + "” nie wyszedł: " + e.Message); }
        }

        private void Update()
        {
            if (resumeChecked) return;
            // 1.77: czas gry z pierwszej klatki po wczytaniu – ciężki statek (N1) rozpakowuje się kilkanaście sekund,
            // a czas na orbicie leci dalej; porównanie z „teraz” (±10 s) nie trafiało (quicksave 28.12 20:11 – brak wznowienia)
            if (double.IsNaN(loadUT) && FlightGlobals.ready) loadUT = Planetarium.GetUniversalTime();
            Vessel v = FlightGlobals.ActiveVessel;
            if (!FlightGlobals.ready || v == null || v.packed || Time.timeSinceLevelLoad < 1f) return;
            resumeChecked = true;
            try { TryResume(v); } catch (Exception e) { FlightLogger.Event("Wznowienie: błąd – " + e.Message); }
        }

        private void TryResume(Vessel v)
        {
            if (!File.Exists(ResumePath) || Active) return;
            ConfigNode root = ConfigNode.Load(ResumePath);
            if (root == null) return;
            Debug.Log("[RSSBalancer] Wznowienie: sprawdzam " + root.GetNodes("WZNOWIENIE").Length + " wpis(y) – statek " + v.vesselName + " (" + v.persistentId + "), czas wczytania " + (double.IsNaN(loadUT) ? "?" : loadUT.ToString("F1", Inv)));
            ConfigNode n = null; string miss = null;
            foreach (ConfigNode o in root.GetNodes("WZNOWIENIE"))
            {
                uint pid; double ut;
                if (!uint.TryParse(o.GetValue("vessel"), out pid) || pid != v.persistentId) continue;
                double t0 = double.IsNaN(loadUT) ? Planetarium.GetUniversalTime() : loadUT;
                if (!double.TryParse(o.GetValue("ut"), System.Globalization.NumberStyles.Float, Inv, out ut)) continue;
                if (Math.Abs(t0 - ut) > 120) { miss = "wpis „" + o.GetValue("save") + "” dla tego statku, ale czas gry różni się o " + (t0 - ut).ToString("F1", Inv) + " s"; continue; }
                n = o; break;
            }
            if (n == null) { if (miss != null) Debug.Log("[RSSBalancer] Wznowienie: brak – " + miss); return; }
            string name = n.GetValue("program") ?? "", save = n.GetValue("save") ?? "";
            int step = (int)Num(n.GetValue("step"), 0);
            // 1.77: lista programów wczytuje się dopiero przy otwarciu zakładki Program – po wczytaniu zapisu była pusta
            // i wznowienie kończyło się samym 8-sekundowym napisem (quicksave 29.12 00:49). Teraz wczytanie tutaj.
            if (FlightPrograms.Programs.Count == 0) FlightPrograms.Reload();
            FlightPrograms.Program p = FlightPrograms.Programs.Find(x => string.Equals(x.name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (p == null) { FlightPrograms.Reload(); p = FlightPrograms.Programs.Find(x => string.Equals(x.name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)); }
            if (p == null) { Debug.Log("[RSSBalancer] Wznowienie: nie ma programu „" + name + "” (programów: " + FlightPrograms.Programs.Count + ")"); ScreenMessages.PostScreenMessage("Wznowienie: nie ma programu „" + name + "” – uruchom go sam", 8f, ScreenMessageStyle.UPPER_CENTER, Color.yellow); return; }
            resumeReady = save == "przed_zwolnieniem";
            Begin(p, true);
            if (!Active)
            {
                Debug.Log("[RSSBalancer] Wznowienie: program „" + p.name + "” nie wystartował – " + LastMessage);
                ScreenMessages.PostScreenMessage("Wznowienie nie wyszło: " + LastMessage, 10f, ScreenMessageStyle.UPPER_CENTER, Color.yellow);
                return;
            }
            if (step > 0 && step < p.steps.Count) { Current = step; resumeSkipSave = p.steps[step].node != null && p.steps[step].node.HasValue("save"); }   // 1.77: pomija tylko zapis wznawianego kroku, nie następnego
            FlightLogger.Event("Wznowienie po wczytaniu „" + save + "”: program „" + p.name + "”, krok „" + p.steps[Math.Min(step, p.steps.Count - 1)].name + "”" + (resumeReady ? " – od razu „gotowy do zwolnienia”" : ""));
            ScreenMessages.PostScreenMessage("Wznowiono program „" + p.name + "” (" + save + ")", 6f, ScreenMessageStyle.UPPER_CENTER);
            Debug.Log("[RSSBalancer] Wznowienie po wczytaniu „" + save + "”: program „" + p.name + "”, krok " + Current);
        }

        /// <summary>Wołane w rozpędzaniu zaraz po starcie wznoszenia: przy wznowieniu pomija rozpędzanie i podciąganie.</summary>
        private bool ConsumeResume(double nowUT, double gamNow)
        {
            if (!resumeReady) return false;
            resumeReady = false;
            relEnd = true; relEndUT = nowUT; relGamMax = gamNow; relReady = true; relReadyUT = nowUT;
            SkipDummyStage();
            string msg = "ZRZUT: wznowione po wczytaniu – gotowy do zwolnienia (" + (vessel.altitude / 1000).ToString("F1", Inv) + " km, Mach " + vessel.mach.ToString("F2", Inv) + ", tor " + gamNow.ToString("F0", Inv) + "°)";
            FlightLogger.Event(msg);
            ScreenMessages.PostScreenMessage(msg + (relNext.Length > 0 ? "\nSPACJA = zwolnienie (dalej samo)" : ""), 15f, ScreenMessageStyle.UPPER_CENTER);
            return true;
        }
    }
}
