using System;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>1.71.2: alarm „silniki zapalone, gaz > 0, ciąg 0” dla aktywnego statku. Lot 26.12 20:02: rakieta Spirali po zwolnieniu
    /// miała 4 zapalone RD-I i gaz 100 %, ale MiG był bez pilota (minimumCrew 1) – statek niesterowalny, KSP zerował gaz, ciąg 0 kN
    /// przez cały lot i nikt tego nie zauważył. Alarm po 3 s takiego stanu, z prawdopodobną przyczyną; powtarzany co 15 s.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class ThrustAlarm : MonoBehaviour
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private float badSince = -1f, nextMsg, nextCheck;

        private void FixedUpdate()
        {
            if (Time.realtimeSinceStartup < nextCheck) return;
            nextCheck = Time.realtimeSinceStartup + 0.25f;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !v.loaded || v.packed || TimeWarp.WarpMode == TimeWarp.Modes.HIGH && TimeWarp.CurrentRateIndex > 0) { badSince = -1f; return; }
            float cmd = FlightInputHandler.state != null ? FlightInputHandler.state.mainThrottle : 0f;
            int lit = 0; double thrust = 0; bool anyThrottle = false;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    ModuleEngines e = m as ModuleEngines;
                    if (e == null || !e.EngineIgnited || e.flameout) continue;
                    lit++; thrust += e.finalThrust;
                    if (e.currentThrottle > 0.01f) anyThrottle = true;
                }
            if (lit == 0 || cmd < 0.05f || thrust > 0.5) { badSince = -1f; return; }
            if (badSince < 0f) { badSince = Time.realtimeSinceStartup; return; }
            if (Time.realtimeSinceStartup - badSince < 3f || Time.realtimeSinceStartup < nextMsg) return;
            nextMsg = Time.realtimeSinceStartup + 15f;
            string why = !v.IsControllable ? "statek NIESTEROWALNY (brak pilota w kabinie / sondy albo zasilania) – KSP zeruje gaz"
                : !anyThrottle ? "silniki nie przyjmują gazu (przepustnica silników 0 %)"
                : "silniki pracują bez ciągu – brak paliwa, utleniacza albo powietrza?";
            string msg = "ALARM: " + lit + " silnik(ów) zapalonych, gaz " + (cmd * 100).ToString("0", Inv) + " %, ciąg 0 kN – " + why;
            ScreenMessages.PostScreenMessage(msg, 10f, ScreenMessageStyle.UPPER_CENTER, Color.red);
            FlightLogger.Event(msg);
        }
    }
}
