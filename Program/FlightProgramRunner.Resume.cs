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
        private bool resumeChecked, resumeReady;

        private void WriteResume()
        {
            try
            {
                ConfigNode n = new ConfigNode("WZNOWIENIE");
                n.AddValue("save", "przed_zwolnieniem");
                n.AddValue("vessel", vessel.persistentId.ToString());
                n.AddValue("ut", Planetarium.GetUniversalTime().ToString("R", Inv));
                n.AddValue("program", Running != null ? Running.name : "");
                n.AddValue("step", Current.ToString(Inv));
                ConfigNode root = new ConfigNode(); root.AddNode(n); root.Save(ResumePath);
            }
            catch (Exception e) { FlightLogger.Event("Wznowienie: zapis pliku nie wyszedł – " + e.Message); }
        }

        private void Update()
        {
            if (resumeChecked) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (!FlightGlobals.ready || v == null || v.packed || Time.timeSinceLevelLoad < 1f) return;
            resumeChecked = true;
            try { TryResume(v); } catch (Exception e) { FlightLogger.Event("Wznowienie: błąd – " + e.Message); }
        }

        private void TryResume(Vessel v)
        {
            if (!File.Exists(ResumePath) || Active) return;
            ConfigNode root = ConfigNode.Load(ResumePath);
            ConfigNode n = root != null ? root.GetNode("WZNOWIENIE") : null;
            if (n == null) return;
            uint pid; double ut;
            if (!uint.TryParse(n.GetValue("vessel"), out pid) || pid != v.persistentId) return;
            if (!double.TryParse(n.GetValue("ut"), System.Globalization.NumberStyles.Float, Inv, out ut) || Math.Abs(Planetarium.GetUniversalTime() - ut) > 10) return;
            string name = n.GetValue("program") ?? "";
            FlightPrograms.Program p = FlightPrograms.Programs.Find(x => string.Equals(x.name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (p == null) { ScreenMessages.PostScreenMessage("Wznowienie: nie ma programu „" + name + "” – uruchom go sam", 8f, ScreenMessageStyle.UPPER_CENTER, Color.yellow); return; }
            resumeReady = true;
            Begin(p);
            FlightLogger.Event("Wznowienie po wczytaniu „przed_zwolnieniem”: program „" + p.name + "” – od razu „gotowy do zwolnienia”");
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
