using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Expansions.Serenity;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// Pulpit sterowania manipulatorem (ПУМ) w stylu radzieckim – na wzór stanowiska operatora ramienia
    /// w tylnej części kabiny Burana: kineskop z kamerą chwytaka i celownikiem, każdy przegub osobno
    /// (bęben kąta, zadany kąt, przyciski ◄ ■ ► 0, lampka i klawisz zamka), prędkość ruchu
    /// (ТОЧНО / НОРМ / БЫСТРО), gotowe położenia z etapami (np. złożone / robocze) i blok chwytaka
    /// (uzbrojenie, zwolnienie chwytu, przegub luźny/sztywny, lampki stanu).
    /// Konfiguracja ramienia (części, nazwy przegubów, położenia) jest w cfg: węzły RSSB_ARM
    /// (np. GameData/BuranArmBG/RSSB_ARM_Buran.cfg). Bez cfg pulpit bierze wszystkie serwa obrotowe statku.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class ArmPanel : MonoBehaviour
    {
        private const int WindowId = 0x52535358;
        private const float W = 700f;
        private const float TvW = 288f, TvH = 200f;
        private static int zoom = 0, speed = 1;
        private static readonly float[] Fovs = { 60f, 25f };
        private static readonly float[] Speeds = { 2f, 10f, 30f };
        private static readonly WindowPrefs P = new WindowPrefs("Pulpit manipulatora ПУМ", "armpanel.cfg", new Rect(120, 80, W, 574), true);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private class Joint
        {
            public string id, ru, pl;
            public Part part;
            public ModuleRoboticRotationServo servo;
            public int hold;                      // −1/0/+1 – przycisk trzymany w tej klatce
            public bool held;                     // trzymany w poprzedniej klatce (puszczenie → płynne hamowanie)
            public bool drv;                      // 1.61: ruch prowadzony przez pulpit (profil z rozbiegiem i hamowaniem)
            public float cmd, vel, goal;          // kąt zadany na tę klatkę, jego prędkość [°/s], cel
            public float r = 5f;                  // [m] ramię od osi przegubu do środka masy ładunku / końca ramienia
            public float bSign = 1f, bLast;       // ПРИЧАЛ: znak osi (sprawdzany pomiarem) i kąt przy ostatnim pomiarze
            public Quaternion bRel0; public bool bHasRel;
            public ModuleRSSBTelescope tel;       // 1.63: teleskop (przegub przesuwny, wartości w metrach); servo == null
            public float bc;                      // 1.63: ПРИЧАЛ – kąt (m) zadany przez pętlę dopasowania, całkowany (nie od pomiaru)
            public float idleT, lastErr; public bool noAuto; // 1.63: auto-zamek – od kiedy przegub stoi; wyłączony ręcznym zdjęciem zamka
        }
        private class Stage { public List<KeyValuePair<string, float>> set = new List<KeyValuePair<string, float>>(); }
        private class Pose { public string ru, pl; public List<Stage> stages = new List<Stage>(); }

        private readonly List<Joint> joints = new List<Joint>();
        private readonly List<Pose> poses = new List<Pose>();
        private ModuleGrappleNode grapple;
        private int rearm;              // 1.61: przezbrajanie po puszczeniu: 1 = zwijam, 2 = rozwijam, 0 = nic

        // 1.61: ПРИЧАЛ – automatyczne dokowanie złapanego obiektu do portu statku (berthing)
        private enum Berth { Off, Move, Align, Approach, Capture, Release, Done, Failed }
        private Berth berth = Berth.Off;
        private ModuleDockingNode bObj, bTgt;
        private bool BerthActive { get { return berth != Berth.Off && berth != Berth.Done && berth != Berth.Failed; } }
        // 1.61: ruch do punktu wyjściowego w przestrzeni przegubów (plan IK na modelu z gry), potem pętla zamknięta
        private float[] mvStart, mvDelta; private float mvS, mvV, mvT, mvLimit, mvSettle = -1f, mvCalm;
        private Vector3 fPos, fPos2, fDir, fDir2, fCmd, fCmd2, fCD, fCD2;   // 1.63: port obiektu i punkt zadany po filtrze dwustopniowym (pętla dopasowania)
        private Vector3 cmdPos, cmdDir;
        private float berthT, berthBadT, berthLog, berthStill, berthBest, berthBestT;
        private const float BerthPre = 1.0f;        // [m] punkt wyjściowy nad portem statku
        private const float BerthV1 = 0.15f;        // [m/s] dojazd do punktu wyjściowego
        private const float BerthV2 = 0.04f;        // [m/s] podejście po osi portu
        private const float BerthW = 2.0f;          // [°/s] obrót obiektu
        private const float BerthLoose = 0.15f;     // [m] luźny przegub chwytaka bliżej niż tyle (magnes portu wyrówna)
        private const float BerthTc = 3.0f;         // [s] 1.63: stała czasu odrabiania błędu położenia w pętli dopasowania
        private const float BerthTf = 1.0f;         // [s] 1.63: stała czasu każdego z dwóch stopni filtru pomiaru
        // 1.61: stabilność – płynny ruch zależny od ładunku i sztywniejsza fizyka (wartości z RSSB_ARM w cfg, tu domyślne)
        private float tipSpeed = 0.60f;            // [m/s] najszybszy ruch końca ramienia bez ładunku
        private float tipAccel = 0.40f;            // [m/s²] rozbieg i hamowanie bez ładunku
        private float loadHalfMass = 10f;           // [t] przy takim ładunku prędkość i przyspieszenie spadają o połowę
        private int solverIter = 40, solverVelIter = 12; // iteracje PhysX dla brył ramienia i ładunku (domyślnie 6/1)
        private float payMass, loadT = -1f;
        private bool autoLock;                      // 1.63: zamek przegubu, gdy stoi na kącie zadanym (cfg autoLock) – gasi kołysanie po zatrzymaniu
        private string lastGrapState = "";
        private Vessel stiffFor; private int stiffParts = -1;
        private bool powerOk = true; private float powerT = -1f; private double ecAmt, ecMax;
        private StreamWriter tel; private float telT, telFlushT;
        private float stageLimit = 180f;
        private Transform camTf;
        private Vessel builtFor;
        private int builtParts = -1;
        private float rebuildT;
        private Vessel prevShip;

        private Joint Keep(List<Joint> old, Joint nj)
        {
            Joint o = old.Find(q => q.part == nj.part && q.servo == nj.servo && q.tel == null);
            if (o == null) return nj;
            o.id = nj.id; o.ru = nj.ru; o.pl = nj.pl;
            return o;
        }

        private Joint KeepTel(List<Joint> old, Joint nj)
        {
            Joint o = old.Find(q => q.tel == nj.tel);
            if (o == null) return nj;
            o.id = nj.id; o.ru = nj.ru; o.pl = nj.pl;
            return o;
        }

        private Pose runPose; private int runStage; private float stageT;
        private string seqMsg = "";
        private static readonly RaycastHit[] rayHits = new RaycastHit[16];   // bufor promienia odległościomierza (bez alokacji co klatkę)

        private GUIStyle sWin, sBtn, sTv, sTvC, sTvR;
        private bool styled;
        private TvFeed tv;
        private bool tvOn = true;
        private double hitDist = double.NaN;

        public static bool Show { get { Load(); return P.Show; } set { Load(); P.Show = value; } }

        private static void Load()
        {
            if (!P.Load()) return;
            int z;
            if (int.TryParse(P.Get("zoom"), out z)) zoom = Mathf.Clamp(z, 0, Fovs.Length - 1);
            if (int.TryParse(P.Get("speed"), out z)) speed = Mathf.Clamp(z, 0, Speeds.Length - 1);
            string lg = P.Get("lang"); if (lg == "pl" || lg == "ru") lang = lg;
            Save(false);
        }

        private static void Save(bool write = true)
        {
            P.Set("zoom", zoom.ToString(Inv)); P.Set("speed", speed.ToString(Inv)); P.Set("lang", lang);
            if (write) P.Save();
        }

        // 1.62: język pulpitu – przycisk PL/RU na pulpicie (zapis w armpanel.cfg); bez wyboru jak w ustawieniach telemetrii
        private static string lang = "";
        private static bool Ru { get { return lang == "" ? BalancerSettings.TelemetryRussian : lang == "ru"; } }
        private static string L(string ru, string pl) { return Ru ? ru : pl; }

        private void OnDestroy() { if (tv != null) tv.Dispose(); try { tel?.Flush(); tel?.Dispose(); } catch { } tel = null; }

        // ------------------------------------------------------------------ konfiguracja ramienia

        private static string PartName(Part p) { return p.partInfo != null ? p.partInfo.name : p.name; }
        private static string Norm(string n) { return (n ?? "").Replace('_', '.').Trim(); }

        private void Build(Vessel v)
        {
            builtFor = v; builtParts = v.parts.Count;
            // Przebudowa co 5 s i po zmianie liczby części (np. złapanie obiektu) – stan przegubów (ruch w toku, ПРИЧАЛ)
            // i trwająca sekwencja zostają; zerowane tylko po zmianie statku.
            bool sameShip = v == prevShip; prevShip = v;
            var old = new List<Joint>(joints);
            string runName = sameShip && runPose != null ? runPose.pl : null; int runSt = runStage;
            joints.Clear(); poses.Clear(); grapple = null; camTf = null; runPose = null;
            if (!sameShip) { old.Clear(); if (berth != Berth.Off) berth = Berth.Off; }
            ConfigNode cfg = null;
            foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("RSSB_ARM"))
            {
                foreach (ConfigNode j in n.GetNodes("JOINT"))
                {
                    string pn = Norm(j.GetValue("part"));
                    if (v.parts.Exists(p => PartName(p) == pn)) { cfg = n; break; }
                }
                if (cfg != null) break;
            }
            if (cfg != null)
            {
                foreach (ConfigNode j in cfg.GetNodes("JOINT"))
                {
                    string pn = Norm(j.GetValue("part"));
                    Part p = v.parts.Find(q => PartName(q) == pn);
                    if (p != null && (j.GetValue("type") ?? "").Trim().ToLowerInvariant() == "telescope")
                    {
                        ModuleRSSBTelescope tm = p.FindModuleImplementing<ModuleRSSBTelescope>();
                        if (tm != null) joints.Add(KeepTel(old, new Joint { id = j.GetValue("id") ?? "TEL", ru = j.GetValue("ru") ?? "ТЕЛЕСКОП", pl = j.GetValue("pl") ?? "Teleskop", part = p, tel = tm }));
                        continue;
                    }
                    ModuleRoboticRotationServo s = p != null ? p.FindModuleImplementing<ModuleRoboticRotationServo>() : null;
                    if (s == null) continue;
                    joints.Add(Keep(old, new Joint { id = j.GetValue("id") ?? pn, ru = j.GetValue("ru") ?? p.partInfo.title, pl = j.GetValue("pl") ?? p.partInfo.title, part = p, servo = s }));
                }
                string al = (cfg.GetValue("autoLock") ?? "").Trim().ToLowerInvariant(); autoLock = al == "true" || al == "1";
                CfgF(cfg, "tipSpeed", ref tipSpeed); CfgF(cfg, "tipAccel", ref tipAccel); CfgF(cfg, "loadHalfMass", ref loadHalfMass);
                float fi = solverIter, fv = solverVelIter; CfgF(cfg, "solverIterations", ref fi); CfgF(cfg, "solverVelocityIterations", ref fv);
                solverIter = Mathf.Clamp((int)fi, 1, 255); solverVelIter = Mathf.Clamp((int)fv, 1, 255);
                string gp = Norm(cfg.GetValue("grapplePart"));
                Part g = !string.IsNullOrEmpty(gp) ? v.parts.Find(q => PartName(q) == gp) : null;
                if (g != null)
                {
                    grapple = g.FindModuleImplementing<ModuleGrappleNode>();
                    string ct = cfg.GetValue("cameraTransform");
                    if (!string.IsNullOrEmpty(ct)) camTf = g.FindModelTransform(ct);
                }
                foreach (ConfigNode pn in cfg.GetNodes("POSE"))
                {
                    Pose pose = new Pose { ru = pn.GetValue("ru") ?? "?", pl = pn.GetValue("pl") ?? pn.GetValue("ru") ?? "?" };
                    foreach (ConfigNode sn in pn.GetNodes("STAGE"))
                    {
                        Stage st = new Stage();
                        foreach (ConfigNode.Value val in sn.values)
                        {
                            float a;
                            if (float.TryParse(val.value, NumberStyles.Float, Inv, out a)) st.set.Add(new KeyValuePair<string, float>(val.name, a));
                        }
                        if (st.set.Count > 0) pose.stages.Add(st);
                    }
                    if (pose.stages.Count > 0) poses.Add(pose);
                }
            }
            else
            {
                foreach (Part p in v.parts)
                {
                    ModuleRoboticRotationServo s = p.FindModuleImplementing<ModuleRoboticRotationServo>();
                    if (s != null) joints.Add(Keep(old, new Joint { id = p.persistentId.ToString(), ru = p.partInfo.title, pl = p.partInfo.title, part = p, servo = s }));
                }
            }
            if (grapple == null)
                foreach (Part p in v.parts)
                {
                    ModuleGrappleNode g = p.FindModuleImplementing<ModuleGrappleNode>();
                    if (g != null && (joints.Count == 0 || IsDownstream(p, joints[joints.Count - 1].part))) { grapple = g; break; }
                }
            if (runName != null) { runPose = poses.Find(q => q.pl == runName); runStage = runSt; if (runPose != null && runStage >= runPose.stages.Count) runPose = null; }
        }

        private static void CfgF(ConfigNode n, string key, ref float f)
        {
            float x; if (float.TryParse(n.GetValue(key) ?? "", NumberStyles.Float, Inv, out x) && x > 0) f = x;
        }

        private static bool IsDownstream(Part p, Part of)
        {
            for (Part q = p; q != null; q = q.parent) if (q == of) return true;
            return false;
        }

        // ------------------------------------------------------------------ sterowanie

        private static float Clamp(ModuleRoboticRotationServo s, float a)
        {
            if (s.allowFullRotation) return Mathf.Repeat(a + 180f, 360f) - 180f;
            Vector2 lim = s.softMinMaxAngles;
            return Mathf.Clamp(a, Mathf.Min(lim.x, lim.y), Mathf.Max(lim.x, lim.y));
        }

        // Kąt przegubu. Pole BaseServo.currentAngle KSP odświeża tylko przy otwartym menu części (po wczytaniu stoi na 0), a jego
        // źródło – BaseServo.currentTransformAngle() – bierze kąt z localEulerAngles ruchomej części. Dla osi X Unity rozkłada
        // obrót > 90° jako (180° − θ, 180°, 180°), więc nadgarstek na 100° czytał się jako 80° (test 22.12: WR 79,7° przy 100,4° w
        // geometrii zapisu, łokieć 86,3° zamiast 93,7°) – ПРИЧАЛ czekał wiecznie na „dojście”, a ruch ręczny zaczynał od złego kąta.
        // Tu: kąt skrętu (twist) lokalnego obrotu ruchomej części wokół osi przegubu – 2·atan2(q·oś, w), poprawny w całym zakresie.
        private static float Cur(ModuleRoboticRotationServo s)
        {
            GameObject mo = s.MovingObject();
            if (mo == null) return s.currentAngle;
            Quaternion q = mo.transform.localRotation;
            Vector3 a = s.GetMainAxis().normalized;
            float p = q.x * a.x + q.y * a.y + q.z * a.z;
            return Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(p, q.w) * Mathf.Rad2Deg);
        }

        private static void SetTarget(Joint j, float a)
        {
            float t = Clamp(j.servo, a);
            j.servo.targetAngle = t;
        }

        private static void Unlock(Joint j) { if (j.tel != null) { j.tel.SetLocked(false); return; } if (j.servo.servoIsLocked) j.servo.DisengageServoLock(); }
        private static void Lock(Joint j) { if (j.tel != null) { j.tel.SetLocked(true); return; } if (!j.servo.servoIsLocked) j.servo.EngageServoLock(); }
        private static bool IsLocked(Joint j) { return j.tel != null ? j.tel.locked : j.servo != null && j.servo.servoIsLocked; }
        /// <summary>Położenie przegubu: kąt [°] serwa albo wysuw [m] teleskopu (ujemny = krócej).</summary>
        private static float Pos(Joint j) { if (j.tel != null) { float o = j.tel.Offset; return float.IsNaN(o) ? j.tel.Commanded : o; } return Cur(j.servo); }
        /// <summary>Ręczne zdjęcie zamka (lampka / dźwignia): auto-zamek tego przegubu nie zamyka go znowu, dopóki nie ruszy.</summary>
        private static void UserUnlock(Joint j) { j.noAuto = true; Unlock(j); }

        // ------------------------------------------------------------------ płynny ruch (1.61)
        /// <summary>Prędkość [m/s] i przyspieszenie [m/s²] końca ramienia/ładunku dla bieżącej masy ładunku.</summary>
        private float LoadScale() { return 1f / (1f + payMass / Mathf.Max(0.1f, loadHalfMass)); }

        private float MaxRate(Joint j) { return Mathf.Min(Speeds[speed], tipSpeed * LoadScale() / Mathf.Max(0.5f, j.r) * Mathf.Rad2Deg); }
        // 1.62: minimum 0,5°/s² – przy 0,05°/s² krótkie naciśnięcie ◄ ► ruszało przegub o dziesiąte części stopnia (test 22.12)
        private float MaxAcc(Joint j) { return Mathf.Max(0.5f, tipAccel * LoadScale() / Mathf.Max(0.5f, j.r) * Mathf.Rad2Deg); }

        private void Drive(Joint j, float goal)
        {
            j.noAuto = false; j.idleT = 0;
            if (j.tel != null) { j.tel.SetLocked(false); j.tel.SetTarget(goal); return; }
            if (j.servo == null) return;
            if (!j.drv)
            {
                float t = j.servo.targetAngle, c = Cur(j.servo);
                j.cmd = Mathf.Abs(Mathf.DeltaAngle(t, c)) < 3f ? t : c; j.vel = 0; j.drv = true;
            }
            Unlock(j);
            j.goal = Clamp(j.servo, goal);
        }

        /// <summary>Płynne zatrzymanie: cel = miejsce, w którym przegub wyhamuje z obecnej prędkości.</summary>
        private void StopJoint(Joint j)
        {
            if (j.tel != null) { j.tel.Stop(); return; }
            if (j.servo == null) return;
            if (!j.drv) { SetTarget(j, Cur(j.servo)); return; }
            float a = MaxAcc(j);
            j.goal = Clamp(j.servo, j.cmd + Mathf.Sign(j.vel) * j.vel * j.vel / (2f * a));
        }

        /// <summary>1.63: auto-zamek (cfg autoLock) – przegub, który stoi na kącie zadanym (±0,15°) od 0,5 s, zamyka się; zamek BG
        /// usztywnia połączenie i gasi kołysanie ładunku po zatrzymaniu (test 22.12: obrót chwytaka ±7° przez ~20 s przy 4 t,
        /// tłumienie napędu ζ ≈ 0,05). Ruch z pulpitu, położenia i ПРИЧАЛ zamek zdejmują. Gdy operator zdejmie zamek ręcznie,
        /// przegub zostaje otwarty, dopóki znowu nie ruszy.</summary>
        private void AutoLock(Joint j, float dt)
        {
            if (!autoLock || j.servo == null || j.drv || j.held || j.noAuto || j.servo.servoIsLocked || !powerOk) { j.idleT = 0; return; }
            if (runPose != null && runPose.stages[runStage].set.Exists(kv => kv.Key == j.id)) { j.idleT = 0; return; }
            // stoi od 0,5 s; zamek w chwili, gdy kąt jest przy zadanym (±0,15°) albo przez niego przechodzi (kołysanie)
            float err = Mathf.DeltaAngle(j.servo.targetAngle, Cur(j.servo));
            bool cross = j.idleT > 0 && (Mathf.Abs(err) < 0.15f || Mathf.Sign(err) != Mathf.Sign(j.lastErr));
            j.lastErr = err;
            j.idleT += dt;
            if (j.idleT > 0.5f && cross && Mathf.Abs(err) < 1f) { j.servo.EngageServoLock(); j.idleT = 0; }
        }

        private float Rem(Joint j)
        {
            return j.servo.allowFullRotation ? Mathf.DeltaAngle(j.cmd, j.goal) : j.goal - j.cmd;
        }

        /// <summary>Profil trapezowy: rozbieg z przyspieszeniem a, jazda z prędkością ≤ v, hamowanie tak, by stanąć na celu.</summary>
        private void Profile(Joint j, float dt)
        {
            float vmax = MaxRate(j), a = MaxAcc(j), rem = Rem(j);
            float vdes = Mathf.Sign(rem) * Mathf.Min(vmax, Mathf.Sqrt(2f * a * Mathf.Abs(rem)));
            j.vel = Mathf.MoveTowards(j.vel, vdes, a * dt);
            float step = j.vel * dt;
            if (Mathf.Abs(step) >= Mathf.Abs(rem) && Mathf.Sign(step) == Mathf.Sign(rem) || (Mathf.Abs(rem) < 0.02f && Mathf.Abs(j.vel) < a * dt * 2f))
            { j.cmd = j.goal; j.vel = 0; j.drv = false; }
            else j.cmd += step;
            if (j.servo.allowFullRotation) j.cmd = Mathf.Repeat(j.cmd + 180f, 360f) - 180f;
            float tv = Mathf.Clamp(Mathf.Max(Mathf.Abs(j.vel), vmax) * 1.5f + 0.5f, 1f, 90f);   // serwo nadąża za profilem
            if (Mathf.Abs(j.servo.traverseVelocity - tv) > 0.05f) j.servo.traverseVelocity = tv;
            j.servo.targetAngle = j.cmd;
        }

        /// <summary>Masa ładunku na chwytaku i odległości przegubów od jego środka masy (co 0,5 s).</summary>
        private void UpdateLoad()
        {
            if (Time.time - loadT < 0.5f) return;
            loadT = Time.time;
            payMass = 0;
            Vector3 com = Vector3.zero;
            string gs = grapple != null ? grapple.state ?? "" : "";
            if (grapple != null && gs.StartsWith("Grappled"))
            {
                foreach (Part p in GrabbedParts())
                {
                    float m = p.mass + p.GetResourceMass();
                    payMass += m;
                    com += (p.rb != null ? p.rb.worldCenterOfMass : p.transform.position) * m;
                }
                if (payMass > 0) com /= payMass;
            }
            if (payMass <= 0) com = grapple != null && grapple.nodeTransform != null ? grapple.nodeTransform.position : (joints.Count > 0 && joints[joints.Count - 1].part != null ? joints[joints.Count - 1].part.transform.position : Vector3.zero);
            foreach (Joint j in joints)
            {
                if (j.servo == null) continue;
                GameObject mo = j.servo.MovingObject();
                Vector3 piv = mo != null ? mo.transform.position : j.part.transform.position;
                Vector3 ax = (mo != null ? mo.transform : j.part.transform).TransformDirection(j.servo.GetMainAxis()).normalized;
                Vector3 d = com - piv;
                j.r = Mathf.Max(0.5f, (d - Vector3.Dot(d, ax) * ax).magnitude);     // odległość od osi obrotu
            }
        }

        /// <summary>Sztywniejsza fizyka ramienia i ładunku: więcej iteracji solvera PhysX (nie przebudowuje połączeń).</summary>
        // Bez przełączania „Rigid Attachment” w locie (Part.ApplyRigidAttachment przestawia połączenia części ramienia w trakcie lotu).
        // Test 05.12 („+000” na licznikach) okazał się błędem odczytu kąta (pole currentAngle, patrz Cur()), nie skutkiem Rigid
        // Attachment – ale usztywnienie samymi iteracjami solvera wystarcza i niczego nie przebudowuje.
        private void Stiffen()
        {
            List<Part> arm = ArmPath();
            if (arm.Count == 0) return;
            HashSet<Part> obj = GrabbedParts();
            // iteracje solvera: ramię, statek-baza przy barku i ładunek (do 150 części, żeby nie obciążać fizyki dużą stacją)
            var iter = new HashSet<Part>(arm);
            foreach (Part nb in Nbrs(arm[0])) iter.Add(nb);
            int k = 0; foreach (Part p in obj) { if (k++ >= 150) break; iter.Add(p); }
            foreach (Part p in iter)
            {
                if (p.rb != null) { p.rb.solverIterations = solverIter; p.rb.solverVelocityIterations = solverVelIter; }
                if (p.servoRb != null) { p.servoRb.solverIterations = solverIter; p.servoRb.solverVelocityIterations = solverVelIter; }
            }
            // Sztywne mocowanie członów ramienia (stock „Rigid Attachment” – połączenia części zablokowane we wszystkich osiach;
            // przeguby serw to osobne połączenia BG, zostają ruchome). Złapany obiekt zostaje, jak był.
            int rig = 0;
            foreach (Part p in arm)
                if (!p.rigidAttachment && p.attachJoint != null) { p.rigidAttachment = true; p.ApplyRigidAttachment(); rig++; }
            // Przegub chwytaka zablokowany po złapaniu (stock po złapaniu bywa luźny – ładunek wisi wtedy na zawiasie).
            bool locked = false;
            if (grapple != null && (grapple.state ?? "").StartsWith("Grappled") && grapple.IsLoose() && berth != Berth.Capture) { grapple.LockPivot(); locked = true; }
            Debug.Log("[RSSBalancer] ПУМ: usztywnienie – ramię " + arm.Count + " cz. (sztywne mocowanie +" + rig + "), ładunek " + obj.Count + " cz. (" + payMass.ToString("F1", Inv) + " t), solver " + solverIter + "/" + solverVelIter + " na " + iter.Count + " cz." + (locked ? ", przegub chwytaka zablokowany" : ""));
        }

        // ------------------------------------------------------------------ zasilanie napędów (1.61)
        // Serwa BG biorą prąd, gdy się ruszają (baseResourceConsumptionRate × moc × prędkość/180). Przy pustej baterii
        // ModuleResourceAutoShiftState wyłącza silniki – przeguby wiotczeją, ramię się „majta” i nie reaguje (test 05.12: Buran
        // 0 / 1035 EC, servoMotorIsEngaged = False na wszystkich przegubach).
        private void CheckPower(Vessel v)
        {
            if (Time.time - powerT < 0.5f) return;
            powerT = Time.time;
            ecAmt = ecMax = 0;
            try
            {
                var def = PartResourceLibrary.Instance.GetDefinition("ElectricCharge");
                if (def != null) v.GetConnectedResourceTotals(def.id, out ecAmt, out ecMax);
            }
            catch { }
            bool motors = true;
            foreach (Joint j in joints) if (j.servo != null && j.servo.servoIsMotorized && !j.servo.servoMotorIsEngaged) motors = false;
            bool ok = motors && (ecMax <= 0 || ecAmt > 0.01 * ecMax);
            if (ok != powerOk)
            {
                powerOk = ok;
                Debug.Log("[RSSBalancer] ПУМ: zasilanie napędów " + (ok ? "OK" : "BRAK") + " – EC " + ecAmt.ToString("F0", Inv) + " / " + ecMax.ToString("F0", Inv) + ", silniki " + (motors ? "włączone" : "WYŁĄCZONE"));
                if (!ok)
                {
                    if (BerthActive) BerthFail("НЕТ ПИТАНИЯ ПРИВОДОВ", "BRAK ZASILANIA NAPĘDÓW");
                    runPose = null; foreach (Joint j in joints) { j.drv = false; j.vel = 0; }
                }
            }
        }

        private string PowerLine()
        {
            if (powerOk) return null;
            return L("НЕТ ПИТАНИЯ ПРИВОДОВ – ЭЛ. ЭНЕРГИЯ ", "BRAK ZASILANIA NAPĘDÓW – PRĄD ") + ecAmt.ToString("F0", Inv) + " / " + ecMax.ToString("F0", Inv);
        }

        // ------------------------------------------------------------------ telemetria ramienia (1.61)
        // PluginData/arm_telemetry.csv, 5 razy na sekundę, gdy coś jest złapane, ramię jedzie albo trwa ПРИЧАЛ. Kąty, cele, silniki,
        // prąd i kołysanie (prędkość kątowa końca ramienia i ładunku względem statku) – do analizy majtania po teście.
        private void Telemetry(Vessel v)
        {
            bool grabbed = grapple != null && (grapple.state ?? "").StartsWith("Grappled");
            bool moving = BerthActive || runPose != null;
            foreach (Joint j in joints) if (j.drv || j.tel != null && j.tel.Moving) moving = true;
            if (!(grabbed || moving) || Time.time - telT < 0.2f) return;
            telT = Time.time;
            try
            {
                if (tel == null)
                {
                    string path = Path.Combine(Paths.PluginData, "arm_telemetry.csv");
                    tel = new StreamWriter(path, true);
                    var h = new System.Text.StringBuilder("czas;UT;dokuj;EC;EC_max;ladunek_t;chwytak;luzny");
                    foreach (Joint j in joints) h.Append(";" + j.id + "_kat;" + j.id + "_cel;" + j.id + "_v;" + j.id + "_silnik;" + j.id + "_zamek");
                    h.Append(";koniec_w_deg_s;ladunek_w_deg_s;ladunek_wzgl_konca_deg_s;koniec_v_m_s");
                    tel.WriteLine(h.ToString());
                }
                Rigidbody root = v.rootPart != null ? v.rootPart.rb : null;
                Vector3 w0 = root != null ? root.angularVelocity : Vector3.zero;
                Part end = grapple != null ? grapple.part : null;
                Part grab = null; if (grabbed) { HashSet<Part> gpp = GrabbedParts(); foreach (Part n in Nbrs(end)) if (gpp.Contains(n)) { grab = n; break; } }
                Vector3 we = end != null && end.rb != null ? end.rb.angularVelocity - w0 : Vector3.zero;
                Vector3 wg = grab != null && grab.rb != null ? grab.rb.angularVelocity - w0 : Vector3.zero;
                Vector3 ve = end != null && end.rb != null && root != null ? end.rb.GetPointVelocity(end.transform.position) - root.GetPointVelocity(end.transform.position) : Vector3.zero;
                var b = new System.Text.StringBuilder();
                b.Append(Time.time.ToString("F2", Inv)).Append(';').Append(Planetarium.GetUniversalTime().ToString("F2", Inv)).Append(';').Append(berth).Append(';')
                 .Append(ecAmt.ToString("F1", Inv)).Append(';').Append(ecMax.ToString("F0", Inv)).Append(';').Append(payMass.ToString("F2", Inv)).Append(';')
                 .Append(grapple != null ? grapple.state : "-").Append(';').Append(grabbed && grapple.IsLoose() ? 1 : 0);
                foreach (Joint j in joints)
                {
                    if (j.tel != null)
                    {   // teleskop: wysuw [m], cel [m], prędkość [m/s], 1, zamek
                        b.Append(';').Append(Pos(j).ToString("F3", Inv)).Append(';').Append(j.tel.target.ToString("F3", Inv)).Append(';').Append(j.tel.Velocity.ToString("F3", Inv))
                         .Append(";1;").Append(j.tel.locked ? 1 : 0);
                        continue;
                    }
                    if (j.servo == null) { b.Append(";;;;;"); continue; }
                    b.Append(';').Append(Cur(j.servo).ToString("F2", Inv)).Append(';').Append(j.servo.targetAngle.ToString("F2", Inv)).Append(';').Append(j.vel.ToString("F2", Inv))
                     .Append(';').Append(j.servo.servoMotorIsEngaged ? 1 : 0).Append(';').Append(j.servo.servoIsLocked ? 1 : 0);
                }
                b.Append(';').Append((we.magnitude * Mathf.Rad2Deg).ToString("F3", Inv)).Append(';').Append((wg.magnitude * Mathf.Rad2Deg).ToString("F3", Inv))
                 .Append(';').Append(((wg - we).magnitude * Mathf.Rad2Deg).ToString("F3", Inv)).Append(';').Append(ve.magnitude.ToString("F3", Inv));
                tel.WriteLine(b.ToString());
                if (Time.time - telFlushT > 2f) { tel.Flush(); telFlushT = Time.time; }
            }
            catch (Exception e) { Debug.LogWarning("[RSSBalancer] ПУМ: telemetria – " + e.Message); try { tel?.Dispose(); } catch { } tel = null; telT = Time.time + 30f; }
        }

        private void StartPose(Pose p)
        {
            runPose = p; runStage = -1; NextStage();
        }

        private void NextStage()
        {
            runStage++;
            if (runPose == null || runStage >= runPose.stages.Count)
            {
                if (runPose != null) seqMsg = L("ПОЛОЖЕНИЕ «", "POŁOŻENIE „") + (Ru ? runPose.ru : runPose.pl) + L("» ДОСТИГНУТО", "” OSIĄGNIĘTE");
                runPose = null; return;
            }
            stageT = Time.time; stageLimit = 60f;
            foreach (var kv in runPose.stages[runStage].set)
            {
                Joint j = joints.Find(q => q.id == kv.Key);
                if (j == null) continue;
                Drive(j, kv.Value);
                if (j.tel != null) { stageLimit = Mathf.Max(stageLimit, j.tel.travel / Mathf.Max(0.005f, j.tel.speed) + 60f); continue; }
                // czas etapu z profilu (z ciężkim ładunkiem ramię jedzie wolno) + zapas
                float vm = Mathf.Max(0.01f, MaxRate(j)), am = MaxAcc(j);
                stageLimit = Mathf.Max(stageLimit, Mathf.Abs(Rem(j)) / vm + vm / am + 60f);
            }
            seqMsg = L("ЭТАП ", "ETAP ") + (runStage + 1) + "/" + runPose.stages.Count + " – " + (Ru ? runPose.ru : runPose.pl);
        }

        private void StopAll()
        {
            if (BerthActive) { berth = Berth.Off; }
            runPose = null;
            foreach (Joint j in joints) StopJoint(j);
            seqMsg = L("СТОП", "STOP");
        }

        private void Update()
        {
            Load();
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            if (v != builtFor || v.parts.Count != builtParts || Time.time - rebuildT > 5f) { rebuildT = Time.time; Build(v); }
            if (rearm > 0)
            {
                // przezbrajanie: czekam na pełne zwinięcie, potem rozwijam; koniec, gdy chwytak gotowy (albo już coś złapał)
                var a = ArmAnim(); string gst = grapple != null ? grapple.state ?? "" : "";
                if (a == null || grapple == null) rearm = 0;
                else if (rearm == 1 && a.animTime < 0.01f && !a.IsMoving()) { rearm = 2; a.Toggle(); }
                else if (rearm == 2 && (gst == "Ready" || gst.StartsWith("Grappled"))) rearm = 0;
            }
            if (joints.Count == 0) return;
            string gsNow = grapple != null ? grapple.state ?? "" : "";
            bool newShip = v != stiffFor || v.parts.Count != stiffParts;
            if (gsNow != lastGrapState || newShip)
            {
                lastGrapState = gsNow; stiffFor = v; stiffParts = v.parts.Count; loadT = -1f; UpdateLoad();
                if (newShip || gsNow.StartsWith("Grappled")) Stiffen();
            }
            UpdateLoad();
            CheckPower(v);
            Telemetry(v);
            if (BerthActive)
            {
                try { BerthTick(); }
                catch (Exception e) { Debug.LogException(e); BerthFail("ОШИБКА ПРОГРАММЫ", "BŁĄD PROGRAMU"); }
                return;
            }

            // Ręczne ◄ ►: cel daleko w kierunku ruchu, po puszczeniu płynne hamowanie. Ruch prowadzi profil – tylko przeguby,
            // którymi steruje pulpit (sekwencje KAL-1000 zostają nietknięte).
            float dt = Time.deltaTime;
            foreach (Joint j in joints)
            {
                if (j.tel != null)
                {
                    // teleskop: trzymany ◄ – skracanie do końca, ► – wysuw do długości zbudowanej; puszczony – hamuje (profil w module)
                    if (j.hold != 0) { runPose = null; if (!j.held || j.tel.locked) Drive(j, j.hold < 0 ? -j.tel.travel : 0f); j.held = true; j.hold = 0; }
                    else if (j.held) { j.held = false; StopJoint(j); }
                    continue;
                }
                if (j.servo == null) continue;
                if (j.hold != 0)
                {
                    runPose = null;
                    if (!j.drv || Mathf.Sign(Rem(j)) != j.hold || !j.held) Drive(j, (j.drv ? j.cmd : Cur(j.servo)) + j.hold * 170f);
                    else j.goal = Clamp(j.servo, j.cmd + j.hold * 170f);
                    j.held = true; j.hold = 0;
                }
                else if (j.held) { j.held = false; StopJoint(j); }
                if (j.drv) Profile(j, dt);
                AutoLock(j, dt);
            }

            if (runPose != null)
            {
                bool done = true;
                foreach (var kv in runPose.stages[runStage].set)
                {
                    Joint j = joints.Find(q => q.id == kv.Key);
                    if (j == null) continue;
                    if (j.tel != null) { if (j.tel.Moving || Mathf.Abs(j.tel.Commanded - Mathf.Clamp(kv.Value, -j.tel.travel, 0f)) > 0.005f) done = false; }
                    else if (j.servo != null && Math.Abs(Mathf.DeltaAngle(Cur(j.servo), Clamp(j.servo, kv.Value))) > 0.5f) done = false;
                }
                if (done) NextStage();
                else if (Time.time - stageT > stageLimit)
                {
                    seqMsg = L("ЭТАП НЕ ВЫПОЛНЕН ЗА ", "ETAP NIE SKOŃCZYŁ SIĘ W ") + Mathf.CeilToInt(stageLimit) + L(" С – СТОП", " S – STOP");
                    runPose = null; foreach (Joint j in joints) StopJoint(j);
                }
            }
        }

        private void LateUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!P.Show || v == null || joints.Count == 0 || grapple == null || grapple.nodeTransform == null) return;
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            Transform nt = grapple.nodeTransform;
            Vector3 pos = camTf != null ? camTf.position : nt.position - nt.forward * 0.1f;
            // odległość do najbliższego obiektu na osi chwytaka (bez samego chwytaka)
            hitDist = double.NaN;
            try
            {
                int n = Physics.RaycastNonAlloc(nt.position, nt.forward, rayHits, 50f, 1 << 0 | 1 << 15 | 1 << 19);
                for (int i = 0; i < n; i++)
                {
                    RaycastHit h = rayHits[i];
                    Part hp = h.collider != null ? h.collider.GetComponentInParent<Part>() : null;
                    if (hp == grapple.part) continue;
                    if (double.IsNaN(hitDist) || h.distance < hitDist) hitDist = h.distance;
                }
            }
            catch { }
            if (tvOn)
            {
                if (tv == null) tv = new TvFeed((int)TvW, (int)TvH) { Near = 0.02f };
                tv.Fov = Fovs[zoom];
                tv.Render(pos, nt.forward, nt.up);
            }
        }

        // ------------------------------------------------------------------ GUI

        private const float GroupsY = 144f;
        private float GroupH { get { return Math.Max(308f, 40f + joints.Count * 36f + 110f); } }
        // 5 rzędów przegubów obrotowych mieści się nad linią pokrętła (y 196…366 < 376); teleskop (1 szt.) ma własne pole obok pokrętła prędkości
        private bool UseArt { get { int r = 0, t = 0; foreach (Joint j in joints) { if (j.tel != null) t++; else r++; } return r <= 5 && t <= 1 && poses.Count <= 2 && PanelArt.Ok; } }
        // licznik: kąt [°] albo dla teleskopu wysuw w cm (ujemny = krócej); obok wartość zadana
        private static string RowValue(Joint j) { return Mathf.Clamp(Mathf.Round(j.tel != null ? Pos(j) * 100f : Cur(j.servo)), -999f, 999f).ToString("+000;-000", Inv); }
        private static string RowTarget(Joint j) { return j.tel != null ? (j.tel.target * 100f).ToString("+0;-0", Inv) : j.servo.targetAngle.ToString("+0;-0", Inv); }
        private float WinH { get { return UseArt ? 574f : GroupsY + GroupH + 10f + 64f + 10f; } }

        private void OnGUI()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!P.Show || v == null || joints.Count == 0) return;
            if (P.Minimized) return;                     // 1.71: zwinięte do paska (WindowTray)
            if (Hud.Hidden && !BalancerSettings.TelemetryOnF2) return;
            TelemetryWindow.EnsureSkin();
            if (!styled) MakeStyles();
            P.Moved(GUI.Window(WindowId, P.Place(W, WinH), DrawWindow, "", sWin));
        }

        private void MakeStyles()
        {
            styled = true;
            sWin = new GUIStyle();
            sBtn = SovietSkin.Style(10, SovietSkin.DrumText, TextAnchor.MiddleCenter);
            sBtn.normal.background = SovietSkin.Button; sBtn.hover.background = SovietSkin.Button;
            sBtn.active.background = SovietSkin.ButtonOn; sBtn.border = new RectOffset(3, 3, 3, 3);
            sTv = SovietSkin.Style(11, SovietSkin.Phosphor, TextAnchor.MiddleLeft);
            sTvC = SovietSkin.Style(10, SovietSkin.Phosphor, TextAnchor.MiddleCenter);
            sTvR = SovietSkin.Style(11, SovietSkin.Phosphor, TextAnchor.MiddleRight);
        }

        private void DrawWindow(int id)
        {
            if (!UseArt) { DrawWindowFallback(id); return; }
            PanelArt.Sprite("bg_arm", new Rect(0, 0, W, 574));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim;
            ModuleAnimateGeneric arm = ArmAnim();
            string st = grapple != null ? grapple.state ?? "" : "";
            bool caught = st.StartsWith("Grappled");
            // 1.61: po puszczeniu stock chwytak stoi w „Disengage” (nie łapie, dopóki nie odjedzie o minDistanceToReEngage) –
            // dźwignia pokazuje wtedy „rozbrojony”, a jej przestawienie robi pełny cykl rozbrój → uzbrój (przezbrojenie)
            bool disengaged = st.StartsWith("Disengage");
            bool armed = arm == null || (arm.animTime > 0.99f && !disengaged) || rearm > 0;
            bool loose = caught && grapple.IsLoose();
            bool allLocked = AllLocked();
            if (Ap28Skin.Rock(new Rect(672, 2, 16, 14), "X", false)) Show = false;
            LangButton(new Rect(642, 2, 26, 14));

            // ---- ПОЛОЖЕНИЕ
            for (int i = 0; i < poses.Count; i++)
            {
                float cx = 20 + 160f / poses.Count * (i + 0.5f);
                PanelArt.Lamp(new Vector2(cx, 52), 16, "amber", runPose == poses[i]);
                if (PanelArt.RoundButton(new Vector2(cx, 88), 34)) StartPose(poses[i]);
                PanelArt.Text(cx, 120, (Ru ? poses[i].ru : poses[i].pl).ToUpperInvariant(), 9, PanelArt.Ink, 1, 1.4f);
            }
            // ---- СТОП
            if (PanelArt.RoundButton(new Vector2(225, 88), 40, true)) StopAll();
            // ---- СХВАТ
            bool na = PanelArt.Lever(new Vector2(306, 90), armed, grapple != null && arm != null && !caught);
            if (na != armed && arm != null)
            {
                if (disengaged && na) { rearm = 1; arm.Toggle(); }
                else { rearm = 0; arm.Toggle(); }
            }
            PanelArt.Lamp(new Vector2(370, 80), 24, "green", caught);
            if (PanelArt.RoundButton(new Vector2(430, 90), 30, false, caught))
            {
                if (st.Contains("same vessel")) grapple.ReleaseSameVessel(); else grapple.Release();
            }
            // ---- ШАРНИР
            bool nl = PanelArt.Lever(new Vector2(515, 90), loose, caught);
            if (nl != loose) { if (nl) grapple.SetLoose(); else grapple.LockPivot(); }
            // ---- ЗАМКИ
            bool nz = PanelArt.Lever(new Vector2(603, 90), allLocked);
            if (nz != allLocked) { runPose = null; foreach (Joint j in joints) if (nz) Lock(j); else UserUnlock(j); }
            PanelArt.Lamp(new Vector2(657, 80), 16, "amber", allLocked);

            // ---- КАМЕРА СХВАТА
            Rect tvr = new Rect(34, 193, 282, 180);
            TvScreen.Image(tvr, tv, tvOn && grapple != null);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, tvr.width, tvr.height);
            TvScreen.Reticle(lr, Fovs[zoom], GD, sTvC);
            PanelArt.Text(8, 12, "КАМЕРА СХВАТА", 10, G);
            PanelArt.Text(lr.width - 8, 12, "Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " М"), 11, G, 2);
            if (grapple == null) PanelArt.Text(lr.width / 2, lr.height / 2 + 26, "НЕТ СХВАТА", 11, GD, 1);
            else if (!tvOn || tv == null || !tv.Ok) PanelArt.Text(lr.width - 8, lr.height - 12, tv != null && tv.Error != null ? "ТВ: " + tv.Error : "ТВ ОТКЛ", 10, GD, 2);
            GUI.EndGroup();
            PanelArt.Sprite("glass_tv2", tvr);
            int z2 = PanelArt.Knob(new Vector2(120, 428), 16, 2, zoom);
            if (z2 != zoom) { zoom = z2; Save(); }
            tvOn = PanelArt.Lever(new Vector2(250, 428), tvOn);

            // ---- ЗВЕНЬЯ
            float gx = 350; int row = 0;
            for (int i = 0; i < joints.Count; i++)
            {
                Joint j = joints[i];
                if (j.tel != null) { TelArt(j); continue; }
                if (j.servo == null) continue;
                float y = 196 + row++ * 36;
                PanelArt.Text(gx + 14, y + 13, (Ru ? j.ru : j.pl).ToUpperInvariant(), 10, PanelArt.Ink, 0, 1.2f);
                PanelArt.Counter(gx + 106, y, RowValue(j), false);
                PanelArt.Text(gx + 210, y + 13, RowTarget(j), 11, PanelArt.Amber, 2);
                if (Ap28Skin.Rock(new Rect(gx + 216, y + 4, 22, 18), "◄", true)) j.hold = -1;
                if (Ap28Skin.Rock(new Rect(gx + 240, y + 4, 22, 18), "■", false)) { runPose = null; StopJoint(j); }
                if (Ap28Skin.Rock(new Rect(gx + 264, y + 4, 22, 18), "►", true)) j.hold = 1;
                bool locked = IsLocked(j);
                if (PanelArt.Lamp(new Vector2(gx + 308, y + 13), 16, "amber", locked, true))
                { if (locked) UserUnlock(j); else { runPose = null; Lock(j); } }
            }
            int ns = PanelArt.Knob(new Vector2(520, 432), 16, 3, speed);
            if (ns != speed) { speed = ns; Save(); }

            // ---- wyświetlacz
            string l1 = PowerLine() ?? (string.IsNullOrEmpty(seqMsg) ? L("ГОТОВ К РАБОТЕ", "GOTOWY DO PRACY") : seqMsg);
            string gs = grapple == null ? L("НЕТ СХВАТА", "BRAK CHWYTAKA") : caught ? (loose ? L("ЗАХВАТ · СВОБОДНО", "CHWYCONY · LUŹNY") : L("ЗАХВАТ", "CHWYCONY")) : rearm > 0 ? L("ПЕРЕВЗВОД…", "PRZEZBRAJAM…") : disengaged ? L("ОТВЕДИ ИЛИ ВЗВЕДИ", "ODSUŃ LUB UZBRÓJ") : armed ? L("ВЗВЕДЁН", "UZBROJONY") : L("НЕ ВЗВЕДЁН", "ROZBROJONY");
            string l2 = L("СХВАТ ", "CHWYTAK ") + gs + "   Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " М") + "   " + L("ЗАМКИ ", "ZAMKI ") + (allLocked ? L("ВКЛ", "WŁ") : L("СНЯТЫ", "ZDJĘTE"));
            PanelArt.Status(new Rect(32, 510, 548, 44), l1.ToUpperInvariant(), l2.ToUpperInvariant());
            BerthButton(new Rect(588, 516, 80, 32));
            P.MinButton(W);                  // 1.71: zwinięcie do paska okien
            GUI.DragWindow(new Rect(0, 0, W, 12));
        }

        /// <summary>Teleskop na pulpicie (grafika): pole na prawo od pokrętła prędkości – nazwa, wysuw [cm], zadany, ◄ ■ ►, zamek.</summary>
        private void TelArt(Joint j)
        {
            PanelArt.Text(640, 390, (Ru ? j.ru : j.pl).ToUpperInvariant(), 10, PanelArt.Ink, 1, 1.2f);
            PanelArt.Counter(598, 400, RowValue(j), false);
            PanelArt.Text(688, 413, RowTarget(j), 11, PanelArt.Amber, 2);
            if (Ap28Skin.Rock(new Rect(592, 440, 22, 18), "◄", true)) j.hold = -1;
            if (Ap28Skin.Rock(new Rect(616, 440, 22, 18), "■", false)) { runPose = null; StopJoint(j); }
            if (Ap28Skin.Rock(new Rect(640, 440, 22, 18), "►", true)) j.hold = 1;
            bool locked = IsLocked(j);
            if (PanelArt.Lamp(new Vector2(676, 449), 16, "amber", locked, true))
            { if (locked) UserUnlock(j); else { runPose = null; Lock(j); } }
        }

        private void DrawWindowFallback(int id)
        {
            float H = WinH;
            An28Skin.Background(new Rect(0, 0, W, H));
            Color G = Ap28Skin.Phos, GD = Ap28Skin.PhosDim;
            ModuleAnimateGeneric arm = ArmAnim();
            string st = grapple != null ? grapple.state ?? "" : "";
            bool caught = st.StartsWith("Grappled");
            // 1.61: po puszczeniu stock chwytak stoi w „Disengage” (nie łapie, dopóki nie odjedzie o minDistanceToReEngage) –
            // dźwignia pokazuje wtedy „rozbrojony”, a jej przestawienie robi pełny cykl rozbrój → uzbrój (przezbrojenie)
            bool disengaged = st.StartsWith("Disengage");
            bool armed = arm == null || (arm.animTime > 0.99f && !disengaged) || rearm > 0;
            bool loose = caught && grapple.IsLoose();
            bool allLocked = AllLocked();

            // ---- płyta 1: sekcje jak w An-28 (АВТОТРИМ | ПИТАНИЕ | …): położenia, stop, chwytak, przegub, zamki
            An28Skin.Panel(new Rect(10, 10, 680, 124), null);
            if (Ap28Skin.Rock(new Rect(672, 4, 16, 14), "X", false)) Show = false;
            LangButton(new Rect(642, 4, 26, 14));
            float top = 20, bot = 126;
            // ПОЛОЖЕНИЕ: lampka nad każdym przyciskiem (świeci, gdy to położenie jest wykonywane)
            float secW = Math.Max(160f, poses.Count * 80f);
            An28Skin.Label(new Rect(20, top, secW, 14), L("ПОЛОЖЕНИЕ", "POŁOŻENIE"), 11);
            for (int i = 0; i < poses.Count; i++)
            {
                float cx = 20 + secW / poses.Count * (i + 0.5f);
                An28Skin.Lamp(new Vector2(cx, 50), 8, An28Skin.LampAmber, runPose == poses[i], null);
                if (An28Skin.RoundButton(new Vector2(cx, 84), 16, Ru ? poses[i].ru : poses[i].pl)) StartPose(poses[i]);
            }
            float x0 = 20 + secW;
            An28Skin.Divider(x0, top, bot);
            // СТОП
            An28Skin.Label(new Rect(x0, top, 90, 14), L("СТОП", "STOP"), 11);
            if (An28Skin.RoundButton(new Vector2(x0 + 45, 74), 20, null, new Color(0.55f, 0.12f, 0.08f))) StopAll();
            x0 += 90; An28Skin.Divider(x0, top, bot);
            // СХВАТ: przełącznik uzbrojenia + lampka ЗАХВАТ + przycisk РАСЦЕП
            An28Skin.Label(new Rect(x0, top, 200, 14), L("СХВАТ", "CHWYTAK"), 11);
            bool na = An28Skin.Toggle(new Vector2(x0 + 36, 78), armed, L("ВЗВЕД.", "UZBR."), L("СНЯТ", "ROZBR."), null, grapple != null && arm != null && !caught);
            if (na != armed && arm != null)
            {
                if (disengaged && na) { rearm = 1; arm.Toggle(); }
                else { rearm = 0; arm.Toggle(); }
            }
            An28Skin.Lamp(new Vector2(x0 + 100, 62), 11, An28Skin.LampGreen, caught, L("ЗАХВАТ", "CHWYT"));
            if (An28Skin.RoundButton(new Vector2(x0 + 160, 72), 15, L("РАСЦЕП", "PUŚĆ"), null, caught))
            {
                if (st.Contains("same vessel")) grapple.ReleaseSameVessel(); else grapple.Release();
            }
            x0 += 200; An28Skin.Divider(x0, top, bot);
            // ШАРНИР
            An28Skin.Label(new Rect(x0, top, 90, 14), L("ШАРНИР", "PRZEGUB"), 11);
            bool nl = An28Skin.Toggle(new Vector2(x0 + 45, 78), loose, L("СВОБОД.", "LUŹNY"), L("ЖЁСТКО", "SZTYWNY"), null, caught);
            if (nl != loose) { if (nl) grapple.SetLoose(); else grapple.LockPivot(); }
            x0 += 90; An28Skin.Divider(x0, top, bot);
            // ЗАМКИ
            float zw = 680 - (x0 - 10) - 6;
            An28Skin.Label(new Rect(x0, top, zw, 14), L("ЗАМКИ", "ZAMKI"), 11);
            bool nz = An28Skin.Toggle(new Vector2(x0 + zw * 0.35f, 78), allLocked, L("ВКЛ", "WŁ"), L("ОТКЛ", "WYŁ"));
            if (nz != allLocked) { runPose = null; foreach (Joint j in joints) if (nz) Lock(j); else UserUnlock(j); }
            An28Skin.Lamp(new Vector2(x0 + zw * 0.78f, 62), 9, An28Skin.LampAmber, allLocked, null);

            // ---- płyta 2: kamera chwytaka
            float gh = GroupH;
            An28Skin.Panel(new Rect(10, GroupsY, 330, gh), L("КАМЕРА СХВАТА", "KAMERA CHWYTAKA"), true);
            Rect tvr = new Rect(31, GroupsY + 30, TvW, TvH);
            TvScreen.Tube(tvr, tv, tvOn && grapple != null);
            GUI.BeginGroup(tvr);
            Rect lr = new Rect(0, 0, TvW, TvH);
            TvScreen.Reticle(lr, Fovs[zoom], GD, sTvC);
            sTv.normal.textColor = G; sTvR.normal.textColor = G;
            GUI.Label(new Rect(TvW - 160, 5, 152, 14), "Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " м"), sTvR);
            if (grapple == null) { sTvC.normal.textColor = GD; GUI.Label(new Rect(0, TvH / 2 + 20, TvW, 14), L("НЕТ СХВАТА", "BRAK CHWYTAKA"), sTvC); }
            else if (!tvOn || tv == null || !tv.Ok) { sTvR.normal.textColor = GD; GUI.Label(new Rect(TvW - 168, TvH - 18, 160, 14), tv != null && tv.Error != null ? "ТВ: " + tv.Error : L("ТВ ВЫКЛ", "TV WYŁ."), sTvR); }
            GUI.EndGroup();
            float ky = tvr.yMax + 50;
            int z2 = An28Skin.Knob(new Vector2(120, ky), 18, new[] { "60°", "25°" }, zoom, L("ПОЛЕ ЗРЕНИЯ", "POLE WIDZENIA"));
            if (z2 != zoom) { zoom = z2; Save(); }
            bool nt = An28Skin.Toggle(new Vector2(250, ky - 2), tvOn, L("ВКЛ", "WŁ"), L("ОТКЛ", "WYŁ"), "ТВ");
            if (nt != tvOn) tvOn = nt;

            // ---- płyta 3: przeguby + pokrętło prędkości
            float gx = 350, gw = 340;
            An28Skin.Panel(new Rect(gx, GroupsY, gw, gh), L("ЗВЕНЬЯ · УГОЛ / ЗАДАН.", "PRZEGUBY · KĄT / ZADANY"), true);
            GUIStyle sn = Ap28Skin.Text(10, An28Skin.Ink, TextAnchor.MiddleLeft);
            GUIStyle stg = Ap28Skin.Text(11, Ap28Skin.StatusText, TextAnchor.MiddleRight, true);
            for (int i = 0; i < joints.Count; i++)
            {
                Joint j = joints[i];
                if (j.servo == null && j.tel == null) continue;
                float y = GroupsY + 36 + i * 36;
                GUI.Label(new Rect(gx + 14, y + 4, 92, 20), Ru ? j.ru : j.pl, sn);
                Ap28Skin.Counter(gx + 106, y, RowValue(j), 12f, 20f);
                GUI.Label(new Rect(gx + 168, y + 4, 42, 20), RowTarget(j), stg);
                if (Ap28Skin.Rock(new Rect(gx + 216, y + 5, 22, 18), "◄", true)) j.hold = -1;
                if (Ap28Skin.Rock(new Rect(gx + 240, y + 5, 22, 18), "■", false)) { runPose = null; StopJoint(j); }
                if (Ap28Skin.Rock(new Rect(gx + 264, y + 5, 22, 18), "►", true)) j.hold = 1;
                bool locked = IsLocked(j);
                if (An28Skin.Lamp(new Vector2(gx + 308, y + 14), 8, An28Skin.LampAmber, locked, null, true))
                { if (locked) UserUnlock(j); else { runPose = null; Lock(j); } }
            }
            float sy = GroupsY + gh - 58;
            An28Skin.HDivider(gx + 14, gx + gw - 14, sy - 56);
            int ns = An28Skin.Knob(new Vector2(gx + gw / 2, sy), 18, new[] { "2", "10", "30" }, speed, L("СКОРОСТЬ ПРИВОДОВ, °/С", "PRĘDKOŚĆ NAPĘDÓW, °/S"));
            if (ns != speed) { speed = ns; Save(); }

            // ---- płyta 4: bursztynowy wyświetlacz stanu
            float py = GroupsY + gh + 10;
            An28Skin.Panel(new Rect(10, py, 680, 64), null);
            string l1 = PowerLine() ?? (string.IsNullOrEmpty(seqMsg) ? L("ГОТОВ К РАБОТЕ", "GOTOWY DO PRACY") : seqMsg);
            string gs = grapple == null ? L("НЕТ СХВАТА", "BRAK CHWYTAKA") : caught ? (loose ? L("ЗАХВАТ · СВОБОДНО", "CHWYCONY · LUŹNY") : L("ЗАХВАТ", "CHWYCONY")) : rearm > 0 ? L("ПЕРЕВЗВОД…", "PRZEZBRAJAM…") : disengaged ? L("ОТВЕДИ ИЛИ ВЗВЕДИ", "ODSUŃ LUB UZBRÓJ") : armed ? L("ВЗВЕДЁН", "UZBROJONY") : L("НЕ ВЗВЕДЁН", "ROZBROJONY");
            string l2 = L("СХВАТ ", "CHWYTAK ") + gs + "   Д " + (double.IsNaN(hitDist) ? "—" : hitDist.ToString("0.00", Inv) + " М") + "   " + L("ЗАМКИ ", "ZAMKI ") + (allLocked ? L("ВКЛ", "WŁ") : L("СНЯТЫ", "ZDJĘTE"));
            Ap28Skin.Status(new Rect(26, py + 10, 560, 44), (l1 + "\n" + l2).ToUpperInvariant());
            BerthButton(new Rect(594, py + 16, 82, 32));
            P.MinButton(W);                  // 1.71: zwinięcie do paska okien
            GUI.DragWindow(new Rect(0, 0, W, 10));
        }

        // ------------------------------------------------------------------ ПРИЧАЛ (berthing)
        // Złapany obiekt ma port; statek (poza ramieniem i obiektem) ma wolny port tego samego typu, zwrócony w stronę obiektu.
        // Ramię Burana: obrót barku + 3 przeguby w jednej płaszczyźnie (4 stopnie swobody) – port obiektu da się ustawić w osi
        // portu statku, gdy oś portu obiektu leży w płaszczyźnie ramienia (sprawdzone na geometrii z ENERGIA_BURAN MANIPULATOR:
        // przy odchyleniu do 8° błąd osi < 1,3°, a port łapie przy 3,6°). Sterowanie: tłumione najmniejsze kwadraty (DLS) na
        // rzeczywistych osiach i punktach przegubów z gry, co klatkę mały krok kąta zadanego – bez modelu ramienia w kodzie.
        private void BerthSubtree(Part p, HashSet<Part> set) { set.Add(p); foreach (Part c in p.children) BerthSubtree(c, set); }

        // Drzewo części po złapaniu bywa odwrócone (przy chwytaniu cięższego obiektu korzeniem zostaje obiekt, a ramię i statek
        // wiszą pod nim), więc strony połączenia chwytaka liczone są po sąsiadach w drzewie, nie po children.
        private static IEnumerable<Part> Nbrs(Part p) { if (p.parent != null) yield return p.parent; foreach (Part c in p.children) yield return c; }

        /// <summary>Części osiągalne z start bez przechodzenia przez block.</summary>
        private static HashSet<Part> Side(Part start, Part block)
        {
            var set = new HashSet<Part> { start }; var q = new Queue<Part>(); q.Enqueue(start);
            while (q.Count > 0) foreach (Part n in Nbrs(q.Dequeue())) if (n != block && set.Add(n)) q.Enqueue(n);
            return set;
        }

        /// <summary>Złapany obiekt (wszystkie jego części) – strona połączenia chwytaka bez ramienia; pusty, gdy nic nie złapane.</summary>
        private HashSet<Part> GrabbedParts()
        {
            var obj = new HashSet<Part>();
            string gs = grapple != null ? grapple.state ?? "" : "";
            if (grapple == null || !gs.StartsWith("Grappled") || joints.Count == 0) return obj;
            Part end = grapple.part, last = joints[joints.Count - 1].part;
            foreach (Part n in Nbrs(end))
            {
                HashSet<Part> side = Side(n, end);
                if (!side.Contains(last)) obj.UnionWith(side);
            }
            return obj;
        }

        /// <summary>Części ramienia od pierwszego przegubu do chwytaka (ścieżka w drzewie).</summary>
        private List<Part> ArmPath()
        {
            var path = new List<Part>();
            if (joints.Count == 0 || joints[0].part == null || grapple == null) return path;
            var up = new List<Part>(); for (Part q = joints[0].part; q != null; q = q.parent) up.Add(q);
            var down = new List<Part>(); Part lca = null;
            for (Part q = grapple.part; q != null; q = q.parent) { if (up.Contains(q)) { lca = q; break; } down.Add(q); }
            if (lca == null) return path;
            foreach (Part q in up) { path.Add(q); if (q == lca) break; }
            down.Reverse(); path.AddRange(down);
            return path;
        }

        private static bool PortReady(ModuleDockingNode d) { return d != null && d.nodeTransform != null && (d.state ?? "").StartsWith("Ready"); }

        private static bool SameType(ModuleDockingNode a, ModuleDockingNode b)
        {
            if (a.nodeTypes != null && b.nodeTypes != null) foreach (string t in a.nodeTypes) if (b.nodeTypes.Contains(t)) return true;
            return a.nodeType == b.nodeType;
        }

        private void StartBerth()
        {
            berth = Berth.Off;
            string st = grapple != null ? grapple.state ?? "" : "";
            if (grapple == null || !st.StartsWith("Grappled")) { seqMsg = L("ПРИЧАЛ: НЕТ ЗАХВАТА", "DOKUJ: NIC NIE ZŁAPANE"); return; }
            Vessel v = grapple.vessel;
            HashSet<Part> obj = GrabbedParts();
            if (obj.Count == 0) { seqMsg = L("ПРИЧАЛ: ОБЪЕКТ НЕ ПРИСТЫКОВАН К СХВАТУ", "DOKUJ: OBIEKT NIE WISI NA CHWYTAKU"); return; }
            var arm = new HashSet<Part>();
            foreach (Joint j in joints) if (j.part != null) arm.Add(j.part);
            arm.Add(grapple.part);
            ModuleDockingNode bo = null, bt = null; double best = double.MaxValue;
            foreach (Part po in obj)
                foreach (ModuleDockingNode a in po.FindModulesImplementing<ModuleDockingNode>())
                {
                    if (!PortReady(a)) continue;
                    foreach (Part pt in v.parts)
                    {
                        if (obj.Contains(pt) || arm.Contains(pt)) continue;
                        foreach (ModuleDockingNode b in pt.FindModulesImplementing<ModuleDockingNode>())
                        {
                            if (!PortReady(b) || !SameType(a, b)) continue;
                            float face = Vector3.Angle(a.nodeTransform.forward, -b.nodeTransform.forward);
                            if (face > 60f) continue;            // porty mają być zwrócone do siebie
                            double score = face / 10.0 + Vector3.Distance(a.nodeTransform.position, b.nodeTransform.position);
                            if (score < best) { best = score; bo = a; bt = b; }
                        }
                    }
                }
            if (bo == null) { seqMsg = L("ПРИЧАЛ: НЕТ ПАРЫ ПОРТОВ (ТИП / НАПРАВЛЕНИЕ)", "DOKUJ: BRAK PARY PORTÓW (TYP / ZWRÓCENIE)"); return; }
            bObj = bo; bTgt = bt;
            foreach (Joint j in joints)
            {
                if (j.tel != null) { j.tel.SetLocked(false); j.held = false; continue; }
                if (j.servo == null) continue;
                Unlock(j);
                j.drv = false; j.vel = 0;
                j.servo.traverseVelocity = Mathf.Clamp(MaxRate(j) * 1.5f + 0.5f, 1f, 3f);
                j.servo.hingeDamping = 60f;   // opóźnienie serwa 0,18 s (= 0,3 s × hingeDamping/100) – pętla dokowania sprawdzona do 0,3 s
                j.bSign = j.servo.inverted ? -1f : 1f;
                j.bLast = Cur(j.servo); j.bHasRel = false;
                GameObject mo = j.servo.MovingObject(), bo2 = j.servo.BaseObject();
                if (mo != null && bo2 != null) { j.bRel0 = Quaternion.Inverse(bo2.transform.rotation) * mo.transform.rotation; j.bHasRel = true; }
            }
            runPose = null;
            Debug.Log("[RSSBalancer] ПРИЧАЛ: port obiektu " + bObj.part.partInfo.name + " → port statku " + bTgt.part.partInfo.name + ", odległość " + Vector3.Distance(bObj.nodeTransform.position, bTgt.nodeTransform.position).ToString("F2", Inv) + " m, przeguby " + joints.Count);
            berthLog = 0; berthStill = 0; berthBadT = 0;
            if (!PlanBerth()) return;
            berth = Berth.Move; berthT = Time.time;
            seqMsg = L("ПРИЧАЛ: ВЫВОД К ПОРТУ ", "DOKUJ: DOJAZD DO PORTU ") + bTgt.part.partInfo.title.ToUpperInvariant();
        }

        // ------------------------------------------------------------------ ПРИЧАЛ: plan ruchu (1.61)
        // Prosta w przestrzeni zadań (port po linii do celu i oś obracana równocześnie) prowadzi ramię 5-osiowe w miejsca, gdzie
        // nie umie dalej (symulacja na geometrii z zapisu: od 15° wychylenia osi utyka 8 cm od punktu zadanego). Dlatego:
        // 1) model kinematyczny z bieżących osi i punktów przegubów (zgodny z zapisem gry do 2 cm), IK punktu 1 m nad portem z wielu
        //    punktów startowych, wybór rozwiązania o najmniejszym ruchu, przy którym port po drodze nie schodzi niżej niż na
        //    starcie/celu (nie nurkuje do ładowni); 2) zsynchronizowany ruch przegubów do tego położenia; 3) dopiero potem pętla
        //    zamknięta: dopasowanie i podejście po osi.
        private Vector3d[] mPiv, mAx; private Vector3d mE0, mF0; private double[] mAng0; private int mN;
        // 1.63: przeguby przesuwne (teleskop) w modelu: mAx = kierunek wysuwu, q w metrach, zakres mLo…mHi (wartość bezwzględna)
        private bool[] mPri; private double[] mLo, mHi; private Joint[] mJs;
        private const double TelDeg = 20.0;          // w ocenie planu 1 m teleskopu „kosztuje” jak 20° obrotu

        private static Vector3d Rot(Vector3d v, Vector3d a, double ang)   // Rodrigues, a jednostkowy
        {
            double c = Math.Cos(ang), s = Math.Sin(ang);
            return v * c + Vector3d.Cross(a, v) * s + a * (Vector3d.Dot(a, v) * (1 - c));
        }

        private void ModelFK(double[] q, Vector3d[] piv, Vector3d[] ax, out Vector3d e, out Vector3d f)
        {
            for (int i = 0; i < mN; i++) { piv[i] = mPiv[i]; ax[i] = mAx[i]; }
            e = mE0; f = mF0;
            for (int i = 0; i < mN; i++)
            {
                Vector3d a = ax[i], p = piv[i]; double t = q[i];
                if (mPri[i]) { for (int j = i + 1; j < mN; j++) piv[j] += a * t; e += a * t; continue; }   // wysuw: przesunięcie dalszej części
                for (int j = i + 1; j < mN; j++) { piv[j] = p + Rot(piv[j] - p, a, t); ax[j] = Rot(ax[j], a, t); }
                e = p + Rot(e - p, a, t); f = Rot(f, a, t);
            }
        }

        /// <summary>DLS na modelu: kąty (przyrosty od bieżących) dla końca w tgtP i osi portu w tgtD.</summary>
        private double[] ModelIK(double[] seed, Vector3d tgtP, Vector3d tgtD, out double resP, out double resA)
        {
            int n = mN; var q = (double[])seed.Clone(); var piv = new Vector3d[n]; var ax = new Vector3d[n]; Vector3d e, f;
            var J = new double[6, n]; var A = new double[n, n]; var b = new double[n]; var E = new double[6];
            for (int it = 0; it < 300; it++)
            {
                ModelFK(q, piv, ax, out e, out f);
                Vector3d ep = tgtP - e, er = Vector3d.Cross(f, tgtD);
                if (ep.magnitude < 0.002 && er.magnitude < 0.001) break;
                for (int i = 0; i < n; i++)
                {
                    Vector3d c = Vector3d.Cross(ax[i], e - piv[i]), r = (ax[i] - f * Vector3d.Dot(ax[i], f)) * 3.0;   // obrót wokół osi portu nie zmienia osi
                    if (mPri[i]) { c = ax[i]; r = Vector3d.zero; }
                    J[0, i] = c.x; J[1, i] = c.y; J[2, i] = c.z; J[3, i] = r.x; J[4, i] = r.y; J[5, i] = r.z;
                }
                E[0] = ep.x; E[1] = ep.y; E[2] = ep.z; E[3] = er.x * 3; E[4] = er.y * 3; E[5] = er.z * 3;
                for (int i = 0; i < n; i++)
                {
                    for (int k = 0; k < n; k++) { double sum = 0; for (int r = 0; r < 6; r++) sum += J[r, i] * J[r, k]; A[i, k] = sum + (i == k ? 0.09 : 0); }
                    double sb = 0; for (int r = 0; r < 6; r++) sb += J[r, i] * E[r]; b[i] = sb;
                }
                double[] dq = Solve(A, b);
                if (dq == null) break;
                for (int i = 0; i < n; i++)
                {
                    if (mPri[i]) { double v = mAng0[i] + q[i] + Math.Max(-0.05, Math.Min(0.05, dq[i])); q[i] = Math.Max(mLo[i], Math.Min(mHi[i], v)) - mAng0[i]; continue; }
                    double a = mAng0[i] + (q[i] + Math.Max(-0.05, Math.Min(0.05, dq[i]))) * Mathf.Rad2Deg;
                    a = Math.Max(-177.0, Math.Min(177.0, a));
                    q[i] = (a - mAng0[i]) * Mathf.Deg2Rad;
                }
            }
            ModelFK(q, piv, ax, out e, out f);
            resP = (tgtP - e).magnitude; resA = Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(f, tgtD)))) * Mathf.Rad2Deg;
            return q;
        }

        private bool PlanBerth()
        {
            mN = 0; foreach (Joint j in joints) if (j.servo != null || j.tel != null && j.tel.Ready) mN++;
            mPiv = new Vector3d[mN]; mAx = new Vector3d[mN]; mAng0 = new double[mN]; mPri = new bool[mN]; mLo = new double[mN]; mHi = new double[mN];
            var js = new Joint[mN]; mJs = js; int k = 0;
            foreach (Joint j in joints)
            {
                if (j.tel != null)
                {
                    if (!j.tel.Ready) continue;
                    mPri[k] = true; mPiv[k] = j.part.transform.position; mAx[k] = ((Vector3d)j.tel.AxisWorld).normalized;
                    mAng0[k] = j.tel.Commanded; mLo[k] = -j.tel.travel; mHi[k] = 0; js[k++] = j;
                    continue;
                }
                if (j.servo == null) continue;
                GameObject mo = j.servo.MovingObject();
                mPiv[k] = mo != null ? mo.transform.position : j.part.transform.position;
                mAx[k] = ((Vector3d)JointAxis(j)).normalized; mAng0[k] = Cur(j.servo); js[k++] = j;
            }
            Transform to = bObj.nodeTransform, tt = bTgt.nodeTransform;
            mE0 = to.position; mF0 = ((Vector3d)to.forward).normalized;
            Vector3d n = ((Vector3d)tt.forward).normalized, T0 = tt.position, tgtP = T0 + n * BerthPre, tgtD = -n;
            double h0 = Vector3d.Dot(mE0 - T0, n), hLim = Math.Min(h0, BerthPre) - 0.3;
            var rnd = new System.Random(7);
            double[] best = null; double bestScore = double.MaxValue, bestA = 0, bestP = 0; int found = 0;
            var piv = new Vector3d[mN]; var ax = new Vector3d[mN];
            for (int sd = 0; sd < 41; sd++)
            {
                var seed = new double[mN];
                for (int i = 0; i < mN; i++)
                {
                    if (mPri[i]) { seed[i] = sd == 0 ? 0 : mLo[i] + rnd.NextDouble() * (mHi[i] - mLo[i]) - mAng0[i]; continue; }
                    if (sd == 0) seed[i] = 0;
                    else if (sd <= 20) { double u1 = 1.0 - rnd.NextDouble(), u2 = rnd.NextDouble(); seed[i] = 35.0 * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2) * Mathf.Deg2Rad; }
                    else seed[i] = ((rnd.NextDouble() * 340 - 170) - mAng0[i]) * Mathf.Deg2Rad;
                }
                double rp, ra; double[] q = ModelIK(seed, tgtP, tgtD, out rp, out ra);
                if (rp > 0.01 || ra > 3.5) continue;            // 4 osie: oś do 3,5° (port łapie przy 3,6°, luźny przegub domknie)
                // port nie nurkuje: prosta w przestrzeni przegubów, 40 próbek
                bool dive = false; Vector3d e, f;
                for (int s2 = 1; s2 <= 40 && !dive; s2++)
                {
                    var qs = new double[mN]; for (int i = 0; i < mN; i++) qs[i] = q[i] * s2 / 40.0;
                    ModelFK(qs, piv, ax, out e, out f);
                    if (Vector3d.Dot(e - T0, n) < hLim) dive = true;
                }
                if (dive) continue;
                found++;
                double travel = 0; for (int i = 0; i < mN; i++) travel = Math.Max(travel, Math.Abs(q[i]) * (mPri[i] ? TelDeg : Mathf.Rad2Deg));
                double score = travel + (ra > 0.5 ? 1000 + ra * 100 : 0);
                if (score < bestScore) { bestScore = score; best = q; bestA = ra; bestP = rp; }
            }
            if (best == null)
            {
                Debug.Log("[RSSBalancer] ПРИЧАЛ: plan – brak położenia ramienia 1 m nad portem (wysokość portu " + h0.ToString("F2", Inv) + " m)");
                if (mN < 5) BerthFail("НЕТ ПОЛОЖЕНИЯ: ОСЬ ПОРТА ВНЕ ПЛОСКОСТИ РУКИ – ПЕРЕХВАТИТЬ", "BRAK POŁOŻENIA: OŚ PORTU POZA PŁASZCZYZNĄ RAMIENIA – ZŁAP INACZEJ");
                else BerthFail("НЕТ ПОЛОЖЕНИЯ РУКИ НАД ПОРТОМ – ПОДВЕСТИ ИНАЧЕ", "RAMIĘ NIE SIĘGNIE NAD PORT – PODPROWADŹ INACZEJ");
                return false;
            }
            mvStart = new float[mN]; mvDelta = new float[mN]; float maxD = 0;
            var sb2 = new System.Text.StringBuilder();
            for (int i = 0; i < mN; i++)
            {
                mvStart[i] = (float)mAng0[i]; mvDelta[i] = (float)(best[i] * (mPri[i] ? 1.0 : Mathf.Rad2Deg));
                maxD = Mathf.Max(maxD, Mathf.Abs(mvDelta[i]) * (mPri[i] ? (float)TelDeg : 1f));
                sb2.Append(js[i].id).Append(' ').Append(mAng0[i].ToString(mPri[i] ? "F2" : "F1", Inv)).Append("→").Append((mAng0[i] + mvDelta[i]).ToString(mPri[i] ? "F2" : "F1", Inv)).Append(mPri[i] ? " m  " : "  ");
            }
            mvS = 0; mvV = 0; mvT = Time.time; mvLimit = 60f + maxD / 0.3f; mvSettle = -1f;
            Debug.Log("[RSSBalancer] ПРИЧАЛ: plan z " + found + " rozwiązań, ruch maks. " + maxD.ToString("F0", Inv) + "°, oś " + bestA.ToString("F2", Inv) + "°, " + (bestP * 100).ToString("F1", Inv) + " cm: " + sb2);
            return true;
        }

        /// <summary>Zsynchronizowany ruch przegubów do położenia z planu (wspólny parametr s z rozbiegiem i hamowaniem).</summary>
        private void BerthMove()
        {
            float dt = Time.deltaTime, sRate = float.MaxValue, sAcc = float.MaxValue;
            for (int i = 0; i < mN; i++)
            {
                Joint j = mJs[i];
                float d = Mathf.Abs(mvDelta[i]);
                if (d < (mPri[i] ? 0.001f : 0.01f)) continue;
                if (mPri[i]) { sRate = Mathf.Min(sRate, j.tel.speed / d); sAcc = Mathf.Min(sAcc, j.tel.accel / d); }
                else { sRate = Mathf.Min(sRate, MaxRate(j) / d); sAcc = Mathf.Min(sAcc, MaxAcc(j) / d); }
            }
            if (sRate == float.MaxValue) { sRate = 1; sAcc = 1; }
            float rem = 1f - mvS, vdes = Mathf.Min(sRate, Mathf.Sqrt(2f * sAcc * rem));
            mvV = Mathf.MoveTowards(mvV, vdes, sAcc * dt);
            mvS = Mathf.Min(1f, mvS + mvV * dt);
            bool arrived = mvS >= 1f;
            for (int i = 0; i < mN; i++)
            {
                Joint j = mJs[i];
                float tgt = mvStart[i] + mvDelta[i] * mvS;
                if (mPri[i])
                {
                    j.tel.SetTarget(tgt);
                    if (j.tel.Moving || Mathf.Abs(j.tel.Commanded - (mvStart[i] + mvDelta[i])) > 0.005f) arrived = false;
                    continue;
                }
                float tv = Mathf.Clamp(Mathf.Abs(mvDelta[i]) * mvV * 1.5f + 0.5f, 1f, 30f);
                if (Mathf.Abs(j.servo.traverseVelocity - tv) > 0.05f) j.servo.traverseVelocity = tv;
                SetTarget(j, tgt);
                if (Mathf.Abs(Mathf.DeltaAngle(Cur(j.servo), mvStart[i] + mvDelta[i])) > 0.5f) arrived = false;
            }
            if (arrived)
            {
                // 1.63: uspokojenie przed pętlą zamkniętą – koniec ramienia ma stać (< 1°/s, < 2 cm/s) przez 1,5 s, najwyżej 30 s.
                // Test 22.12: dopasowanie ruszyło, gdy obrót chwytaka jeszcze bujał się ±2,5° z ładunkiem 4 t, i pętla to rozhuśtała.
                if (mvSettle < 0) { mvSettle = Time.time; mvCalm = 0; seqMsg = L("ПРИЧАЛ: УСПОКОЕНИЕ", "DOKUJ: USPOKAJANIE"); }
                float w, v; EndMotion(out w, out v);
                mvCalm = w < 1f && v < 0.02f ? mvCalm + dt : 0;
                if (mvCalm < 1.5f && Time.time - mvSettle < 30f) return;
                foreach (Joint j in joints) if (j.servo != null) j.servo.traverseVelocity = Mathf.Clamp(MaxRate(j) * 1.5f + 0.5f, 1f, 3f);
                for (int i = 0; i < mN; i++) mJs[i].bc = mPri[i] ? mJs[i].tel.Commanded : Cur(mJs[i].servo);
                cmdPos = bObj.nodeTransform.position; cmdDir = bObj.nodeTransform.forward;
                fPos = fPos2 = fCmd = fCmd2 = cmdPos; fDir = fDir2 = fCD = fCD2 = cmdDir;
                berth = Berth.Align; berthT = Time.time; berthBest = float.MaxValue; berthBestT = Time.time; berthStill = 0;
                seqMsg = L("ПРИЧАЛ: ВЫРАВНИВАНИЕ", "DOKUJ: DOPASOWANIE");
                Debug.Log("[RSSBalancer] ПРИЧАЛ: położenie z planu osiągnięte po " + (mvSettle - mvT).ToString("F0", Inv) + " s, uspokojenie " + (Time.time - mvSettle).ToString("F1", Inv) + " s (koniec " + w.ToString("F2", Inv) + "°/s, " + v.ToString("F3", Inv) + " m/s) – dopasowanie i podejście");
            }
            else if (Time.time - mvT > mvLimit) BerthFail("РУКА НЕ ДОШЛА ДО ПОЛОЖЕНИЯ", "RAMIĘ NIE DOSZŁO DO POŁOŻENIA");
            else if (Time.time - berthLog > 5f)
            {
                berthLog = Time.time;
                Debug.Log("[RSSBalancer] ПРИЧАЛ Move: " + (mvS * 100).ToString("F0", Inv) + "%, port " + Vector3.Distance(bObj.nodeTransform.position, bTgt.nodeTransform.position).ToString("F2", Inv) + " m od celu");
            }
        }

        /// <summary>Ruch końca ramienia względem statku: prędkość kątowa [°/s] i liniowa [m/s] części chwytaka.</summary>
        private void EndMotion(out float w, out float v)
        {
            w = v = 0;
            Vessel vs = FlightGlobals.ActiveVessel;
            Rigidbody root = vs != null && vs.rootPart != null ? vs.rootPart.rb : null;
            Part end = grapple != null ? grapple.part : null;
            if (end == null || end.rb == null || root == null) return;
            w = (end.rb.angularVelocity - root.angularVelocity).magnitude * Mathf.Rad2Deg;
            v = (end.rb.GetPointVelocity(end.transform.position) - root.GetPointVelocity(end.transform.position)).magnitude;
        }

        /// <summary>Przełącznik języka pulpitu: pokazuje język, na który przełączy.</summary>
        private static void LangButton(Rect r)
        {
            if (Ap28Skin.Rock(r, Ru ? "PL" : "RU", false)) { lang = Ru ? "pl" : "ru"; Save(); }
        }

        private void BerthButton(Rect r)
        {
            bool on = BerthActive;
            string st = grapple != null ? grapple.state ?? "" : "";
            bool can = on || st.StartsWith("Grappled");
            GUI.enabled = can;
            if (Ap28Skin.Rock(r, on ? L("СТОП ПРИЧ.", "STOP DOK.") : L("ПРИЧАЛ", "DOKUJ"), false))
            { if (on) { berth = Berth.Off; StopAll(); seqMsg = L("ПРИЧАЛ ОСТАНОВЛЕН", "DOKOWANIE ZATRZYMANE"); } else StartBerth(); }
            GUI.enabled = true;
        }

        private void BerthFail(string ru, string pl)
        {
            berth = Berth.Failed; seqMsg = L("ПРИЧАЛ: ", "DOKUJ: ") + L(ru, pl);
            foreach (Joint j in joints) { if (j.servo != null) SetTarget(j, Cur(j.servo)); else if (j.tel != null) j.tel.Stop(); }
            Debug.Log("[RSSBalancer] ПРИЧАЛ przerwany: " + pl);
        }

        /// <summary>Kierunek osi przegubu w świecie (dodatni kąt serwa) – z modułu; znak sprawdzany pomiarem obrotu.</summary>
        private Vector3 JointAxis(Joint j)
        {
            GameObject mo = j.servo.MovingObject();
            Vector3 ax = (mo != null ? mo.transform : j.part.transform).TransformDirection(j.servo.GetMainAxis()).normalized;
            // pomiar: obrót ruchomej części względem podstawy od startu ↔ zmiana kąta serwa
            float d = Mathf.DeltaAngle(j.bLast, Cur(j.servo));
            GameObject bo = j.servo.BaseObject();
            if (Mathf.Abs(d) > 4f && mo != null && bo != null && j.bHasRel)
            {
                Quaternion dr = Quaternion.Inverse(j.bRel0) * (Quaternion.Inverse(bo.transform.rotation) * mo.transform.rotation);
                float ang; Vector3 lax; dr.ToAngleAxis(out ang, out lax);
                if (ang > 180f) { ang -= 360f; }
                Vector3 wax = bo.transform.TransformDirection(lax);
                float meas = ang * Mathf.Sign(Vector3.Dot(wax, ax));
                float sgn = Mathf.Sign(meas) == Mathf.Sign(d) ? 1f : -1f;
                if (Mathf.Abs(meas) > 2f && sgn != j.bSign) { Debug.Log("[RSSBalancer] ПРИЧАЛ: znak przegubu " + j.id + " odwrócony wg pomiaru"); j.bSign = sgn; }
                j.bLast = Cur(j.servo); j.bRel0 = Quaternion.Inverse(bo.transform.rotation) * mo.transform.rotation;
            }
            return ax * j.bSign;
        }

        private void BerthTick()
        {
            if (bObj == null || bTgt == null || bObj.part == null || bTgt.part == null || grapple == null) { BerthFail("ПОТЕРЯН ПОРТ", "PORT ZNIKNĄŁ"); return; }
            string os = bObj.state ?? "", ts = bTgt.state ?? "", gs = grapple.state ?? "";
            if (os.StartsWith("Docked") || ts.StartsWith("Docked") || os.StartsWith("PreAttached"))
            {
                if (berth != Berth.Release) { berth = Berth.Release; berthT = Time.time; seqMsg = L("ПРИЧАЛ: СТЫКОВКА – РАСЦЕП", "DOKUJ: POŁĄCZONE – PUSZCZAM"); }
            }
            if (berth == Berth.Release)
            {
                foreach (Joint j in joints) if (j.servo != null) SetTarget(j, Cur(j.servo));
                if (Time.time - berthT > 2f && gs.StartsWith("Grappled"))
                { if (gs.Contains("same vessel")) grapple.ReleaseSameVessel(); else grapple.Release(); }
                if (!gs.StartsWith("Grappled")) { berth = Berth.Done; seqMsg = L("ПРИЧАЛ ВЫПОЛНЕН", "DOKOWANIE ZAKOŃCZONE"); Debug.Log("[RSSBalancer] ПРИЧАЛ: zadokowane, chwytak puszczony"); }
                return;
            }
            if (!gs.StartsWith("Grappled")) { BerthFail("ОБЪЕКТ ОТПУЩЕН", "OBIEKT PUSZCZONY"); return; }
            if (berth == Berth.Move) { BerthMove(); return; }

            Transform to = bObj.nodeTransform, tt = bTgt.nodeTransform;
            Vector3 n = tt.forward, e = to.position, f = to.forward;
            float dist = Vector3.Dot(e - tt.position, n);                       // wysokość nad portem statku, po jego osi
            Vector3 lat = (e - tt.position) - dist * n;                         // odchylenie w bok
            // cel etapu: punkt wyjściowy BerthPre nad portem, potem lico w lico
            Vector3 goal = berth == Berth.Align ? tt.position + n * BerthPre : tt.position;
            float vl = tipSpeed * LoadScale();                                  // z ciężkim ładunkiem wolniej
            float v = Mathf.Min(berth == Berth.Align ? BerthV1 : BerthV2, berth == Berth.Align ? vl : vl * 0.4f), dt = Time.deltaTime;
            // Smycz: punkt zadany idzie dalej tylko, gdy ramię za nim nadąża (≤ 3 cm / 4°; stoi przy 8 cm / 6° – oś do 4° poza
            // płaszczyzną ramienia jest dopuszczalna, port i tak złapie). Bez niej punkt uciekał wolnym lub niezasilonym serwom i dokowanie kończyło się „poza płaszczyzną” (test 05.12, log 09:37–09:41).
            float lead = (cmdPos - e).magnitude, leadA = Vector3.Angle(f, cmdDir);
            float kl = Mathf.Min(Mathf.Clamp01(1f - (lead - 0.03f) / 0.05f), Mathf.Clamp01(1f - (leadA - 4f) / 2f));
            Vector3 dp = goal - cmdPos; float sv = v * dt * kl;
            Vector3 pPrev = cmdPos, dPrev = cmdDir;
            cmdPos += dp.magnitude > sv ? dp.normalized * sv : dp;
            cmdDir = Vector3.RotateTowards(cmdDir, -n, BerthW * Mathf.Deg2Rad * dt * kl, 0f).normalized;

            // 1.63: pętla bez rozhuśtywania. Było: kąt zadany = zmierzony kąt + pełna poprawka co klatkę – przy kołyszącym się
            // ładunku pomiar bujał kąty zadane i pętla wzmacniała kołysanie (test 22.12: ROLL ±13°, koniec 37°/s, port 1 m w bok).
            // Teraz: kąty zadane całkowane z własnej wartości (bc), ruch punktu zadanego przeliczany wprost (sprzężenie w przód),
            // a błąd położenia z pomiaru odrabiany powoli (stała czasu BerthTc) po filtrze dwustopniowym BerthTf – tym samym filtrem
            // przechodzi punkt zadany, więc filtr nie udaje zaległości w ruchu. Symulacja (przegub ze sprężyną serwa, ładunek jako
            // drganie 1…4 rad/s, ζ 0,05, 0–80 % kołysania widoczne w kącie przegubu): stara pętla rozhuśtywała do 3 m, ta gasi do < 1 mm.
            float kf = Mathf.Clamp01(dt / BerthTf);
            fPos = Vector3.Lerp(fPos, e, kf); fPos2 = Vector3.Lerp(fPos2, fPos, kf);
            fDir = Vector3.Slerp(fDir, f, kf).normalized; fDir2 = Vector3.Slerp(fDir2, fDir, kf).normalized;
            fCmd = Vector3.Lerp(fCmd, cmdPos, kf); fCmd2 = Vector3.Lerp(fCmd2, fCmd, kf);
            fCD = Vector3.Slerp(fCD, cmdDir, kf).normalized; fCD2 = Vector3.Slerp(fCD2, fCD, kf).normalized;
            float g = Mathf.Clamp01(dt / BerthTc);
            Vector3 ep = (cmdPos - pPrev) + (fCmd2 - fPos2) * g;
            Vector3 er = (Vector3.Cross(dPrev, cmdDir) + Vector3.Cross(fDir2, fCD2) * g) * 3f;
            int m = mN; var J = new double[6, m];
            for (int k = 0; k < m; k++)
            {
                Joint j = mJs[k];
                if (mPri[k]) { Vector3 a = j.tel.AxisWorld; J[0, k] = a.x; J[1, k] = a.y; J[2, k] = a.z; continue; }
                GameObject mo = j.servo.MovingObject();
                Vector3 piv = mo != null ? mo.transform.position : j.part.transform.position, ax = JointAxis(j);
                Vector3 c = Vector3.Cross(ax, e - piv);
                J[0, k] = c.x; J[1, k] = c.y; J[2, k] = c.z; J[3, k] = ax.x * 3; J[4, k] = ax.y * 3; J[5, k] = ax.z * 3;
            }
            double[] E = { ep.x, ep.y, ep.z, er.x, er.y, er.z };
            double lam = 0.1; var A = new double[m, m]; var b = new double[m];
            for (int i = 0; i < m; i++)
            {
                for (int q = 0; q < m; q++) { double sum = 0; for (int r = 0; r < 6; r++) sum += J[r, i] * J[r, q]; A[i, q] = sum + (i == q ? lam * lam : 0); }
                double sb = 0; for (int r = 0; r < 6; r++) sb += J[r, i] * E[r]; b[i] = sb;
            }
            double[] dq = Solve(A, b);
            if (dq == null) { BerthFail("ОШИБКА РАСЧЁТА", "BŁĄD OBLICZEŃ"); return; }
            for (int i = 0; i < m; i++)
            {
                Joint j = mJs[i];
                if (mPri[i])
                {
                    float st = Mathf.Clamp((float)dq[i], -j.tel.speed * dt, j.tel.speed * dt);
                    j.bc = Mathf.Clamp(j.bc + st, -j.tel.travel, 0f);
                    j.bc = Mathf.Clamp(j.bc, j.tel.Commanded - 0.05f, j.tel.Commanded + 0.05f);   // bez nawijania: ≤ 5 cm przed modułem
                    j.tel.SetTarget(j.bc);
                    continue;
                }
                float step = Mathf.Clamp((float)(dq[i] * Mathf.Rad2Deg), -0.5f, 0.5f);
                float c0 = Cur(j.servo);
                j.bc = Clamp(j.servo, j.bc + step);                    // znak przegubu jest już w kolumnie jakobianu
                j.bc = Mathf.Clamp(j.bc, c0 - 3f, c0 + 3f);             // bez nawijania: kąt zadany ≤ 3° od rzeczywistego
                SetTarget(j, j.bc);
            }

            float posErr = (cmdPos - e).magnitude, angErr = Vector3.Angle(f, -n), cmdAng = Vector3.Angle(f, cmdDir);
            // Punkt wyjściowy osiągnięty. 4 przeguby nie zawsze ustawią oś dokładnie (port obiektu poza płaszczyzną ramienia):
            // do 4° – dalej (port łapie przy 3,6°, a luźny przegub chwytaka pozwala magnesowi dociągnąć), więcej – przerwij.
            bool atPre = berth == Berth.Align && (goal - cmdPos).magnitude < 0.01f && Vector3.Angle(cmdDir, -n) < 0.5f && posErr < 0.03f;
            if (atPre) berthStill += dt; else berthStill = 0;
            if (atPre && (angErr < 1.5f || berthStill > 8f))
            {
                if (angErr >= 4f) { BerthFail("ОСЬ ПОРТА ВНЕ ПЛОСКОСТИ РУКИ (" + angErr.ToString("F1", Inv) + "°) – ПЕРЕХВАТИТЬ", "OŚ PORTU POZA PŁASZCZYZNĄ RAMIENIA (" + angErr.ToString("F1", Inv) + "°) – ZŁAP INACZEJ"); return; }
                berth = Berth.Approach; berthT = Time.time; berthBest = float.MaxValue; berthBestT = Time.time; seqMsg = L("ПРИЧАЛ: ПОДХОД ПО ОСИ", "DOKUJ: PODEJŚCIE PO OSI") + (angErr >= 1.5f ? " (" + angErr.ToString("F1", Inv) + "°)" : "");
            }
            if (berth == Berth.Approach && dist < BerthLoose && !grapple.IsLoose())
            { grapple.SetLoose(); berth = Berth.Capture; seqMsg = L("ПРИЧАЛ: ЗАХВАТ ПОРТОМ", "DOKUJ: ŁAPANIE PORTEM"); }
            // Postęp: odległość końca od celu etapu + 5 cm za każdy stopień osi. Brak poprawy o 1 cm przez 30 s = ramię nie
            // dojdzie (poza zasięgiem albo oś portu poza płaszczyzną ramienia) – przerwij z przyczyną.
            float prog = (goal - e).magnitude + 0.05f * angErr;
            if (prog < berthBest - 0.01f) { berthBest = prog; berthBestT = Time.time; }
            if (berth != Berth.Capture && Time.time - berthBestT > 30f)
            {
                if (angErr > 4f) BerthFail("ОСЬ ПОРТА ВНЕ ПЛОСКОСТИ РУКИ – ПЕРЕХВАТИТЬ", "OŚ PORTU POZA PŁASZCZYZNĄ RAMIENIA – ZŁAP INACZEJ");
                else BerthFail("ВНЕ ДОСЯГАЕМОСТИ – ПОДВЕСТИ БЛИЖЕ К ПОРТУ", "POZA ZASIĘGIEM – PODPROWADŹ BLIŻEJ PORTU");
                return;
            }
            if (berth == Berth.Capture && Time.time - berthT > 120f) { BerthFail("ПОРТ НЕ ЗАХВАТИЛ ЗА 2 МИН", "PORT NIE ZŁAPAŁ W 2 MIN"); return; }
            if (Time.time - berthLog > 5f)
            {
                berthLog = Time.time;
                Debug.Log("[RSSBalancer] ПРИЧАЛ " + berth + ": nad portem " + dist.ToString("F2", Inv) + " m, w bok " + lat.magnitude.ToString("F2", Inv) + " m, oś " + angErr.ToString("F1", Inv) +
                          "°, błąd śledzenia " + posErr.ToString("F3", Inv) + " m / " + cmdAng.ToString("F1", Inv) + "°, porty " + os + " / " + ts);
            }
        }

        /// <summary>Układ m×m (eliminacja Gaussa z wyborem elementu głównego); null = osobliwy.</summary>
        private static double[] Solve(double[,] A, double[] b)
        {
            int n = b.Length; var M = (double[,])A.Clone(); var x = (double[])b.Clone();
            for (int c = 0; c < n; c++)
            {
                int p = c; for (int r = c + 1; r < n; r++) if (Math.Abs(M[r, c]) > Math.Abs(M[p, c])) p = r;
                if (Math.Abs(M[p, c]) < 1e-12) return null;
                if (p != c) { for (int q = 0; q < n; q++) { double t = M[c, q]; M[c, q] = M[p, q]; M[p, q] = t; } double tb = x[c]; x[c] = x[p]; x[p] = tb; }
                for (int r = c + 1; r < n; r++) { double fct = M[r, c] / M[c, c]; for (int q = c; q < n; q++) M[r, q] -= fct * M[c, q]; x[r] -= fct * x[c]; }
            }
            for (int r = n - 1; r >= 0; r--) { double sum = x[r]; for (int q = r + 1; q < n; q++) sum -= M[r, q] * x[q]; x[r] = sum / M[r, r]; }
            return x;
        }

        private bool AllLocked() { foreach (Joint j in joints) if ((j.servo != null || j.tel != null) && !IsLocked(j)) return false; return joints.Count > 0; }

        private ModuleAnimateGeneric ArmAnim()
        {
            if (grapple == null) return null;
            int k = grapple.deployAnimationController;
            if (k < 0 || k >= grapple.part.Modules.Count) return null;
            return grapple.part.Modules[k] as ModuleAnimateGeneric;
        }

    }
}
