using System;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Okno F8: zakładka Ustawienia – wszystkie włączniki ekranów i okien, efekty w locie, dziennik i narzędzia
    /// w jednym miejscu (wcześniej były rozrzucone po zakładkach Statek, Rakiety/Sojuz i Program).
    /// </summary>
    public partial class EngineBalancer
    {
        private string layoutStatus = "";

        private void DrawSettingsTab()
        {
            PadFloodlights.DrawControls();   // 1.76
            GUILayout.Space(6f);
            bool save = false;

            // ---------------------------------------------------------------- ekrany w locie
            BeginSection("Ekrany i pulpity w locie");
            bool tm = Check(BalancerSettings.Telemetry, "Ekran telemetrii (parametry, stopnie, wykres trajektorii, porównanie z poprzednim lotem)");
            if (tm != BalancerSettings.Telemetry) { BalancerSettings.Telemetry = tm; save = true; }
            if (BalancerSettings.Telemetry)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(20f);
                GUILayout.Label("Skala telemetrii: ×" + BalancerSettings.TelemetryScale.ToString("F2"), GUILayout.Width(150f));
                float ts = Mathf.Round(GUILayout.HorizontalSlider(BalancerSettings.TelemetryScale, 0.5f, 1.6f) * 20f) / 20f;
                if (Math.Abs(ts - BalancerSettings.TelemetryScale) > 0.001f) { BalancerSettings.TelemetryScale = ts; save = true; }
                if (GUILayout.Button("1:1", GUILayout.Width(40f))) { BalancerSettings.TelemetryScale = 1f; save = true; }
                GUILayout.EndHorizontal();
            }
            bool cdw = Check(CountdownWindow.Show, "Pulpit odliczania – na co program czeka i ile zostało (start, impuls, wejście w atmosferę)");
            if (cdw != CountdownWindow.Show) CountdownWindow.Show = cdw;
            bool abw = Check(AbortWindow.ManualShow, "Pulpit przerwania lądowania «ПРЕРЫВАНИЕ ПОСАДКИ» – grzybek pod osłoną (sam się pokazuje < 10 km nad ciałem bez atmosfery przy opadaniu)");
            if (abw != AbortWindow.ManualShow) AbortWindow.ManualShow = abw;
            bool dks = Check(DockingScreen.Show, "Pulpit zbliżenia «КУРС» – kamera portu z celownikiem ВСК, Д / Д', kąty (sam się pokazuje przy celu < 20 km)");
            if (dks != DockingScreen.Show) DockingScreen.Show = dks;
            bool tmp = Check(TrackMap.Show, "Mapa ЦУП – trasa celu, okno startowe, łuk wynoszenia, НИП-y, dzień/noc; przycisk „УСКОР. К ОКНУ” = sam warp do okna");
            if (tmp != TrackMap.Show) TrackMap.Show = tmp;
            bool pum = Check(ArmPanel.Show, "Pulpit manipulatora ПУМ – przeguby, położenia, chwytak i jego kamera (gdy statek ma ramię)");
            if (pum != ArmPanel.Show) ArmPanel.Show = pum;
            bool crt = Check(BuranCrt.Show, "Wyświetlacz Burana (CRT) – ekrany wejścia, podejścia i lądowania jak w kabinie");
            if (crt != BuranCrt.Show) BuranCrt.Show = crt;
            bool pa3 = Check(Pa3Plotter.Show, "Planszet ПА-3 – mapa: pas, krąg, ścieżka 19° i ślad lotu");
            if (pa3 != Pa3Plotter.Show) Pa3Plotter.Show = pa3;
            bool ap5 = Check(Ap105Panel.Show, "Autopilot АП-105 (MiG-105) – tryby СТАБ/КУРС/ВЫС/СКОР/ВЕРТ, zadajniki, przyrządy, programy ВЗЛЁТ/КРУГ/ЗАХОД (sam się pokazuje dla MiG-105)");
            if (ap5 != Ap105Panel.Show) Ap105Panel.Show = ap5;
            bool us = Check(AirspeedIndicator.Show, "Prędkościomierz УС – prędkość przyrządowa w km/h albo węzłach");
            if (us != AirspeedIndicator.Show) AirspeedIndicator.Show = us;
            bool tl = Check(BalancerSettings.Timeline, "Oś czasu lotu w porównaniu z oryginałem (Sojuz, Energia)");
            if (tl != BalancerSettings.Timeline) { BalancerSettings.Timeline = tl; save = true; }
            bool hud = Check(FlightProgramRunner.BigHud, "Duży licznik na górze ekranu (odległość, zasięg, manewr)");
            if (hud != FlightProgramRunner.BigHud) FlightProgramRunner.BigHud = hud;

            GUILayout.Space(4f);
            bool ru = Check(BalancerSettings.TelemetryRussian, "Opisy na pulpitach po rosyjsku (jak w ЦУП)");
            if (ru != BalancerSettings.TelemetryRussian) { BalancerSettings.TelemetryRussian = ru; save = true; }
            bool f2 = Check(BalancerSettings.TelemetryOnF2, "Pulpity zostają po F2 (ukryty interfejs gry)");
            if (f2 != BalancerSettings.TelemetryOnF2) { BalancerSettings.TelemetryOnF2 = f2; save = true; }

            GUILayout.BeginHorizontal();
            GUI.enabled = HighLogic.LoadedSceneIsFlight;
            if (GUILayout.Button("Ułóż okna na ekranie", GUILayout.Width(180f)))
            {
                int n = WindowLayout.Arrange();
                layoutStatus = n > 0 ? "Ułożono okien: " + n + " (od prawej krawędzi, bez nachodzenia)." : "Żadne okno moda nie jest teraz na ekranie.";
            }
            GUI.enabled = true;
            GUILayout.Label(HighLogic.LoadedSceneIsFlight ? layoutStatus : "działa w locie");
            GUILayout.EndHorizontal();
            EndSection();

            // ---------------------------------------------------------------- efekty w locie
            BeginSection("Efekty w locie (gdy mod rozpozna układ Sojuza)");
            bool kc = Check(BalancerSettings.KorolevCross, "Krzyż Korolewa – bloki odchylają się ogonem i odpadają na boki");
            if (kc != BalancerSettings.KorolevCross) { BalancerSettings.KorolevCross = kc; save = true; }
            if (BalancerSettings.KorolevCross)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(20f);
                GUILayout.Label("Siła: " + BalancerSettings.KorolevStrength.ToString("F1"), GUILayout.Width(70f));
                float ks = Mathf.Round(GUILayout.HorizontalSlider(BalancerSettings.KorolevStrength, 0f, 3f) * 10f) / 10f;
                if (!Mathf.Approximately(ks, BalancerSettings.KorolevStrength)) { BalancerSettings.KorolevStrength = ks; save = true; }
                GUILayout.EndHorizontal();
            }
            bool sm = GUILayout.Toggle(BalancerSettings.Smoke, " Dym przy starcie i smuga w atmosferze (Energia, N1, R-7, Proton)");
            if (sm != BalancerSettings.Smoke) { BalancerSettings.Smoke = sm; save = true; }
            GUILayout.BeginHorizontal();
            bool hs = GUILayout.Toggle(BalancerSettings.HotStaging, " Gorące rozdzielenie – zapłon III stopnia", GUILayout.Width(280f));
            if (hs != BalancerSettings.HotStaging) { BalancerSettings.HotStaging = hs; save = true; }
            sLead = GUILayout.TextField(sLead ?? "", 4, GUILayout.Width(40f));
            GUILayout.Label("s przed końcem");
            GUILayout.EndHorizontal();
            double lead;
            if (TryNum(sLead, out lead) && lead > 0 && lead <= 10 && !Mathf.Approximately((float)lead, BalancerSettings.HotStagingLead))
            {
                BalancerSettings.HotStagingLead = (float)lead;
                save = true;
            }
            bool ac = Check(BalancerSettings.AutoCoreSeparation, "Sam odrzuć rdzeń po jego wypaleniu (wyłącz, jeśli staging robi MechJeb)");
            if (ac != BalancerSettings.AutoCoreSeparation) { BalancerSettings.AutoCoreSeparation = ac; save = true; }
            EndSection();

            // ---------------------------------------------------------------- dziennik i narzędzia
            BeginSection("Dziennik i narzędzia");
            bool fl = Check(BalancerSettings.FlightLog, "Dziennik lotu (CSV co sekundę: wysokość, prędkości, apocentrum, pochylenie, ciśnienie dynamiczne, temperatury, zdarzenia)");
            if (fl != BalancerSettings.FlightLog) { BalancerSettings.FlightLog = fl; save = true; }
            if (BalancerSettings.FlightLog)
                GUILayout.Label(string.IsNullOrEmpty(FlightLogger.CurrentFile)
                    ? "   Dziennik zacznie się przy starcie. Pliki: GameData/RSSBalancer/PluginData/Logs/"
                    : "   Ostatni dziennik: " + FlightLogger.CurrentFile);
            VesselCleaner.Show = Check(VesselCleaner.Show, "Sprzątanie statków – wyszukiwanie, zaznaczanie wielu i usuwanie (odłamki, asteroidy…)");
            GUI.enabled = HighLogic.LoadedSceneIsFlight;
            if (GUILayout.Button("Pomiar terenu Bajkonuru (zapis do Logs)", GUILayout.Width(300f)))
            {
                try { status = TerrainSurvey.Run(); } catch (Exception e) { status = "Pomiar: błąd " + e.Message; Debug.LogException(e); }
            }
            GUI.enabled = true;
            EndSection();

            // ---------------------------------------------------------------- to okno
            BeginSection("To okno (F8)");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Skala ×" + BalancerSettings.WindowScale.ToString("F2", CultureInfo.InvariantCulture), GUILayout.Width(90f));
            if (GUILayout.Button("−", GUILayout.Width(26f))) { BalancerSettings.WindowScale = Mathf.Max(0.6f, BalancerSettings.WindowScale - 0.1f); save = true; }
            if (GUILayout.Button("+", GUILayout.Width(26f))) { BalancerSettings.WindowScale = Mathf.Min(1.6f, BalancerSettings.WindowScale + 0.1f); save = true; }
            if (GUILayout.Button("1:1", GUILayout.Width(36f))) { BalancerSettings.WindowScale = 1f; save = true; }
            GUILayout.Label("  (albo przeciągnij ◢ w prawym dolnym rogu)");
            GUILayout.EndHorizontal();
            EndSection();

            if (save) BalancerSettings.Save();
        }
    }
}
