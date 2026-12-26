// Test ogranicznika prędkości (SpeedLimitLogic) offline: model GSR 4 (ciąg AL-51F z krzywych części – zgodny z dziennikiem
// co do kN, opór D/q(M) i siła nośna z lotu 26.12 03:46, atmosfera z dzienników) + odtworzenie zapisu lotu.
// Uruchomienie: tools/limit_test/run.sh
using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Globalization; using RSSBalancer;
class T {
  static int fails=0; static void Check(bool ok,string m){ Console.WriteLine((ok?"OK   ":"FAIL ")+m); if(!ok) fails++; }
  static double Herm(double[][] k,double x){ if(x<=k[0][0]) return k[0][1]; if(x>=k[k.Length-1][0]) return k[k.Length-1][1];
    for(int i=0;i<k.Length-1;i++){ var a=k[i]; var b=k[i+1]; if(x>=a[0]&&x<=b[0]){ double dx=b[0]-a[0],t=(x-a[0])/dx,m0=a[3]*dx,m1=b[2]*dx;
      return (2*t*t*t-3*t*t+1)*a[1]+(t*t*t-2*t*t+t)*m0+(-2*t*t*t+3*t*t)*b[1]+(t*t*t-t*t)*m1; } } return 0; }
  static double[][] VEL={new[]{0,1,.1,.1},new[]{.5,1.05,.15294,.15294},new[]{.9,1.18,.47755,.47755},new[]{1.2,1.45,1.10695,1.10695},new[]{2,2.6,1.59846,1.59846},new[]{3,4.4,1.89474,1.89474},new[]{4,6.4,1.89474,1.89474},new[]{5,8.2,1.10769,1.10769},new[]{6,9.0,0,0},new[]{6.4,6.5,-7.92683,-7.92683},new[]{7,0,-10.8333,-10.8333}};
  static double[][] ATM={new[]{0,0,2.66667,2.66667},new[]{.0045,.012,2.94269,2.94269},new[]{.0176,.055,2.71499,2.71499},new[]{.05,.13,1.74477,1.74477},new[]{.2,.34,1.19344,1.19344},new[]{.45,.6,.85597,.85597},new[]{1,1,.59259,.59259},new[]{1.3,1.15,.5,.5}};
  static double Thrust(double M,double rho){ return 4*171.6*Herm(ATM,rho/1.225)*Herm(VEL,M); }
  static double[] AH={0,1000,2000,3000,4000,5000,6000,7000,8000,9000,10000,11000,12000,13000,14000,15000,16000,17000,18000,19000,20000,22000,24000,26000,28000,30000};
  static double[] AR={1.2546,1.1681,1.0286,.9242,.8336,.7498,.6745,.6052,.5389,.48,.4217,.3708,.3207,.2765,.2401,.2051,.1761,.1503,.1272,.1078,.0917,.066,.0479,.0349,.0255,.0186};
  static double[] AA={332.8,331.5,329.8,327,323.4,320,316.2,312.1,308.4,305.1,302.4,300.4,297.7,296.1,294.9,293.5,293.1,292.7,292.5,293.1,293.5,294.9,295.8,296.9,299,300.9};
  static double Interp(double[] X,double[] Y,double x){ if(x<=X[0]) return Y[0]; for(int i=0;i<X.Length-1;i++) if(x<=X[i+1]) return Y[i]+(Y[i+1]-Y[i])*(x-X[i])/(X[i+1]-X[i]); return Y[Y.Length-1]; }
  static double Rho(double h){ if(h<=AH[0]) return AR[0]; for(int i=0;i<AH.Length-1;i++) if(h<=AH[i+1]) return Math.Exp(Math.Log(AR[i])+(Math.Log(AR[i+1])-Math.Log(AR[i]))*(h-AH[i])/(AH[i+1]-AH[i])); return AR[AR.Length-1]; }
  static double[] DM={0,.8,1.1,1.4,1.7,2,2.3,2.6,2.9,3.2,3.5,4.1,4.7,7}; static double[] DQ={5,5.28,7.26,5.39,4,3.27,3.08,2.92,2.79,2.71,2.55,2.57,2.55,2.6};
  // lot: wznoszenie VS (MechJeb, τ 2 s), gaz 100 % (MechJeb chce pełny), ogranicznik AUTO
  static double[] Fly(bool auto,bool canClimb,double vs0,double t0,double h0,double V0,double tEnd,out string trace){
    var L=new SpeedLimitLogic(new SpeedLimitCfg()); double h=h0,V=V0,g=Math.Asin(vs0/V0),m=108.4,t=t0,dt=0.05,maxq=0,maxn=1; trace="";
    while(t<tEnd){ double r=Rho(h),a=Interp(AH,AA,h),M=V/a,q=0.5*r*V*V/1000;
      L.Step(new SpeedLimitIn{dt=dt,q=q,mach=M,tempPct=40,eas=Math.Sqrt(2*q*1000/1.225),easMin=150,airbreathing=true,landed=false,auto=auto,bypass=false,canClimb=canClimb});
      double vsC=canClimb? vs0+L.VsBoost : 0; double gT=Math.Asin(Math.Max(-1,Math.Min(1,vsC/V))); double gd=(gT-g)/2.0; double nz=1+V*gd/9.81; nz=Math.Max(-0.5,Math.Min(2.5,nz)); gd=(nz-1)*9.81/V;
      double thr=Math.Min(1,L.Cap); // MechJeb chce 100 %
      double T=Thrust(M,r)*thr, D=q*Interp(DM,DQ,M);
      V+=((T-D)/m-9.81*Math.Sin(g))*dt; g+=gd*dt; h+=V*Math.Sin(g)*dt; m-=2.56e-5*T*dt; t+=dt;
      maxq=Math.Max(maxq,q); maxn=Math.Max(maxn,Math.Abs(nz));
      if(Math.Abs(t%30)<dt/2) trace+=string.Format(CultureInfo.InvariantCulture,"  T+{0,4:F0} h {1,5:F1} km M {2:F2} q {3,5:F1} kPa  gaz {4:F2}  +VS {5,4:F1}  {6}\n",t,h/1000,M,q,thr,L.VsBoost,L.State);
    }
    return new[]{maxq,maxn,h,V};
  }
  static void Main(string[] args){
    string tr;
    // 1) jak lot 03:46 od T+147 s: 50 m/s, 100 % gazu, h 1,45 km, 269 m/s – bez ogranicznika
    var a=Fly(false,true,50,147,1448,269,356,out tr); Console.WriteLine("bez ogranicznika:\n"+tr);
    Check(a[0]>300,"model bez ogranicznika odtwarza lot: q "+a[0].ToString("F0")+" kPa przy T+356 s (w locie 382)");
    // 2) to samo z AUTO, autopilot trzyma prędkość pionową – najpierw wznoszenie, potem gaz
    var b=Fly(true,true,50,147,1448,269,900,out tr); Console.WriteLine("AUTO, wznoszenie + gaz:\n"+tr);
    Check(b[0]<56,"AUTO (VS): q najwyżej "+b[0].ToString("F1")+" kPa (granica 50, czerwone 60)");
    Check(b[1]<1.8,"AUTO (VS): przeciążenie najwyżej "+b[1].ToString("F2")+" g");
    // 3) AUTO przy trzymaniu wysokości (bez wznoszenia) – sam gaz
    var c=Fly(true,false,0,147,8000,269,900,out tr); Console.WriteLine("AUTO, sam gaz na 8 km:\n"+tr);
    Check(c[0]<55,"AUTO (wysokość): q najwyżej "+c[0].ToString("F1")+" kPa");
    // 4) odtworzenie zapisu lotu 03:46 – kiedy ostrzeżenie i AUTO
    string F=args.Length>0?args[0]:"";
    if(File.Exists(F)){
      var rows=File.ReadAllLines(F).Where(l=>!l.StartsWith("#")).Select(l=>l.Split(';')).ToList(); var hd=rows[0].ToList();
      int it=hd.IndexOf("T+ [s]"),iq=hd.IndexOf("ciśn. dynamiczne [kPa]"),im=hd.IndexOf("Mach"),ih=hd.IndexOf("wysokość [km]"),isit=hd.IndexOf("sytuacja");
      var L=new SpeedLimitLogic(new SpeedLimitCfg()); double lt=double.NaN; double warn=-1,act=-1,over=-1;
      foreach(var r in rows.Skip(1)){ if(r.Length<hd.Count) continue; double t=double.Parse(r[it],CultureInfo.InvariantCulture); if(!double.IsNaN(lt)&&t-lt<0.05) continue;
        double q=double.Parse(r[iq],CultureInfo.InvariantCulture),M=double.Parse(r[im],CultureInfo.InvariantCulture);
        L.Step(new SpeedLimitIn{dt=double.IsNaN(lt)?0.1:t-lt,q=q,mach=M,tempPct=40,eas=Math.Sqrt(2*q*1000/1.225),easMin=150,airbreathing=true,landed=r[isit]!="FLYING",auto=true,canClimb=true}); lt=t;
        if(t>140){ if(warn<0&&L.State>=SpeedLimitLogic.St.Warn) warn=t; if(act<0&&L.Excess>0) act=t; if(over<0&&L.State>=SpeedLimitLogic.St.Over) over=t; } }
      Console.WriteLine("zapis 03:46 (od T+140 s): ostrzeżenie T+"+warn.ToString("F0")+" s, AUTO zaczyna T+"+act.ToString("F0")+" s, przekroczenie T+"+over.ToString("F0")+" s");
      Check(act>0&&act<200,"AUTO zadziałałoby przy T+"+act.ToString("F0")+" s – dużo przed T+258 s (97 kPa)");
    }
    Console.WriteLine(fails==0?"WSZYSTKO OK":"BŁĘDY: "+fails); Environment.Exit(fails);
  }
}
