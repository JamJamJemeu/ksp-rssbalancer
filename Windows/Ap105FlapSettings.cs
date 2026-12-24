using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.68.2: nastawy AUTO klap w okienku obok АП-105 (przycisk НАСТР.). Zmiana działa od razu (obiekt FlapsCfg profilu),
    /// ЗАПИСАТЬ wpisuje liczby do pliku profilu (Vehicles/*.cfg, węzeł FLAPS) – komentarze w pliku zostają.
    /// </summary>
    public partial class Ap105Panel
    {
        private const float SW = 330f;
        private Rect setRect;
        private bool setPlaced;
        private static readonly CultureInfo SInv = CultureInfo.InvariantCulture;

        private class Row
        {
            public string ru, pl, key, fmt; public double step, min, max; public int lim = -1;
            public Func<FlapsCfg, double> get; public Action<FlapsCfg, double> set;
        }

        private static readonly List<Row> Rows = new List<Row>
        {
            new Row { ru = "ВЗЛЁТ, УГОЛ °", pl = "START, KĄT °", key = "takeoff", step = 5, min = 0, max = 45, fmt = "0", get = c => c.takeoff, set = (c, v) => c.takeoff = v },
            new Row { ru = "УБОРКА ПОСЛЕ ВЗЛЁТА, КМ/Ч", pl = "CHOWANIE PO STARCIE, KM/H", key = "retractSpeed", step = 10, min = 100, max = 800, fmt = "0", get = c => c.retractSpeed, set = (c, v) => c.retractSpeed = v },
            new Row { ru = "УБОРКА, ВЫСОТА М", pl = "CHOWANIE, WYSOKOŚĆ M", key = "retractHeight", step = 10, min = 0, max = 2000, fmt = "0", get = c => c.retractHeight, set = (c, v) => c.retractHeight = v },
            new Row { ru = "ЗАХОД 1, УГОЛ °", pl = "PODEJŚCIE 1, KĄT °", key = "approach1", step = 5, min = 0, max = 45, fmt = "0", get = c => c.app1, set = (c, v) => c.app1 = v },
            new Row { ru = "ЗАХОД 1, НИЖЕ КМ/Ч", pl = "PODEJŚCIE 1, PONIŻEJ KM/H", key = "approach1Speed", step = 10, min = 100, max = 800, fmt = "0", get = c => c.app1Speed, set = (c, v) => c.app1Speed = v },
            new Row { ru = "ЗАХОД 2, УГОЛ °", pl = "PODEJŚCIE 2, KĄT °", key = "approach2", step = 5, min = 0, max = 45, fmt = "0", get = c => c.app2, set = (c, v) => c.app2 = v },
            new Row { ru = "ЗАХОД 2, НИЖЕ КМ/Ч", pl = "PODEJŚCIE 2, PONIŻEJ KM/H", key = "approach2Speed", step = 10, min = 100, max = 800, fmt = "0", get = c => c.app2Speed, set = (c, v) => c.app2Speed = v },
            new Row { ru = "ГИСТЕРЕЗИС, КМ/Ч", pl = "HISTEREZA, KM/H", key = "hysteresis", step = 5, min = 0, max = 100, fmt = "0", get = c => c.hyst, set = (c, v) => c.hyst = v },
            new Row { ru = "СКОРОСТЬ ЗАКРЫЛКОВ °/С", pl = "PRĘDKOŚĆ KLAP °/S", key = "rate", step = 0.5, min = 0.5, max = 20, fmt = "0.0", get = c => c.rate, set = (c, v) => c.rate = v },
            new Row { ru = "МАССА ОТСЧЁТА, Т", pl = "MASA ODNIESIENIA, T", key = "refMass", step = 1, min = 1, max = 1000, fmt = "0", get = c => c.refMass, set = (c, v) => c.refMass = v },
            new Row { ru = "ЗАЩИТА 1, ВЫШЕ КМ/Ч", pl = "ZABEZPIECZENIE 1, POWYŻEJ KM/H", lim = 0, step = 10, min = 100, max = 1000, fmt = "0" },
            new Row { ru = "ЗАЩИТА 2, ВЫШЕ КМ/Ч", pl = "ZABEZPIECZENIE 2, POWYŻEJ KM/H", lim = 1, step = 10, min = 100, max = 1000, fmt = "0" },
        };

        private void FlapSettingsGUI()
        {
            FlapsControl fc = FlapsControl.Instance;
            if (!flapSetOpen || fc == null || !fc.HasFlaps) return;
            float h = 70 + Rows.Count * 26 + 56;
            if (!setPlaced) { setRect = new Rect(P.Rect.x + W + 6, P.Rect.y + 300, SW, h); setPlaced = true; }
            setRect.width = SW; setRect.height = h;
            setRect = GUI.Window(WindowId + 7, setRect, FlapSettingsWindow, "", GUIStyle.none);
        }

        private void FlapSettingsWindow(int id)
        {
            FlapsControl fc = FlapsControl.Instance;
            if (fc == null) return;
            FlapsCfg c = fc.Cfg;
            VehicleProfile vp = fc.Profile;
            Ap28Skin.Fill(new Rect(0, 0, SW, setRect.height), new Color(0.11f, 0.115f, 0.12f, 0.97f));
            Ap28Skin.Fill(new Rect(0, 0, SW, 2), new Color(0.5f, 0.5f, 0.5f, 1f));
            GUI.Label(new Rect(12, 8, SW - 40, 20), L("НАСТРОЙКИ ЗАКРЫЛКОВ (АВТО)", "NASTAWY KLAP (AUTO)"), Ap28Skin.Text(13, Ap28Skin.BtnText, TextAnchor.MiddleLeft));
            if (Ap28Skin.Rock(new Rect(SW - 30, 8, 20, 20), "×", false)) flapSetOpen = false;
            string pf = vp != null && vp.file.Length > 0 ? vp.name + "  (" + vp.file + ")" : L("НЕТ ФАЙЛА ПРОФИЛЯ", "BRAK PLIKU PROFILU");
            GUI.Label(new Rect(12, 30, SW - 24, 18), pf, Ap28Skin.Text(11, Amber, TextAnchor.MiddleLeft));
            if (c == null)
            {
                GUI.Label(new Rect(12, 54, SW - 24, 40), L("В ПРОФИЛЕ НЕТ РАЗДЕЛА FLAPS", "PROFIL NIE MA SEKCJI FLAPS – AUTO NIEDOSTĘPNE"), Ap28Skin.Text(11, Ap28Skin.BtnText, TextAnchor.UpperLeft));
                GUI.DragWindow(new Rect(0, 0, SW, 30));
                return;
            }
            float y = 56;
            foreach (Row r in Rows)
            {
                double v; string lab = lang == "ru" ? r.ru : r.pl;
                if (r.lim >= 0)
                {
                    if (r.lim >= c.limits.Count) continue;
                    double[] l = c.limits[r.lim];
                    v = l[1]; lab += " (" + l[0].ToString("0", SInv) + "→" + l[2].ToString("0", SInv) + "°)";
                }
                else v = r.get(c);
                GUI.Label(new Rect(12, y, 200, 22), lab, Ap28Skin.Text(10, Ap28Skin.BtnText, TextAnchor.MiddleLeft));
                GUI.Label(new Rect(208, y, 60, 22), v.ToString(r.fmt, SInv), Ap28Skin.Text(13, Amber, TextAnchor.MiddleRight, true));
                int st = 0;
                if (Ap28Skin.Rock(new Rect(274, y, 20, 22), "◄", false)) st = -1;
                if (Ap28Skin.Rock(new Rect(296, y, 20, 22), "►", false)) st = 1;
                if (st != 0)
                {
                    double nv = Math.Max(r.min, Math.Min(r.max, Math.Round((v + st * r.step) / r.step) * r.step));
                    if (r.lim >= 0) c.limits[r.lim][1] = nv; else r.set(c, nv);
                    setDirty = true;
                }
                y += 26;
            }
            y += 8;
            string info = setDirty ? L("ИЗМЕНЕНО – ДЕЙСТВУЕТ СРАЗУ, НЕ ЗАПИСАНО", "ZMIENIONE – DZIAŁA OD RAZU, NIEZAPISANE") : L("КАК В ФАЙЛЕ", "JAK W PLIKU");
            GUI.Label(new Rect(12, y, 220, 30), info, Ap28Skin.Text(10, setDirty ? Amber : Ap28Skin.BtnText, TextAnchor.MiddleLeft));
            bool canSave = vp != null && vp.file.Length > 0;
            GUI.Label(new Rect(232, y - 6, 80, 12), L("ЗАПИСАТЬ", "ZAPISZ"), Ap28Skin.Text(9, Ap28Skin.BtnText, TextAnchor.MiddleCenter));
            if (PanelArt.RoundButton(new Vector2(272, y + 18), 22, false, canSave && setDirty))
            {
                string err = SaveFlaps(vp, c);
                Say(err.Length == 0 ? L("ЗАКРЫЛКИ: ЗАПИСАНО В ", "KLAPY: ZAPISANO DO ") + vp.file : err);
                if (err.Length == 0) { setDirty = false; FlightLogger.Event("АП-105: nastawy klap zapisane do " + vp.file); }
            }
            GUI.DragWindow(new Rect(0, 0, SW, 30));
        }

        private bool setDirty;

        /// <summary>Wpisuje liczby do węzła FLAPS pliku profilu, linia po linii (komentarze po „//” zostają).</summary>
        private static string SaveFlaps(VehicleProfile vp, FlapsCfg c)
        {
            try
            {
                string path = Path.Combine(VehicleProfile.Folder, vp.file);
                if (!File.Exists(path)) return "BRAK PLIKU " + vp.file;
                string[] lines = File.ReadAllLines(path);
                int start = -1, depth = 0, end = -1;
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (start < 0) { if (Regex.IsMatch(t, @"^FLAPS\b") ) { start = i; } continue; }
                    if (t.StartsWith("{")) depth++;
                    if (t.StartsWith("}")) { depth--; if (depth == 0) { end = i; break; } }
                }
                if (start < 0 || end < 0) return "PLIK BEZ SEKCJI FLAPS";
                var vals = new Dictionary<string, string>();
                foreach (Row r in Rows) if (r.lim < 0) vals[r.key] = r.get(c).ToString("0.###", SInv);
                var list = new List<string>(lines);
                int limIdx = 0;
                for (int i = start + 1; i < end; i++)
                {
                    Match m = Regex.Match(list[i], @"^(\s*)([A-Za-z0-9_.]+)(\s*=\s*)([^/]*?)(\s*//.*)?$");
                    if (!m.Success) continue;
                    string key = m.Groups[2].Value, nv = null;
                    if (key == "limit")
                    {
                        if (limIdx < c.limits.Count)
                        {
                            double[] l = c.limits[limIdx];
                            nv = l[0].ToString("0.###", SInv) + " " + l[1].ToString("0.###", SInv) + " " + l[2].ToString("0.###", SInv);
                        }
                        limIdx++;
                    }
                    else if (vals.ContainsKey(key)) { nv = vals[key]; vals.Remove(key); }
                    if (nv == null) continue;
                    list[i] = m.Groups[1].Value + key + m.Groups[3].Value + nv + (m.Groups[5].Success ? m.Groups[5].Value : "");
                }
                string ind = "\t\t";
                foreach (KeyValuePair<string, string> kv in vals) list.Insert(end++, ind + kv.Key + " = " + kv.Value);
                File.WriteAllLines(path, list.ToArray());
                return "";
            }
            catch (Exception e) { return "BŁĄD ZAPISU: " + e.Message; }
        }
    }
}
