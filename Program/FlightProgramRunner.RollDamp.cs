using System;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>1.78.3: wygaszanie obrotu wokół osi podłużnej przy lądowaniu MechJebem.
    /// Autopilot lądowania MechJeba ustawia tylko kierunek osi (roll „wolny”) i resztkowego obrotu nie wygasza – lot LK 29.12:
    /// ~2°/s przez całe zejście (szarpnięcie po warpie, odrzut Bloku D), MechJeb przez to nie przyspieszał czasu, nogi lądują
    /// przypadkowo względem stoku. Program dokłada tylko ster przechylenia przeciwny do obrotu (pochylenie i kurs zostają MechJebowi;
    /// nasz OnFlyByWire jest dopisany po MechJebie, więc nadpisuje jego zerowy roll).
    /// Znak sterowania nie jest pewny bez gry (osie Unity / KSP) – samosprawdzenie: jeśli przy sterowaniu obrót w ciągu 1,5 s
    /// rośnie, znak się odwraca (wpis w dzienniku). Strefa martwa 0,1°/s, ster do pełnego wychylenia (wzmocnienie 20 na rad/s).
    /// Lot LK 29.12 04:24: po odrzucie Bloku D RD-858 z silniczkami sterującymi (wychylenie przy stałym sterze pochylenia
    /// MechJeba −0,2…−0,5) dawał stały moment wokół osi: obrót rósł ~0,5–1°/s co sekundę, do ponad 200°/s przy 34 km.</summary>
    public partial class FlightProgramRunner
    {
        Vessel rdVessel;
        float rdSign = 1f;
        bool rdOn, rdChecked;
        double rdWinUT = double.NaN, rdWinW0;
        public string RollDampInfo = "";

        bool RollDampWanted
        {
            get
            {
                if (vessel == null || vessel != FlightGlobals.ActiveVessel || vessel.Landed || vessel.Splashed) return false;
                if (LandingActive && blk.st == 1) return true;
                return AbortPhase == AbortPh.Coast || AbortPhase == AbortPh.Circ;
            }
        }

        void RollDampTick()
        {
            Vessel av = FlightGlobals.ActiveVessel;
            if (rdVessel != null && rdVessel != av) { rdVessel.OnFlyByWire -= RollDampFbw; rdVessel = null; }
            bool want = RollDampWanted;
            if (want && rdVessel == null && av != null) { rdVessel = av; av.OnFlyByWire += RollDampFbw; }
            if (!want) { rdOn = false; rdWinUT = double.NaN; return; }
            double w = Math.Abs(vessel.angularVelocity.y), now = Planetarium.GetUniversalTime();
            if (TimeWarp.CurrentRateIndex > 0 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH) { rdWinUT = double.NaN; return; }
            if (!rdOn || w < 0.003) { rdWinUT = double.NaN; return; }
            if (double.IsNaN(rdWinUT)) { rdWinUT = now; rdWinW0 = w; return; }
            if (now - rdWinUT < 1.5) return;
            if (w > rdWinW0 * (rdChecked ? 1.3 : 1.1) && rdWinW0 > 0.003)
            {
                rdSign = -rdSign;
                FlightLogger.Event("Wygaszanie obrotu: obrót rośnie (" + (rdWinW0 * 57.3).ToString("F2", Inv) + " → " + (w * 57.3).ToString("F2", Inv) + "°/s) – odwracam znak sterowania");
            }
            else if (!rdChecked && w < rdWinW0 * 0.9)
            {
                rdChecked = true;
                FlightLogger.Event("Wygaszanie obrotu działa: " + (rdWinW0 * 57.3).ToString("F2", Inv) + " → " + (w * 57.3).ToString("F2", Inv) + "°/s (znak " + rdSign.ToString("F0", Inv) + ")");
            }
            rdWinUT = now; rdWinW0 = w;
        }

        void RollDampFbw(FlightCtrlState s)
        {
            if (!RollDampWanted) { rdOn = false; return; }
            float wy = vessel.angularVelocity.y;                 // rad/s wokół osi podłużnej (oś Y części sterującej)
            if (Math.Abs(wy) < 0.0017f) { rdOn = false; RollDampInfo = ""; return; }   // < 0,1°/s – nic
            float cmd = Mathf.Clamp(-rdSign * wy * 20f, -1f, 1f);   // ~3°/s → pełne wychylenie
            s.roll = Mathf.Clamp(s.roll + cmd, -1f, 1f);
            rdOn = true;
            RollDampInfo = "wygaszanie obrotu " + (wy * 57.3f).ToString("F1", Inv) + "°/s";
        }

        void RollDampRelease() { if (rdVessel != null) { rdVessel.OnFlyByWire -= RollDampFbw; rdVessel = null; } }
    }
}
