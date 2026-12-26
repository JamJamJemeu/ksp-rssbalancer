using System;

namespace RSSBalancer
{
    /// <summary>1.70: granice ogranicznika prędkości jednego samolotu (z profilu: limit.q, limit.qWarn, limit.qRed, limit.mach, limit.temp).</summary>
    public class SpeedLimitCfg
    {
        public double qMax = 50, qWarn = 45, qRed = 60;   // ciśnienie dynamiczne [kPa]
        public double machMax = 0;                        // 0 = bez granicy Macha
        public double tempMax = 90;                       // najgorętsza część [% limitu]
        public double predictSec = 10;                    // ostrzeżenie, gdy przy obecnym przyroście q granica minie za tyle sekund
        public double vsBoostMax = 30;                    // AUTO: najwyżej tyle [m/s] dodatkowego wznoszenia
    }

    public class SpeedLimitIn
    {
        public double dt, q, mach, tempPct, eas, easMin;
        public bool airbreathing;   // pracują silniki odrzutowe (rakieta po rozdzieleniu – ogranicznik nie rusza gazu)
        public bool landed, auto, bypass;
        public bool canClimb;       // autopilot trzyma prędkość pionową (nie wysokość) – można najpierw zwiększyć wznoszenie
    }

    /// <summary>Logika ogranicznika bez Unity (testy offline: tools/limit_test). Najpierw wznoszenie (VsBoost), potem przepustnica (Cap).
    /// Lot GSR 4 26.12 03:46: 50 m/s pionowo i 100 % gazu – q 97 kPa przy T+258 s, 382 kPa i utrata kontroli przy T+354 s.
    /// Ostrzeżenie z prognozą 10 s dałoby znać przy T+155 s (q 45, Mach 0,89, 1,9 km).</summary>
    public class SpeedLimitLogic
    {
        public enum St { Ok, Warn, Over, Red }
        public SpeedLimitCfg cfg;
        public St State = St.Ok;
        public double Cap = 1, VsBoost = 0, DqDt = 0, QPred = 0, Excess = 0;
        public bool Acting;          // AUTO działa (może ciąć gaz / dodawać wznoszenie)
        public string Reason = "";   // co ogranicza: q, Mach, temperatura
        private double lastQ = double.NaN;

        public SpeedLimitLogic(SpeedLimitCfg c) { cfg = c; }

        public bool Capping { get { return Acting && Cap < 0.999; } }

        public void Step(SpeedLimitIn x)
        {
            double dt = Math.Max(1e-3, x.dt);
            if (!double.IsNaN(lastQ)) DqDt += Math.Min(1, dt / 3.0) * ((x.q - lastQ) / dt - DqDt);
            lastQ = x.q;
            QPred = x.q + cfg.predictSec * Math.Max(0, DqDt);
            double eq = Math.Max((QPred - 0.97 * cfg.qMax) / cfg.qMax, (x.q - cfg.qMax) / cfg.qMax);
            double et = (x.tempPct - (cfg.tempMax - 5)) / 20.0;
            double em = cfg.machMax > 0 ? (x.mach - (cfg.machMax - 0.1)) / 0.5 : -1;
            Excess = Math.Max(eq, Math.Max(et, em));
            Reason = Excess <= 0 ? "" : eq >= et && eq >= em ? "q" : et >= em ? "temperatura" : "Mach";

            bool over = x.q > cfg.qMax || x.tempPct > cfg.tempMax || (cfg.machMax > 0 && x.mach > cfg.machMax);
            if (x.q > cfg.qRed) State = St.Red;
            else if (over) State = St.Over;
            else if (x.q >= cfg.qWarn || QPred > cfg.qMax || x.tempPct > cfg.tempMax - 10 || (cfg.machMax > 0 && x.mach > cfg.machMax - 0.2)) State = St.Warn;
            else State = St.Ok;
            if (x.landed) State = St.Ok;

            // AUTO: tylko w locie, z silnikami odrzutowymi, bez obejścia i nie przy granicy przeciągnięcia (czujnik przeciągnięcia ma pierwszeństwo)
            Acting = x.auto && !x.bypass && x.airbreathing && !x.landed && x.eas > x.easMin;
            if (!Acting) { Cap = 1; VsBoost = 0; return; }
            if (Excess > 0)
            {
                if (x.canClimb) VsBoost = Math.Min(cfg.vsBoostMax, VsBoost + dt * (2 + 40 * Excess));
                // gaz dopiero gdy wznoszenie już nie wystarcza (dodatek prawie pełny albo duże przekroczenie), bez wznoszenia – od razu
                if (!x.canClimb || VsBoost >= 0.8 * cfg.vsBoostMax || Excess > 0.15)
                    Cap = Math.Max(0, Cap - dt * (0.15 + 2 * Excess));
            }
            else
            {
                VsBoost = x.canClimb ? Math.Max(0, VsBoost - dt * 1.0) : 0;
                Cap = Math.Min(1, Cap + dt * 0.05);
            }
        }
    }
}
