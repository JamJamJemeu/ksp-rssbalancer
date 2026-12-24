using System; using RSSBalancer; using System.Collections.Generic;
class T {
  static FlapsCfg Cfg(){ var c=new FlapsCfg(); c.limits.Add(new double[]{30,350,15}); c.limits.Add(new double[]{15,400,0}); c.limits.Sort((x,y)=>y[0].CompareTo(x[0])); c.trimX=new double[]{0,15,30}; c.trimY=new double[]{-8,-2,3}; return c; }
  static int fails=0;
  static void Check(bool ok,string m){ Console.WriteLine((ok?"OK   ":"FAIL ")+m); if(!ok) fails++; }
  static void Main(){
    // --- scenariusz 1: start, wznoszenie, przelot, zrzut, podejście z programem, przyziemienie, dobieg
    var c=Cfg(); var L=new FlapsLogic(c); double t=0; var log=new List<string>();
    Func<double,double,double,double,bool,bool,bool,bool,double,double> S=(eas,agl,vs,thr,gnd,gear,prog,fin,m)=>{ var r=L.Step(new FlapsIn{t=t,eas=eas,mass=m,agl=agl,vs=vs,throttle=thr,mainGround=gnd,gearDown=gear,program=prog,final=fin,current=0}); if(L.evt.Length>0) log.Add(t.ToString("F0")+"s "+L.evt); t+=0.5; return r; };
    double r=0;
    for(double v=0; v<200; v+=5) r=S(v,0,0,1,true,true,true,false,118);
    Check(r==15 && L.phase==FlapsLogic.Phase.Ground,"rozbieg: 15");
    for(int i=0;i<10;i++) r=S(210,2+i*3,5,1,false,true,true,false,118);
    Check(L.phase==FlapsLogic.Phase.Climb && r==15,"po oderwaniu: WZNOSZENIE, 15");
    r=S(340,60,8,1,false,false,true,false,118); Check(r==15,"340 km/h ale 60 m: zostaje 15");
    r=S(340,150,-1,1,false,false,true,false,118); Check(r==15,"340 km/h, 150 m ale opadanie: zostaje 15");
    r=S(320,150,8,1,false,false,true,false,118); Check(r==15,"320 km/h (<330): zostaje 15");
    r=S(335,150,8,1,false,false,true,false,118); Check(r==0 && L.phase==FlapsLogic.Phase.Cruise,"335 km/h, 150 m, wznoszenie: 0");
    r=S(300,500,0,0.5,false,false,true,false,118); Check(r==0,"przelot wolno 300 km/h bez podejścia: 0");
    r=S(440,5500,0,0.8,false,false,false,false,167); Check(r==0,"zrzut MiG 440 km/h: 0");
    // podejście programem
    r=S(380,500,-3,0.3,false,false,true,true,118); Check(L.phase==FlapsLogic.Phase.Approach && r==0,"prosta 380 km/h: PODEJŚCIE, 0");
    r=S(355,450,-3,0.3,false,false,true,true,118); Check(r==15,"355 (<360): 15");
    r=S(375,440,-3,0.3,false,false,true,true,118); Check(r==15,"histereza: 375 (<380) zostaje 15");
    r=S(385,430,-3,0.3,false,false,true,true,118); Check(r==0,"385 (>380): 0");
    r=S(355,420,-3,0.3,false,false,true,true,118); Check(r==15,"znów 355: 15");
    r=S(305,300,-3,0.3,false,false,true,true,118); Check(r==15,"305 ale podwozie schowane: 15");
    r=S(305,240,-3,0.3,false,true,true,true,118); Check(r==30,"305 z podwoziem na prostej: 30");
    r=S(325,200,-3,0.3,false,true,true,true,118); Check(r==30,"histereza: 325 (<330) zostaje 30");
    r=S(335,200,-3,0.3,false,true,true,true,118); Check(r==15,"335 (>330): 15");
    r=S(300,150,-3,0.3,false,true,true,true,118); Check(r==30,"znów 300: 30");
    // przyziemienie: krótki dotyk 0.5 s nie, > 1 s tak
    r=S(260,0,-1,0,true,true,true,true,118); Check(r==30,"dotyk 0 s: jeszcze 30");
    r=S(258,0,-1,0,true,true,true,true,118); r=S(257,0,-1,0,true,true,true,true,118); Check(r==30,"dotyk 1.0 s: jeszcze 30");
    r=S(256,0,0,0,true,true,true,true,118); Check(r==0 && L.phase==FlapsLogic.Phase.Rollout,"koła > 1 s: DOBIEG, 0");
    for(int i=0;i<4;i++) r=S(250-i*40,0,0,0,true,true,true,false,118); Check(r==0,"dobieg: 0");
    for(int i=0;i<14;i++) r=S(20,0,0,0,true,true,false,false,118); Check(r==15 && L.phase==FlapsLogic.Phase.Ground,"koniec dobiegu (<40 km/h, 5 s): znów 15 do startu");
    foreach(var s in log) Console.WriteLine("   "+s); log.Clear();

    // --- scenariusz 2: zabezpieczenie 30→15 >350, 15→0 >400, z histerezą (ręcznie, bez programu, podwozie)
    L=new FlapsLogic(c); t=0;
    r=S(300,800,-2,0.4,false,true,false,false,118); Check(L.phase==FlapsLogic.Phase.Approach,"AUTO w locie z podwoziem i opadaniem: PODEJŚCIE");
    r=S(300,800,-2,0.4,false,true,false,false,118); Check(r==30,"bez programu: podwozie = prosta → 30 przy 300");
    // nurkowanie: przyspieszenie
    r=S(340,700,-15,0,false,true,false,false,118); Check(r==15,"340 (>330 histereza podejścia): 15");
    r=S(355,600,-15,0,false,true,false,false,118); Check(r==15,"355: 15");
    r=S(405,500,-15,0,false,true,false,false,118); Check(r==0,"405 (>400 zabezpieczenie i >380): 0");
    r=S(390,450,-5,0,false,true,false,false,118); Check(r==0,"390 – zabezpieczenie trzyma: 0");
    r=S(355,400,-5,0,false,true,false,false,118); Check(r==15,"355 (<380 zwolnienie i <360): 15");
    foreach(var s in log) Console.WriteLine("   "+s); log.Clear();

    // --- scenariusz 2b: zabezpieczenie 30->15 gdy podejście trzyma 30 (np. hyst większa)
    var c2=Cfg(); c2.hyst=60; L=new FlapsLogic(c2); t=0;
    r=S(300,800,-2,0.4,false,true,false,false,118); r=S(300,800,-2,0.4,false,true,false,false,118);
    r=S(352,700,-10,0,false,true,false,false,118); Check(r==15,"hyst 60: 352 km/h – zabezpieczenie 30→15 (limit 350)");
    r=S(345,700,-10,0,false,true,false,false,118); Check(r==15,"345: zabezpieczenie trzyma (zwolnienie <290)");
    log.Clear();

    // --- scenariusz 3: odejście na drugi krąg z 30
    L=new FlapsLogic(c); t=0;
    r=S(300,200,-3,0.3,false,true,true,true,118); r=S(300,200,-3,0.3,false,true,true,true,118); Check(r==30,"podejście: 30");
    for(int i=0;i<5;i++) r=S(300,150+i,3,1,false,true,true,true,118); Check(r==15 && L.phase==FlapsLogic.Phase.Climb,"gaz 100% + wznoszenie 2 s: 15, WZNOSZENIE");
    r=S(320,200,5,1,false,false,true,false,118); Check(r==15,"wznoszenie 320: 15");
    r=S(340,250,5,1,false,false,true,false,118); Check(r==0,"340, 250 m, wznoszenie: 0");
    foreach(var s in log) Console.WriteLine("   "+s); log.Clear();

    // --- scenariusz 4: masa 167 t – progi × √(167/118)=1.19
    L=new FlapsLogic(c); t=0; double k=Math.Sqrt(167.0/118);
    r=S(0,0,0,1,true,true,true,false,167); for(int i=0;i<4;i++) r=S(250,10+i*20,5,1,false,true,true,false,167);
    r=S(330*k-5,200,5,1,false,false,true,false,167); Check(r==15,"167 t: "+(330*k-5).ToString("F0")+" km/h – jeszcze 15");
    r=S(330*k+5,200,5,1,false,false,true,false,167); Check(r==0,"167 t: "+(330*k+5).ToString("F0")+" km/h – 0");

    // --- scenariusz 5: drgania prędkości ±8 km/h wokół 360 – bez skakania
    L=new FlapsLogic(c); t=0; S(400,800,-2,0.3,false,false,true,true,118); int flips=0; double prev=-1;
    var rnd=new Random(1);
    for(int i=0;i<400;i++){ double v=362+8*Math.Sin(i*0.3)+rnd.NextDouble()*4-2; r=S(v,700,-2,0.3,false,false,true,true,118); if(prev>=0&&r!=prev) flips++; prev=r; }
    Check(flips<=1,"drgania 352–372 km/h przez 200 s: zmian "+flips);
    // --- scenariusz 6: odbicie przy przyziemieniu (krótki kontakt 0.5 s) nie chowa; touch&go z dobiegu
    L=new FlapsLogic(c); t=0; S(300,100,-3,0.2,false,true,true,true,118); r=S(300,100,-3,0.2,false,true,true,true,118);
    r=S(270,0,-2,0,true,true,true,true,118); r=S(270,1,2,0,false,true,true,true,118); Check(r==30,"kontakt 0.5 s i odbicie: zostaje 30");
    // --- scenariusz 7: trim
    Check(c.Trim(0)==-8 && c.Trim(15)==-2 && c.Trim(30)==3 && Math.Abs(c.Trim(7.5)+5)<1e-9,"tabela wyważenia 0:-8 15:-2 30:3, 7.5 → -5");
    Console.WriteLine(fails==0?"WSZYSTKO OK":"BŁĘDY: "+fails);
  }
}
