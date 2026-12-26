using UnityEngine;

namespace RSSBalancer
{
    /// <summary>1.71: pasek zwiniętych okien moda (autopilot, planszet, telemetria, mapa…) u góry ekranu. Okno zwija przycisk „_”
    /// w jego prawym górnym rogu; kliknięcie na pasku przywraca okno w tym samym miejscu. Stan zapisany w pliku okna (min).
    /// Znika razem z interfejsem po F2.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class WindowTray : MonoBehaviour
    {
        private const int WindowId = 0x52534254;   // „RSBT”
        private GUIStyle btn, bar;
        private Rect rect = new Rect(240, 0, 10, 24);

        private void OnGUI()
        {
            if (Hud.Hidden || !HighLogic.LoadedSceneIsFlight) return;
            int n = 0;
            foreach (WindowPrefs w in WindowPrefs.All) if (w.Minimized && w.Open) n++;
            if (n == 0) return;
            if (btn == null)
            {
                btn = new GUIStyle(GUI.skin.button) { fontSize = 11, fontStyle = FontStyle.Bold, padding = new RectOffset(6, 6, 2, 3), wordWrap = false };
                bar = new GUIStyle(GUI.skin.box) { padding = new RectOffset(3, 3, 2, 2) };
            }
            float x = 4, h = 20;
            float total = 4;
            foreach (WindowPrefs w in WindowPrefs.All)
                if (w.Minimized && w.Open) total += btn.CalcSize(new GUIContent("▣ " + w.Title)).x + 4;
            rect.width = total + 4; rect.height = h + 6;
            rect.x = Mathf.Clamp(rect.x, 0, Mathf.Max(0, Screen.width - rect.width));
            GUI.Box(rect, "", bar);
            foreach (WindowPrefs w in WindowPrefs.All)
            {
                if (!w.Minimized || !w.Open) continue;
                GUIContent c = new GUIContent("▣ " + w.Title, "Przywróć okno");
                float bw = btn.CalcSize(c).x;
                if (GUI.Button(new Rect(rect.x + x, rect.y + 3, bw, h), c, btn)) w.Minimized = false;
                x += bw + 4;
            }
        }
    }
}
