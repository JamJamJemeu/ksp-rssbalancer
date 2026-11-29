using System;

namespace RSSBalancer
{
    /// <summary>
    /// Spotkanie na orbicie jak Sojuz 7K-T z Salutami – profil jednodobowy (albo dwudobowy):
    ///   wstawienie ~193 × 253 km w płaszczyźnie celu, 4. okrążenie: impuls w perygeum (apogeum → r_ph),
    ///   5.: w apogeum (perygeum → r_ph, orbita fazująca kołowa poniżej celu), 17. (33.): Hohmann r_ph → cel,
    ///   przybycie ~10 km za celem, dalej MechJeb (Rendezvous do 100 m, Docking 0,3 m/s – jak „Igła”).
    /// Źródła: Soyuz 21 – manewry na 5. i 17. okrążeniu, dokowanie następnego dnia; Soyuz 11 – pierwsza korekta na 4.,
    /// „Igła” od ~7 km; stacje na orbitach o powtarzalnym śladzie, warunki co 1–2 tygodnie.
    /// Czyste obliczenia w RdvPlanner (sprawdzane offline z modelem Pythona /tmp/rdv/plan.py).
    /// </summary>
    public static class RdvPlanner
    {
        public static double Per(double mu, double a) { return 2 * Math.PI * Math.Sqrt(a * a * a / mu); }

        /// <summary>Hohmann r1 → r2: impulsy i czas przelotu.</summary>
        public static void Hohmann(double mu, double r1, double r2, out double dv1, out double dv2, out double t)
        {
            double a = 0.5 * (r1 + r2);
            dv1 = Math.Sqrt(mu * (2 / r1 - 1 / a)) - Math.Sqrt(mu / r1);
            dv2 = Math.Sqrt(mu / r2) - Math.Sqrt(mu * (2 / r2 - 1 / a));
            t = 0.5 * Per(mu, a);
        }

        /// <summary>
        /// Kąt fazowy (cel przed nami, rad) przy przybyciu na wysokość celu, jeśli orbita fazująca ma promień rph.
        /// theta1 – kąt w chwili B1 (perygeum rB1), dtB3 – czas od B1 do B3.
        /// </summary>
        public static double Miss(double mu, double theta1, double rB1, double rph, double rT, double dtB3, double stop, out double tEnd)
        {
            double nT = 2 * Math.PI / Per(mu, rT);
            double t = 0, th = theta1;
            double a1 = 0.5 * (rB1 + rph), h = 0.5 * Per(mu, a1);
            t += h; th += nT * h - Math.PI;
            double dt = Math.Max(0, dtB3 - t), nph = 2 * Math.PI / Per(mu, rph);
            th += (nT - nph) * dt; t += dt;
            double d1, d2, th3; Hohmann(mu, rph, rT, out d1, out d2, out th3);
            th += nT * th3 - Math.PI; t += th3;
            tEnd = t;
            return th - stop / rT;
        }

        /// <summary>
        /// Promień orbity fazującej (bisekcja). NaN = brak rozwiązania w [rMin, rT − 5 km]
        /// (cel za blisko albo za daleko na ten profil). dv – suma czterech impulsów.
        /// </summary>
        public static double SolvePhasing(double mu, double theta1, double rB1, double rOpp, double rT, double dtB3, double stop, double rMin,
                                          out double dv, out double tEnd)
        {
            dv = double.NaN; tEnd = double.NaN;
            double lo = rMin, hi = rT - 5000, te;
            double flo = Miss(mu, theta1, rB1, lo, rT, dtB3, stop, out te), fhi = Miss(mu, theta1, rB1, hi, rT, dtB3, stop, out te);
            if (flo * fhi > 0) return double.NaN;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi), fm = Miss(mu, theta1, rB1, mid, rT, dtB3, stop, out te);
                if (flo * fm <= 0) hi = mid; else { lo = mid; flo = fm; }
            }
            double rph = 0.5 * (lo + hi);
            Miss(mu, theta1, rB1, rph, rT, dtB3, stop, out tEnd);
            double aI = 0.5 * (rB1 + rOpp), a1 = 0.5 * (rB1 + rph);
            double b1 = Math.Sqrt(mu * (2 / rB1 - 1 / a1)) - Math.Sqrt(mu * (2 / rB1 - 1 / aI));
            double b2 = Math.Sqrt(mu / rph) - Math.Sqrt(mu * (2 / rph - 1 / a1));
            double d3, d4, tt; Hohmann(mu, rph, rT, out d3, out d4, out tt);
            dv = Math.Abs(b1) + Math.Abs(b2) + Math.Abs(d3) + Math.Abs(d4);
            return rph;
        }

        /// <summary>Jak SolvePhasing, ale faza jest znana tylko modulo 2π – sprawdza θ + 2πk (k = −1…2), wybiera najtańsze.</summary>
        public static double SolveAnyPhase(double mu, double theta1, double rB1, double rOpp, double rT, double dtB3, double stop, double rMin,
                                           out double dv, out double tEnd, out double thetaUsed)
        {
            double best = double.NaN; dv = double.NaN; tEnd = double.NaN; thetaUsed = theta1;
            for (int k = -1; k <= 2; k++)
            {
                double d, te, th = theta1 + 2 * Math.PI * k;
                double r = SolvePhasing(mu, th, rB1, rOpp, rT, dtB3, stop, rMin, out d, out te);
                if (double.IsNaN(r) || (!double.IsNaN(dv) && d >= dv)) continue;
                best = r; dv = d; tEnd = te; thetaUsed = th;
            }
            return best;
        }

        /// <summary>Kąt od a do b (rad) w płaszczyźnie o normalnej n, dodatni zgodnie z ruchem.</summary>
        public static double SignedAngle(Vector3d a, Vector3d b, Vector3d n)
        {
            return Math.Atan2(Vector3d.Dot(Vector3d.Cross(a, b), n.normalized), Vector3d.Dot(a, b));
        }

        public static double Wrap2Pi(double x) { x %= 2 * Math.PI; return x < 0 ? x + 2 * Math.PI : x; }
    }
}
