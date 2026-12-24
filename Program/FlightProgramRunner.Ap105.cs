using System;
using System.Reflection;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.66: dostęp okna АП-105 (autopilot MiG-105) do programu lotu i autopilota samolotowego MechJeba.
    /// Okno samo steruje trybami (СТАБ/КУРС/ВЫС/СКОР/ВЕРТ) przez MechJebModuleAirplaneAutopilot, a przyciski
    /// ВЗЛЁТ/КРУГ/ЗАХОД uruchamiają zwykłe programy lotu z PluginData/Programs (krąg OK-GLI z profilem MiG-105).
    /// </summary>
    public partial class FlightProgramRunner
    {
        /// <summary>Program prowadzi samolot (krąg, start albo podejście) – okno nie rusza wtedy trybów.</summary>
        public bool AircraftProgramFlying { get { return patternOn || approachOn; } }
        public bool PatternOn { get { return patternOn; } }
        public bool ApproachOn { get { return approachOn; } }
        /// <summary>1.68 (klapy): na prostej do lądowania – podejście programu albo krąg po ostatnim zakręcie.</summary>
        public bool FinalApproach { get { return (approachOn && !landedDone) || (patternOn && patFinal); } }

        /// <summary>Autopilot samolotowy MechJeba na statku (null, gdy statek nie ma MechJeba).</summary>
        public static object AirplaneOf(Vessel v)
        {
            if (v == null) return null;
            foreach (Part p in v.parts)
                foreach (PartModule pm in p.Modules)
                    if (pm != null && pm.GetType().Name == "MechJebCore" && pm.isEnabled) return Module(pm, "MechJebModuleAirplaneAutopilot");
            return null;
        }

        /// <summary>Dodaje/usuwa użytkownika modułu MechJeba (moduł działa, dopóki ma choć jednego użytkownika).</summary>
        public static void UserCall(object module, object user, bool add)
        {
            object pool = module != null ? Users(module) : null;
            if (pool == null) return;
            MethodInfo m = pool.GetType().GetMethod(add ? "Add" : "Remove", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, new[] { typeof(object) }, null);
            if (m != null) m.Invoke(pool, new object[] { user });
        }

        /// <summary>Po „takeoff” okno przejmuje autopilota – program przestaje być jego użytkownikiem.</summary>
        public void ReleaseAirplaneUser()
        {
            object ap = AirplaneOf(vessel);
            if (ap != null) UserCall(ap, this, false);
        }

        /// <summary>Uruchamia program lotu z pliku (np. MiG105_start.cfg). Zwraca komunikat (pusty = OK).</summary>
        public string BeginFile(string file)
        {
            if (FlightPrograms.Programs.Count == 0) FlightPrograms.Reload();
            string f = (file ?? "").Trim();
            FlightPrograms.Program p = FlightPrograms.Programs.Find(x => string.Equals(x.file, f, StringComparison.OrdinalIgnoreCase));
            if (p == null) { FlightPrograms.Reload(); p = FlightPrograms.Programs.Find(x => string.Equals(x.file, f, StringComparison.OrdinalIgnoreCase)); }
            if (p == null) return "brak programu " + f;
            Begin(p);
            return Running == p ? "" : LastMessage;
        }

        public double RunwayHeading { get { return rwyHeading; } }
    }
}
