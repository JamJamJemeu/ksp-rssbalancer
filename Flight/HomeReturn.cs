using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RSSBalancer
{
    /// <summary>
    /// 1.69: ДОМОЙ – powrót samolotu na wybrane lotnisko autopilotem samolotowym MechJeba, także gdy gracz przełączy się
    /// na inny statek (Tu-95KM po odczepieniu MiG-a-105). Kurs po ortodromie na środek pasa, przelot na bieżącej wysokości,
    /// zniżanie ~4° tak, by nad lotniskiem być na wysokości krążenia, potem krążenie w lewo wokół lotniska – aż gracz wróci
    /// na samolot i włączy ЗАХОД (albo АП / inny program). Statek musi zostać wczytany (PhysicsRangeExtender).
    /// Liczby z profilu samolotu: home.alt (wysokość krążenia nad pasem, domyślnie max(1000, pat.alt)), home.radius (promień
    /// krążenia [m], domyślnie z przechylenia), home.bank, home.speed (EAS km/h nad lotniskiem, domyślnie krąg), mj.airplane.*.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class HomeReturn : MonoBehaviour
    {
        public static HomeReturn Instance { get; private set; }
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private class Job
        {
            public Vessel v; public object ap; public Airports.Airport ap0; public VehicleProfile prof;
            public double cruiseAgl, orbitAgl, radius, bank, cruiseEas, orbitEas;
            public string phase = ""; public bool orbiting; public float nextLog;
            public Dictionary<string, double> saved = new Dictionary<string, double>();
            public VesselRanges.Situation oldFlying;
            public double clear;    // 1.71.3: wysokość korzenia nad najniższą częścią (do postawienia na pasie w tle)
        }

        /// <summary>Odległość korzenia od najniższego punktu statku w kierunku „brzucha” (samolot z SPH: transform.forward = w dół).</summary>
        private static double RootClearance(Vessel v)
        {
            try
            {
                Vector3 down = v.rootPart.transform.forward, root = v.rootPart.transform.position; double m = 0;
                foreach (Part p in v.parts)
                    foreach (Collider c in p.GetComponentsInChildren<Collider>())
                    {
                        if (c == null || !c.enabled || c.isTrigger) continue;
                        Bounds bb = c.bounds; Vector3 e = bb.extents;
                        double d = Vector3.Dot(bb.center - root, down) + Math.Abs(down.x) * e.x + Math.Abs(down.y) * e.y + Math.Abs(down.z) * e.z;
                        if (d > m) m = d;
                    }
                return Math.Max(1.0, Math.Min(15.0, m));
            }
            catch { return 3.0; }
        }

        /// <summary>1.71.3: stawia statek poza fizyką na środku pasu (wylądowany, nosem wzdłuż pasa). KSP trzyma statek wylądowany poza
        /// fizyką według szer./dług./wys. (VesselPrecalculate.SetLandedPosRot), a przy wczytaniu podnosi go co najmniej do terenu.</summary>
        private static string BackgroundLand(Vessel v, Airports.Airport a, double clear)
        {
            try
            {
                CelestialBody b = v.mainBody;
                double lat = a.Lat, lon = a.Lon, hdg = a.Heading * Math.PI / 180;
                double terrain = b.pqsController != null ? b.pqsController.GetSurfaceHeight(b.GetRelSurfaceNVector(lat, lon)) - b.Radius : a.alt;
                double alt = Math.Max(a.alt, terrain) + (clear > 0 ? clear : 3.0) + 0.5;
                Vector3d up = b.GetSurfaceNVector(lat, lon);
                Vector3d axis = b.transform.up;
                Vector3d north = (axis - Vector3d.Dot(axis, up) * up).normalized;
                Vector3d east = Vector3d.Cross(up, north);
                Vector3d dir = Math.Cos(hdg) * north + Math.Sin(hdg) * east;
                Quaternion world = Quaternion.LookRotation(-(Vector3)up, (Vector3)dir);
                v.Landed = true; v.Splashed = false; v.situation = Vessel.Situations.LANDED;
                v.latitude = lat; v.longitude = lon; v.altitude = alt;
                v.srfRelRotation = Quaternion.Inverse(b.bodyTransform.rotation) * world;
                v.SetPosition(b.GetWorldSurfacePosition(lat, lon, alt));
                v.SetRotation(world, false);
                if (v.orbitDriver != null) v.orbitDriver.SetOrbitMode(OrbitDriver.UpdateMode.IDLE);
                if (v.protoVessel != null)
                {
                    v.protoVessel.landed = true; v.protoVessel.splashed = false; v.protoVessel.situation = Vessel.Situations.LANDED;
                    v.protoVessel.latitude = lat; v.protoVessel.longitude = lon; v.protoVessel.altitude = alt; v.protoVessel.rotation = v.srfRelRotation;
                }
                return "poza zasięgiem fizyki – powrót w tle: postawiony na pasie " + a.name + " (" + lat.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                       lon.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + ", h " + alt.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m, kurs " + a.Heading.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "°)";
            }
            catch (Exception e) { FlightLogger.Event("ДОМОЙ: powrót w tle nieudany – " + e.Message); return null; }
        }

        public const float HomeRange = 100000f;   // [m] – zasięg wczytania samolotu wracającego (jak PhysicsRangeExtender, tylko dla niego)

        /// <summary>1.69: samolot wracający zostaje wczytany i „w fizyce” do 100 km od statku gracza – inaczej po odlocie MiG-a
        /// gra go rozładuje (w atmosferze zwykle niszczy) i MechJeb przestanie nim sterować.</summary>
        private static void Ranges(Job j, bool on)
        {
            try
            {
                if (on)
                {
                    j.oldFlying = j.v.vesselRanges.flying;
                    j.v.vesselRanges.flying = new VesselRanges.Situation(HomeRange - 5000f, HomeRange, HomeRange + 2000f, HomeRange - 6000f);
                }
                else if (j.oldFlying != null && j.v != null) j.v.vesselRanges.flying = j.oldFlying;
            }
            catch (Exception e) { Debug.Log("[RSSBalancer] ДОМОЙ zasięg: " + e.Message); }
        }

        /// <summary>Najbliższy inny wczytany statek z kabiną albo sondą (np. odczepiony MiG-105) – do przełączenia. 1.69.1: bez
        /// wymogu „IsControllable” (statek bez prądu/załogi też się liczy, sterowalne mają pierwszeństwo), do 25 km, z opisem
        /// odrzuconych w dzienniku – 25.12 przełączenie nie nastąpiło.</summary>
        public static Vessel NearestOther(Vessel v, double maxM, out string diag)
        {
            uint mid = v.rootPart != null ? v.rootPart.missionID : 0;
            Vessel best = null; int bestScore = -1; double bd = double.MaxValue;
            var notes = new List<string>();
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
            {
                if (o == null || o == v) continue;
                double d = Vector3d.Distance(o.CoMD, v.CoMD);
                string tag = o.vesselName + " " + d.ToString("0", Inv) + " m " + o.vesselType;
                if (o.vesselType == VesselType.Debris || o.vesselType == VesselType.EVA || o.vesselType == VesselType.Flag || o.vesselType == VesselType.SpaceObject)
                { notes.Add(tag + " – pominięty (typ)"); continue; }
                bool cmd = o.parts.Exists(p => p.FindModuleImplementing<ModuleCommand>() != null);
                if (!cmd) { notes.Add(tag + " – pominięty (brak kabiny/sondy)"); continue; }
                bool same = mid != 0 && o.parts.Exists(p => p.missionID == mid);
                bool fresh = Recent(o);
                if (d > maxM && !(same && fresh)) { notes.Add(tag + " – za daleko"); continue; }   // świeżo odczepiony z tego startu: każda odległość (wczytany)
                int score = (same && fresh ? 4 : 0) + (same ? 2 : 0) + (o.IsControllable ? 1 : 0);
                notes.Add(tag + (same ? ", ten sam start" : "") + (fresh ? ", odczepiony przed chwilą" : "") + (o.IsControllable ? ", sterowalny" : ", niesterowalny"));
                if (score > bestScore || (score == bestScore && d < bd)) { bestScore = score; bd = d; best = o; }
            }
            diag = notes.Count == 0 ? "brak innych wczytanych statków" : string.Join("; ", notes.ToArray());
            return best;
        }

        // przełączenie poza OnGUI (w Update), z ponowieniem – samo ForceSetActiveVessel z okna mogło nie zadziałać
        private Vessel switchTo; private float switchT; private int switchTries;

        /// <summary>1.71: program uruchamiany na statku, na który przełączono (rakieta po zwolnieniu z nosiciela).</summary>
        public string AfterSwitchProgram;

        private void StartAfterSwitch()
        {
            string name = AfterSwitchProgram; AfterSwitchProgram = null;
            if (string.IsNullOrEmpty(name)) return;
            FlightProgramRunner run = FlightProgramRunner.Instance;
            FlightPrograms.Program p = FlightPrograms.Programs.Find(x => string.Equals(x.name.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (p == null) p = FlightPrograms.Programs.Find(x => x.name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
            if (run == null || p == null) { FlightLogger.Event("Po przełączeniu: nie ma programu „" + name + "”"); ScreenMessages.PostScreenMessage("Nie znalazłem programu „" + name + "” – uruchom go sam", 8f, ScreenMessageStyle.UPPER_CENTER, Color.yellow); return; }
            run.Begin(p);
            FlightLogger.Event("Po przełączeniu: uruchomiony program „" + p.name + "”");
        }

        public void RequestSwitch(Vessel target)
        {
            switchTo = target; switchT = Time.realtimeSinceStartup + 0.05f; switchTries = 0;
        }

        private void Update()
        {
            if (switchTo == null) return;
            // 1.71.2: wynik przełączenia sprawdzany w każdej klatce (było: dopiero po 1 s – lot 26.12 20:02: od zwolnienia do startu
            // programu rakiety 1,7 s, rakieta bez sterowania); ponowienie nadal co 1 s
            if (FlightGlobals.ActiveVessel == switchTo)
            {
                FlightLogger.Event("ДОМОЙ: przełączono na " + switchTo.vesselName);
                switchTo = null;
                StartAfterSwitch();
                return;
            }
            if (Time.realtimeSinceStartup < switchT) return;
            if (!switchTo.loaded || switchTo.state == Vessel.State.DEAD || switchTries >= 4)
            {
                AfterSwitchProgram = null;
                ScreenMessages.PostScreenMessage("ДОМОЙ: nie udało się przełączyć na " + switchTo.vesselName + " – użyj klawisza ] lub [", 8f, ScreenMessageStyle.UPPER_CENTER, Color.yellow);
                FlightLogger.Event("ДОМОЙ: przełączenie na " + switchTo.vesselName + " nieudane (prób " + switchTries + ", wczytany " + switchTo.loaded + ")");
                switchTo = null; return;
            }
            switchTries++;
            try
            {
                if (switchTries == 1) FlightGlobals.ForceSetActiveVessel(switchTo);
                else FlightGlobals.SetActiveVessel(switchTo);
            }
            catch (Exception e) { FlightLogger.Event("ДОМОЙ: przełączenie – wyjątek " + e.Message); }
            switchT = Time.realtimeSinceStartup + 1f;
        }

        /// <summary>Statek, który wraca (dla przycisku w oknie innego statku – przełączenie z powrotem).</summary>
        public Vessel FirstVessel { get { return jobs.Count > 0 ? jobs[0].v : null; } }
        private readonly List<Job> jobs = new List<Job>();

        // 1.69.1: statki odczepione w ostatnich 2 min (GSR 25.12: rakieta z MiG-iem odleciała > 5 km w 10 s i nie została wybrana)
        private static readonly List<KeyValuePair<Vessel, float>> recent = new List<KeyValuePair<Vessel, float>>();
        private void OnVesselCreate(Vessel v) { if (v != null) { recent.RemoveAll(k => k.Key == null || Time.realtimeSinceStartup - k.Value > 120f); recent.Add(new KeyValuePair<Vessel, float>(v, Time.realtimeSinceStartup)); } }
        private static bool Recent(Vessel o) { return recent.Exists(k => k.Key == o && Time.realtimeSinceStartup - k.Value < 120f); }

        private void Awake() { Instance = this; GameEvents.onVesselCreate.Add(OnVesselCreate); }
        private void OnDestroy() { GameEvents.onVesselCreate.Remove(OnVesselCreate); foreach (Job j in jobs.ToArray()) Release(j, "koniec sceny", false); if (Instance == this) Instance = null; }

        public bool Active(Vessel v) { return v != null && jobs.Exists(j => j.v == v); }
        public bool AnyActive { get { return jobs.Count > 0; } }
        public bool OwnsAp(object ap) { return ap != null && jobs.Exists(j => ReferenceEquals(j.ap, ap)); }
        public string Status(Vessel v)
        {
            Job j = jobs.Find(x => x.v == v);
            if (j != null) return j.phase;
            if (jobs.Count > 0) return jobs[0].v.vesselName + ": " + jobs[0].phase;
            return "";
        }

        /// <summary>Uruchamia powrót dla statku. Zwraca komunikat błędu albo "".</summary>
        public string Begin(Vessel v, Airports.Airport a)
        {
            if (v == null) return "brak statku";
            if (a == null) return "WYBIERZ LOTNISKO";
            if (v.LandedOrSplashed) return "SAMOLOT NA ZIEMI";
            object ap = FlightProgramRunner.AirplaneOf(v);
            if (ap == null) return "BRAK AUTOPILOTA MECHJEB";
            Stop(v, "", false);
            VehicleProfile vp = VehicleProfile.Resolve(VehicleProfile.Selected ?? VehicleProfile.Detect(v), v) ?? VehicleProfile.ForVessel(v);
            Job j = new Job { v = v, ap = ap, ap0 = a, prof = vp };
            double rwyAlt = a.alt;
            double patAlt = NodeD(vp, "pat.alt", 500), patBank = NodeD(vp, "pat.bank", 25);
            j.orbitAgl = NodeD(vp, "home.alt", Math.Max(1000, patAlt));
            j.cruiseAgl = Math.Max(j.orbitAgl, v.altitude - rwyAlt);
            j.bank = NodeD(vp, "home.bank", patBank);
            double vSt = vp.StallEas(v.totalMass);
            j.orbitEas = NodeD(vp, "home.speed", vp.patSpeedK * vSt * 3.6) / 3.6;
            j.cruiseEas = Math.Max(j.orbitEas, Math.Sqrt(2 * v.dynamicPressurekPa * 1000 / 1.225));
            double tas = j.orbitEas * Math.Sqrt(1.225 / Rho(v, rwyAlt + j.orbitAgl));
            j.radius = NodeD(vp, "home.radius", Math.Max(3000, 1.5 * tas * tas / (9.81 * Math.Tan(j.bank * Math.PI / 180))));
            FlightProgramRunner.UserCall(ap, this, true);
            Gains(j, true);
            FlightProgramRunner.SetF(ap, "RollLimit", j.bank + 5); FlightProgramRunner.SetF(ap, "BankAngle", j.bank);
            FlightProgramRunner.SetF(ap, "PitchUpLimit", 15.0); FlightProgramRunner.SetF(ap, "PitchDownLimit", 10.0);
            FlightProgramRunner.SetF(ap, "VertSpeedTarget", 10.0);
            FlightProgramRunner.SetF(ap, "AltitudeTarget", rwyAlt + j.cruiseAgl);
            FlightProgramRunner.Call(ap, "EnableAltitudeHold");
            FlightProgramRunner.Call(ap, "EnableHeadingHold");
            FlightProgramRunner.Call(ap, "EnableSpeedHold");
            jobs.Add(j);
            Ranges(j, true);
            Step(j);
            FlightLogger.Event("ДОМОЙ: " + v.vesselName + " → " + a.name + ", " + (Dist(j) / 1000).ToString("0", Inv) + " km, przelot " + j.cruiseAgl.ToString("0", Inv) +
                               " m, krążenie " + j.orbitAgl.ToString("0", Inv) + " m nad pasem, promień " + (j.radius / 1000).ToString("0.0", Inv) + " km, " + (j.orbitEas * 3.6).ToString("0", Inv) + " km/h");
            return "";
        }

        /// <summary>Kończy powrót (program, АП, przycisk). disableHolds: wyłączyć trzymanie MechJeba.</summary>
        public void Stop(Vessel v, string why, bool disableHolds = true)
        {
            Job j = jobs.Find(x => x.v == v);
            if (j != null) Release(j, why, disableHolds);
        }

        private void Release(Job j, string why, bool disableHolds)
        {
            jobs.Remove(j);
            Ranges(j, false);
            try
            {
                if (disableHolds && j.ap != null)
                {
                    FlightProgramRunner.Call(j.ap, "DisableHeadingHold");
                    FlightProgramRunner.Call(j.ap, "DisableAltitudeHold");
                    FlightProgramRunner.Call(j.ap, "DisableSpeedHold");
                }
                Gains(j, false);
                if (j.ap != null) FlightProgramRunner.UserCall(j.ap, this, false);
            }
            catch (Exception e) { Debug.Log("[RSSBalancer] ДОМОЙ: " + e.Message); }
            if (why.Length > 0) FlightLogger.Event("ДОМОЙ: " + (j.v != null ? j.v.vesselName : "?") + " – koniec (" + why + ")");
        }

        /// <summary>Nastawy MechJeba z profilu (mj.airplane.*) na czas powrotu – samolot nie jest wtedy aktywny, więc nie
        /// robi tego FlapsControl.</summary>
        private static void Gains(Job j, bool on)
        {
            if (j.ap == null || j.prof == null) return;
            if (on)
                foreach (KeyValuePair<string, string> kv in j.prof.mjAirplane)
                {
                    double want; if (!double.TryParse(kv.Value, NumberStyles.Float, Inv, out want)) continue;
                    double cur = FlightProgramRunner.GetD(j.ap, kv.Key); if (double.IsNaN(cur)) continue;
                    if (!j.saved.ContainsKey(kv.Key)) j.saved[kv.Key] = cur;
                    FlightProgramRunner.SetF(j.ap, kv.Key, want);
                }
            else foreach (KeyValuePair<string, double> kv in j.saved) FlightProgramRunner.SetF(j.ap, kv.Key, kv.Value);
        }

        private static double NodeD(VehicleProfile vp, string key, double def)
        {
            string s = vp != null && vp.node != null ? vp.node.GetValue(key) : null;
            if (s == null) return def;
            int c = s.IndexOf("//"); if (c >= 0) s = s.Substring(0, c);
            double d; return double.TryParse(s.Trim(), NumberStyles.Float, Inv, out d) ? d : def;
        }

        private static double Rho(Vessel v, double alt) { return 1.225 * Math.Exp(-alt / 8500.0); }

        private static double Dist(Job j) { return Airports.GreatCircleM(j.v.latitude, j.v.longitude, j.ap0.Lat, j.ap0.Lon); }

        private static double Bearing(double la1, double lo1, double la2, double lo2)
        {
            double f1 = la1 * Math.PI / 180, f2 = la2 * Math.PI / 180, dl = (lo2 - lo1) * Math.PI / 180;
            double y = Math.Sin(dl) * Math.Cos(f2), x = Math.Cos(f1) * Math.Sin(f2) - Math.Sin(f1) * Math.Cos(f2) * Math.Cos(dl);
            return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        }

        private void FixedUpdate()
        {
            for (int i = jobs.Count - 1; i >= 0; i--)
            {
                Job j = jobs[i];
                if (j.v == null || j.v.state == Vessel.State.DEAD) { Release(j, "statek zniszczony", false); continue; }
                if (j.clear <= 0 && j.v.loaded && !j.v.packed) j.clear = RootClearance(j.v);
                if (!j.v.loaded || (j.v.packed && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel != j.v &&
                    (j.v.GetWorldPos3D() - FlightGlobals.ActiveVessel.GetWorldPos3D()).magnitude > 20000))
                {
                    // 1.71.3: powrót „w tle” – poza zasięgiem fizyki KSP usuwa statek w atmosferze, gdy ciśnienie > 1 kPa (lot 27.12 03:05:
                    // GSR z dwiema osobami zginął 50 s po wyjściu z zasięgu). Wylądowanego nie usuwa – stawiam go na pasie lotniska ДОМОЙ.
                    string bg = j.ap0 != null && !j.v.LandedOrSplashed && j.v.mainBody == FlightGlobals.GetHomeBody() ? BackgroundLand(j.v, j.ap0, j.clear) : null;
                    if (bg == null)
                    {
                        Release(j, "statek poza zasięgiem fizyki – zwiększ zasięg w PhysicsRangeExtender", false);
                        ScreenMessages.PostScreenMessage("ДОМОЙ: " + j.v.vesselName + " poza zasięgiem – autopilot przerwany", 8f, ScreenMessageStyle.UPPER_CENTER, Color.red);
                    }
                    else
                    {
                        Release(j, bg, false);
                        ScreenMessages.PostScreenMessage("ДОМОЙ: " + j.v.vesselName + " poza zasięgiem fizyki – wrócił w tle: stoi na pasie " + j.ap0.name, 10f, ScreenMessageStyle.UPPER_CENTER, Color.green);
                    }
                    continue;
                }
                if (j.v.LandedOrSplashed) { Release(j, "samolot na ziemi", true); continue; }
                object ap = FlightProgramRunner.AirplaneOf(j.v);
                if (ap == null) { Release(j, "brak MechJeba", false); continue; }
                if (!ReferenceEquals(ap, j.ap)) { j.ap = ap; FlightProgramRunner.UserCall(ap, this, true); }
                Step(j);
            }
        }

        private static double MathMod(double a, double m) { return ((a % m) + m) % m; }

        /// <summary>Jeden krok: kurs, wysokość i prędkość dla MechJeba.</summary>
        private void Step(Job j)
        {
            Vessel v = j.v; Airports.Airport a = j.ap0;
            double d = Dist(j), brg = Bearing(v.latitude, v.longitude, a.Lat, a.Lon);
            double rwyAlt = a.alt, hdg, altT, easT;
            if (!j.orbiting && d < j.radius * 1.2)
            {
                j.orbiting = true;
                FlightLogger.Event("ДОМОЙ: " + v.vesselName + " nad " + a.name + " – krążenie (promień " + (j.radius / 1000).ToString("0.0", Inv) + " km, " + j.orbitAgl.ToString("0", Inv) + " m) – przełącz się i włącz ЗАХОД");
                ScreenMessages.PostScreenMessage("ДОМОЙ: " + v.vesselName + " krąży nad " + a.name + " – przełącz się i włącz ЗАХОД", 10f, ScreenMessageStyle.UPPER_CENTER, Color.green);
            }
            if (j.orbiting)
            {
                // krążenie w lewo: środek po lewej (kurs = namiar na środek + 90°), poprawka do promienia ±60°
                double e = Math.Max(-60, Math.Min(60, (d - j.radius) / j.radius * 90));
                hdg = MathMod(brg + 90 - e, 360);
                altT = rwyAlt + j.orbitAgl; easT = j.orbitEas;
                j.phase = "KRĄŻENIE " + (d / 1000).ToString("0.0", Inv) + " KM OD LOTNISKA, H " + (v.altitude - rwyAlt).ToString("0", Inv) + " M";
            }
            else
            {
                hdg = brg;
                // zniżanie ~4°: wysokość nad pasem rośnie z odległością od okręgu krążenia, najwyżej przelotowa
                double over = Math.Max(0, d - j.radius) * Math.Tan(4 * Math.PI / 180);
                altT = rwyAlt + Math.Min(j.cruiseAgl, j.orbitAgl + over);
                // prędkość: przelotowa daleko, w ostatnich ~20 km do prędkości krążenia
                double k = Math.Max(0, Math.Min(1, (d - j.radius - 5000) / 15000));
                easT = j.orbitEas + (j.cruiseEas - j.orbitEas) * k;
                j.phase = "LOT DO " + a.name.ToUpperInvariant() + " " + (d / 1000).ToString("0", Inv) + " KM, KURS " + hdg.ToString("000", Inv) + ", H " + (v.altitude - rwyAlt).ToString("0", Inv) + " M";
            }
            FlightProgramRunner.SetF(j.ap, "HeadingTarget", hdg);
            FlightProgramRunner.SetF(j.ap, "AltitudeTarget", altT);
            FlightProgramRunner.SetF(j.ap, "SpeedTarget", easT * Math.Sqrt(1.225 / Math.Max(0.05, v.atmDensity)));
            if (!FlightProgramRunner.GetB(j.ap, "HeadingHoldEnabled")) FlightProgramRunner.Call(j.ap, "EnableHeadingHold");
            if (!FlightProgramRunner.GetB(j.ap, "AltitudeHoldEnabled")) FlightProgramRunner.Call(j.ap, "EnableAltitudeHold");
            if (!FlightProgramRunner.GetB(j.ap, "SpeedHoldEnabled")) FlightProgramRunner.Call(j.ap, "EnableSpeedHold");
            if (Time.time > j.nextLog)
            {
                Gains(j, true);                        // po przełączeniu statku FlapsControl oddaje swoje nastawy – nasze wracają
                if (v.packed && v != FlightGlobals.ActiveVessel) FlightLogger.Event("ДОМОЙ: " + v.vesselName + " „na szynach” (packed) – MechJeb nim nie steruje; zwiększ zasięg w PhysicsRangeExtender");
                j.nextLog = Time.time + 30;
                if (v != FlightGlobals.ActiveVessel) FlightLogger.Event("ДОМОЙ: " + v.vesselName + " – " + j.phase.ToLowerInvariant() + ", " + (Math.Sqrt(2 * v.dynamicPressurekPa * 1000 / 1.225) * 3.6).ToString("0", Inv) + " km/h");
            }
        }
    }
}
