using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Teleskopowe połączenie części z sąsiednim członem (1.63, ramię Burana: nadgarstek wsuwa się w przedramię).
    /// Część z modułem przesuwa się wzdłuż osi członu bazowego (basePart) – kotwica połączenia KSP (PartJoint) między nimi
    /// jest przestawiana płynnie, a po zatrzymaniu położenia części w statku (orgPos) są zapisywane z rzeczywistych brył,
    /// więc zapis, wczytanie i tryb „na szynach” widzą skrócone ramię. Wartość: przesunięcie [m] od długości zbudowanej,
    /// ujemne = krócej, zakres −travel…0. Po wczytaniu moduł mierzy rzeczywiste przesunięcie i dojeżdża do zapisanego celu.
    /// Działa w obu kierunkach drzewa części (po złapaniu cięższego obiektu korzeniem bywa ładunek – ramię wisi wtedy odwrotnie).
    /// </summary>
    public class ModuleRSSBTelescope : PartModule
    {
        [KSPField] public string basePart = "";          // człon, w który część się wsuwa (nazwa części, kropki lub podkreślenia)
        [KSPField] public float travel = 3f;             // [m] największe skrócenie
        [KSPField] public float speed = 0.10f;           // [m/s]
        [KSPField] public float accel = 0.05f;           // [m/s²]

        [KSPField(isPersistant = true)] public float target = 0f;      // [m] cel, −travel…0
        [KSPField(isPersistant = true)] public bool locked = false;    // zamek: cel zamrożony
        [KSPField(isPersistant = true)] public string rel0 = "";       // położenie części w układzie członu bazowego przy długości zbudowanej
        [KSPField(isPersistant = true)] public string axis0 = "";      // oś wysuwu w układzie członu bazowego (od członu do części)

        [KSPField(guiActive = true, guiName = "Teleskop", guiUnits = " m", guiFormat = "F2")] public float shown = 0f;

        private Vector3 rel, ax; private bool init;
        private PartJoint pj; private Part bp; private float sgn;
        private float cmd, applied, vel; private bool moving;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Zmierzone przesunięcie [m] (ujemne = krócej); NaN, gdy brak połączenia z członem bazowym.</summary>
        public float Offset { get { Rigidbody b = BaseBody(); return b != null && init ? Measure(b) : float.NaN; } }
        public float Commanded { get { return cmd; } }
        public float Velocity { get { return vel; } }
        public bool Moving { get { return moving; } }
        public bool Ready { get { return init && pj != null; } }
        /// <summary>Kierunek wysuwu w świecie (od członu bazowego do tej części); zero, gdy brak połączenia.</summary>
        public Vector3 AxisWorld { get { Rigidbody b = BaseBody(); return b != null && init ? b.transform.TransformDirection(ax).normalized : Vector3.zero; } }

        public void SetTarget(float t) { if (!locked) target = Mathf.Clamp(t, -Mathf.Abs(travel), 0f); }
        /// <summary>Zatrzymanie z hamowaniem: cel tam, gdzie wyhamuje.</summary>
        public void Stop() { float a = Mathf.Max(0.005f, accel); SetTarget(cmd + Mathf.Sign(vel) * vel * vel / (2f * a)); }
        public void SetLocked(bool l) { if (l) { target = cmd; vel = 0; } locked = l; }

        private static string Norm(string n) { return (n ?? "").Replace('_', '.').Trim(); }
        private static string PN(Part p) { return p.partInfo != null ? p.partInfo.name : p.name; }
        private static string S(Vector3 v) { return v.x.ToString("R", Inv) + "," + v.y.ToString("R", Inv) + "," + v.z.ToString("R", Inv); }
        private static bool P(string s, out Vector3 v)
        {
            v = Vector3.zero; if (string.IsNullOrEmpty(s)) return false;
            string[] a = s.Split(','); if (a.Length != 3) return false;
            float x, y, z;
            if (!float.TryParse(a[0], NumberStyles.Float, Inv, out x) || !float.TryParse(a[1], NumberStyles.Float, Inv, out y) || !float.TryParse(a[2], NumberStyles.Float, Inv, out z)) return false;
            v = new Vector3(x, y, z); return true;
        }

        /// <summary>Połączenie KSP między tą częścią a członem bazowym (część może być dzieckiem albo rodzicem członu).</summary>
        private bool FindJoint()
        {
            string bn = Norm(basePart);
            Part b = null;
            if (part.parent != null && (bn == "" || PN(part.parent) == bn)) b = part.parent;
            else foreach (Part c in part.children) if (PN(c) == bn) { b = c; break; }
            if (b == null) { pj = null; bp = null; return false; }
            PartJoint j = b == part.parent ? part.attachJoint : b.attachJoint;
            if (j == null || j.joints == null || j.joints.Count == 0 || j.Joint == null) { pj = null; bp = b; return false; }
            if (j != pj || b != bp) { pj = j; bp = b; sgn = b == part.parent ? 1f : -1f; init = false; }
            return true;
        }

        /// <summary>Bryła członu bazowego w tym połączeniu (dla serwa to może być jego bryła ruchoma).</summary>
        private Rigidbody BaseBody()
        {
            if (pj == null || pj.Joint == null) return null;
            ConfigurableJoint cj = pj.Joint;
            return sgn > 0 ? cj.connectedBody : cj.GetComponent<Rigidbody>();
        }

        private float Measure(Rigidbody b)
        {
            Vector3 r = b.transform.InverseTransformPoint(part.transform.position);
            return Vector3.Dot(r - rel, ax);
        }

        private void Setup(Rigidbody b)
        {
            Vector3 r = b.transform.InverseTransformPoint(part.transform.position);
            if (!P(rel0, out rel) || !P(axis0, out ax) || ax.sqrMagnitude < 0.5f)
            {
                // pierwsze uruchomienie: obecna długość = zbudowana, oś od punktu połączenia członu bazowego z jego rodzicem
                // (przegub łokcia) do tej części
                Vector3 from = Vector3.zero;
                IRoboticServoLike(bp, ref from, b);
                rel = r; ax = (r - from).normalized;
                if (ax.sqrMagnitude < 0.5f) ax = Vector3.forward;
                rel0 = S(rel); axis0 = S(ax);
                Debug.Log("[RSSBalancer] Teleskop " + PN(part) + ": oś w " + PN(bp) + " " + axis0 + ", długość od przegubu " + (r - from).magnitude.ToString("F2", Inv) + " m");
            }
            cmd = applied = Measure(b); vel = 0; init = true;
            target = Mathf.Clamp(target, -Mathf.Abs(travel), 0f);
        }

        /// <summary>Punkt odniesienia osi w układzie bryły b: oś serwa członu bazowego (jeśli ma) albo jego środek.</summary>
        private static void IRoboticServoLike(Part b, ref Vector3 from, Rigidbody body)
        {
            var s = b.FindModuleImplementing<Expansions.Serenity.BaseServo>();
            GameObject mo = s != null ? s.MovingObject() : null;
            from = body.transform.InverseTransformPoint(mo != null ? mo.transform.position : b.transform.position);
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || vessel.packed || part.rb == null) return;
            if (!FindJoint()) return;
            Rigidbody b = BaseBody();
            if (b == null) return;
            if (!init) Setup(b);
            float dt = Time.fixedDeltaTime;
            float rem = target - cmd;
            if (Mathf.Abs(rem) < 0.0005f && Mathf.Abs(vel) < 0.002f)
            {
                cmd = target; vel = 0;
                if (moving) { moving = false; SaveLayout(); }
            }
            else
            {
                moving = true;
                float a = Mathf.Max(0.005f, accel), vmax = Mathf.Max(0.005f, speed);
                float vdes = Mathf.Sign(rem) * Mathf.Min(vmax, Mathf.Sqrt(2f * a * Mathf.Abs(rem)));
                vel = Mathf.MoveTowards(vel, vdes, a * dt);
                float step = vel * dt;
                if (Mathf.Abs(step) >= Mathf.Abs(rem) && Mathf.Sign(step) == Mathf.Sign(rem)) { cmd = target; vel = 0; } else cmd += step;
            }
            float d = cmd - applied;
            if (Mathf.Abs(d) > 1e-6f)
            {
                // kotwica: punkt połączenia na bryle drugiej strony przesuwa się o d wzdłuż osi (w świecie) – część jedzie za nim
                Vector3 w = b.transform.TransformDirection(ax) * d * sgn;
                foreach (ConfigurableJoint cj in pj.joints)
                {
                    if (cj == null || cj.connectedBody == null) continue;
                    cj.connectedAnchor += cj.connectedBody.transform.InverseTransformVector(w);
                }
                applied = cmd;
            }
            shown = Measure(b);
        }

        /// <summary>Położenia wszystkich części statku względem korzenia z rzeczywistych brył (jak BaseServo po ruchu).</summary>
        private void SaveLayout()
        {
            Part root = vessel.rootPart;
            if (root == null) return;
            foreach (Part p in vessel.parts) p.UpdateOrgPosAndRot(root);
        }

        public override void OnSave(ConfigNode node)
        {
            if (HighLogic.LoadedSceneIsFlight && init && vessel != null && !vessel.packed) target = Mathf.Clamp(locked ? cmd : target, -Mathf.Abs(travel), 0f);
            base.OnSave(node);
        }

        public override string GetInfo() { return "Teleskop: skrócenie do " + travel.ToString("F1", Inv) + " m, " + (speed * 100).ToString("F0", Inv) + " cm/s"; }
    }
}
