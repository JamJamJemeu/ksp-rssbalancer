using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Program lotu: wywołania MechJeba przez refleksję.</summary>
    public partial class FlightProgramRunner
    {

        // ------------------------------------------------------------------ MechJeb (refleksja)

        private object Core()
        {
            if (vessel == null) return null;
            foreach (Part p in vessel.parts)
                foreach (PartModule pm in p.Modules)
                    if (pm != null && pm.GetType().Name == "MechJebCore" && pm.isEnabled) return pm;
            return null;
        }

        internal static object Module(object core, string type)
        {
            MethodInfo m = core.GetType().GetMethod("GetComputerModule", new[] { typeof(string) });
            return m != null ? m.Invoke(core, new object[] { type }) : null;
        }

        internal static object Users(object module)
        {
            for (Type t = module.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField("Users", Flags | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(module);
                PropertyInfo p = t.GetProperty("Users", Flags | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(module, null);
            }
            return null;
        }

        private void PoolCall(object pool, string method)
        {
            MethodInfo m = pool.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, new[] { typeof(object) }, null);
            if (m != null) m.Invoke(pool, new object[] { this });
        }

        // Gdy wiadomo, gdzie kończy się rakieta („Ostatni stage rakiety” > 0), po wejściu na orbitę program sam oddziela
        // statek od ostatniego stopnia – jeden stage (np. Sojuz: stage 4 = oddzielenie od Bloku I). Dalej nic nie stage'uje.
        // Oddzielenie statku: najpierw wyłączyć silniki ostatniego stopnia i odczekać, dopiero potem stage.
        // Lot 26.11 10:42: przepustnica 0 i stage w tej samej klatce – Blok I odszedł z rozpędzonymi silnikami
        // (odłączony stopień ma własny stan sterowania) i wjechał w Sojuza (uszkodzony panel).
        private double sepPayloadUT = double.NaN;
        private void SeparatePayload()
        {
            if (aoLastStage <= 0 || vessel == null || vessel.currentStage != aoLastStage) return;
            vessel.ctrlState.mainThrottle = 0f; FlightInputHandler.state.mainThrottle = 0f;
            int off = 0;
            foreach (Part p in vessel.parts)
                foreach (PartModule pm in p.Modules)
                {
                    ModuleEngines e = pm as ModuleEngines;
                    if (e != null && e.EngineIgnited && p.inverseStage >= aoLastStage) { e.Shutdown(); off++; }
                }
            sepPayloadUT = Planetarium.GetUniversalTime() + Tun.D("ao.payloadSepDelay");
            FlightLogger.Event("Start na orbitę: wyłączone silniki rakiety (" + off + "), oddzielenie statku za " + Tun.D("ao.payloadSepDelay").ToString("F0", Inv) + " s");
        }

        private void SeparatePayloadTick()
        {
            if (double.IsNaN(sepPayloadUT) || vessel == null) return;
            vessel.ctrlState.mainThrottle = 0f; FlightInputHandler.state.mainThrottle = 0f;
            if (Planetarium.GetUniversalTime() < sepPayloadUT) return;
            sepPayloadUT = double.NaN;
            if (vessel.currentStage != aoLastStage) return;
            StageManager.ActivateNextStage();
            FlightLogger.Event("Start na orbitę: oddzielenie statku od rakiety (stage " + (aoLastStage - 1) + ")");
            ScreenMessages.PostScreenMessage("Statek oddzielony od rakiety", 5f, ScreenMessageStyle.UPPER_CENTER);
        }

        private string MechJebAscent(bool on)
        {
            object core = Core();
            if (core == null) return "MechJeb: brak na statku.";
            object settings = Module(core, "MechJebModuleAscentSettings");
            if (settings == null) return "MechJeb: brak modułu Ascent.";
            PropertyInfo ap = settings.GetType().GetProperty("AscentAutopilot", Flags);
            object autopilot = ap != null ? ap.GetValue(settings, null) : null;
            object pool = autopilot != null ? Users(autopilot) : null;
            if (pool == null) return "MechJeb: nie znaleziono autopilota wznoszenia.";
            PoolCall(pool, on ? "Add" : "Remove");
            return on ? "MechJeb: Ascent Guidance włączone." : "MechJeb: Ascent Guidance wyłączone.";
        }
    }
}
