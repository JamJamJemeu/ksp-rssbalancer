using System.Reflection;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.64: części „rozjeżdżają się” po wczytaniu statku jako Merge (i jako podzespół / subassembly).
    /// Przyczyna: moduł AttachedOnEditor z KSP-Recall (999_KSP-Recall) – jest na każdej części, bo jego łatka dotyczy części
    /// z TweakScale, a ZZZ_TweakScaleAll daje TweakScale wszystkim. Moduł zapisuje w crafcie położenie części w świecie edytora
    /// (originalPos/originalRotation, moduleVersion = 6) i w OnStart/pierwszym Update stawia część dokładnie tam z powrotem.
    /// Przy zwykłym Load to to samo miejsce, ale przy Merge statek ląduje w innym miejscu (pod kursorem, z obrotem
    /// statku-gospodarza), a każda część dostaje stare współrzędne z chwili zapisu craftu → części rozjeżdżają się.
    /// Recall przy Merge pomija tylko węzły, nie samo położenie. Poprawka: zaraz po wstawieniu konstrukcji do edytora
    /// (PartCreated z EditorLogic.SpawnConstruct – Merge i podzespół; to ta sama klatka, przed Start modułów) zerujemy
    /// moduleVersion modułu w każdej części tej konstrukcji. Dla Recall to „brak danych” – nic nie przywraca, a przy
    /// najbliższym zapisie (OnSave) sam zapamiętuje aktualne, poprawne położenie (moduleVersion znowu 6).
    /// Zwykłe Load, cofanie (Undo) i kopiowanie części działają jak dotąd.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class MergeFix : MonoBehaviour
    {
        private static FieldInfo version;
        private static bool searched;

        private void Start() { GameEvents.onEditorPartEvent.Add(OnPartEvent); }
        private void OnDestroy() { GameEvents.onEditorPartEvent.Remove(OnPartEvent); }

        private void OnPartEvent(ConstructionEventType type, Part p)
        {
            if (type != ConstructionEventType.PartCreated || p == null) return;
            int n = 0, parts = 0;
            foreach (Part q in p.GetComponentsInChildren<Part>(true))
            {
                parts++;
                foreach (PartModule pm in q.Modules)
                {
                    if (pm == null || pm.moduleName != "AttachedOnEditor") continue;
                    FieldInfo f = Version(pm);
                    if (f == null) return;
                    if ((int)f.GetValue(pm) != 0) { f.SetValue(pm, 0); n++; }
                }
            }
            if (n > 0) Debug.Log("[RSSBalancer] Merge: KSP-Recall AttachedOnEditor – stare położenia z craftu wyłączone w " + n + " z " + parts + " części wstawionej konstrukcji (" + p.partInfo.title + ")");
        }

        private static FieldInfo Version(PartModule pm)
        {
            if (searched) return version;
            searched = true;
            version = pm.GetType().GetField("moduleVersion", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (version == null || version.FieldType != typeof(int)) { version = null; Debug.LogWarning("[RSSBalancer] Merge: AttachedOnEditor bez pola moduleVersion – inna wersja KSP-Recall, poprawka nieaktywna"); }
            return version;
        }
    }
}
