using System;
using System.Collections.Generic;

namespace RSSBalancer
{
    /// <summary>
    /// Okno F8: wspólne kroki „Oblicz i zastosuj” dla wzorców rakiet (Energia, Proton, rakiety z PluginData/Rockets).
    /// Każdy wzorzec liczy swoje mnożniki sam (Templates/*), a tu jest to, co po obliczeniu robią wszystkie tak samo.
    /// </summary>
    public partial class EngineBalancer
    {
        /// <summary>Masa statku bez klamer startowych [t] – z ciągu i TWR liczonych tak samo jak w całym modzie.</summary>
        private double ShipMassNoClamps()
        {
            CelestialBody body = LaunchBody();
            double twr = CurrentTwr();
            if (body == null || twr <= 0) return TotalMass();
            int launch = int.MinValue;
            foreach (EngineGroup g in groups) launch = Math.Max(launch, g.ignition);
            double thrust = 0;
            foreach (EngineGroup g in groups) if (g.ignition == launch) thrust += g.thrustAsl;
            return thrust / (twr * body.gravParameter / (body.Radius * body.Radius));
        }

        /// <summary>Przyspieszenie grawitacyjne na powierzchni ciała startowego [m/s²] (9,80665 poza edytorem/lotem).</summary>
        private double LaunchG()
        {
            CelestialBody body = LaunchBody();
            return body != null ? body.gravParameter / (body.Radius * body.Radius) : EngineGroups.G0;
        }

        /// <summary>
        /// Ogranicznik ciągu silników stopni na 100 % – prawdziwe silniki pracują na pełnym ciągu, a mod liczy mnożnik ciągu
        /// od obecnego przepływu (TKS 27.11: wszystkie silniki miały 50 % – wyszłoby ×5,7 i limit suwaka). Zwraca liczbę zmienionych.
        /// </summary>
        private int ThrustTo100(IEnumerable<EngineGroup> stages)
        {
            int limited = 0;
            foreach (EngineGroup g in stages)
                if (g != null)
                    foreach (Part p in g.parts)
                        foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                            if (e.thrustPercentage < 99.9f) { e.thrustPercentage = 100f; limited++; }
            if (limited > 0) Refresh();
            return limited;
        }

        private static string LimitedNote(int limited)
        {
            return limited > 0 ? "Ogranicznik ciągu " + limited + " silników stopni był poniżej 100 % – ustawiony na 100 %.\n" : "";
        }

        private static List<EngineGroup> StageGroups(RocketTemplates.Found[] found)
        {
            List<EngineGroup> st = new List<EngineGroup>();
            foreach (RocketTemplates.Found f in found) if (f != null && f.g != null) st.Add(f.g);
            return st;
        }

        /// <summary>
        /// Zastosowanie wyniku wzorca: mnożniki masy obejmują całą część (też masę z TweakScale itp.), potem ApplyGroups,
        /// przeliczenie mas części i zatankowanie zbiorników stopni do pełna.
        /// </summary>
        private void ApplyWholePart(List<EngineGroup> stages)
        {
            stages.RemoveAll(g => g == null);
            foreach (EngineGroup g in stages)
            {
                foreach (ModuleTankBalancer tb in g.tanks) if (tb != null) tb.scaleWholePart = true;
                foreach (Part p in g.parts)
                    foreach (ModuleEngineBalancer eb in p.FindModulesImplementing<ModuleEngineBalancer>()) eb.scaleWholePart = true;
            }
            ApplyGroups(false);
            foreach (EngineGroup g in stages)
            {
                foreach (ModuleTankBalancer tb in g.tanks) if (tb != null && tb.part != null) tb.part.UpdateMass();
                foreach (Part p in g.parts) if (p != null) p.UpdateMass();
                EngineGroups.FillTanks(g);
            }
            ModuleEngineBalancer.NotifyEditor();
            Refresh();
        }
    }
}
