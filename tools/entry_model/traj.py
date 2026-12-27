# 27.12: zasięg wejścia całkowaniem toru (jak w modzie od 1.71.3) – sprawdzenie na locie MiG-105 27.12 15:10.
import math, csv, sys, bisect
mu=3.986004418e14; R=6371000.0
LDX=[0,800,1150,1450,1950,2400,3000,4000,5000,6000,6500,7000,7600]; LDY=[0.45,0.48,0.50,0.49,0.47,0.45,0.44,0.43,0.43,0.43,0.38,0.36,0.35]
BX=[0,1100,1700,2300,3000,4000,5000,6000,6500,7200,7500,8000]; BY=[480,480,222,176,147,138,133,126,109,97,70,70]
def ip(v,X,Y):
    if v<=X[0]: return Y[0]
    for i in range(1,len(X)):
        if v<=X[i]: return Y[i-1]+(Y[i]-Y[i-1])*(v-X[i-1])/(X[i]-X[i-1])
    return Y[-1]
# gęstość z logu: q = ρV²/2 → ρ(h)
def load(f):
    rows=[l.rstrip('\n').split(';') for l in open(f,encoding='utf-8') if not l.startswith('#')][1:]
    P=[]
    for r in rows:
        try: P.append(dict(t=float(r[0]),lat=float(r[3]),lon=float(r[4]),h=float(r[5])*1000,V=float(r[9]),Vo=float(r[10]),g=float(r[23]),q=float(r[26])*1000,b=float(r[37]),a=float(r[24])))
        except: pass
    return P
P=load(sys.argv[1] if len(sys.argv)>1 else '/tmp/mig1510.csv')
P=[p for p in P if 83000<p['t']<84900]; P.sort(key=lambda p:p['t'])
# tablica gęstości
H=[];RHO=[]
for p in P:
    if p['q']>5 and p['V']>200: H.append(p['h']); RHO.append(2*p['q']/p['V']**2)
pairs=sorted(zip(H,RHO)); 
def rho(h):
    # log-interpolacja z pomiaru; poza zakresem – wykładniczo
    if h>=pairs[-1][0]: return pairs[-1][1]*math.exp(-(h-pairs[-1][0])/6500)
    if h<=pairs[0][0]: return pairs[0][1]
    i=bisect.bisect_left([x for x,_ in pairs],h); (h0,r0),(h1,r1)=pairs[i-1],pairs[i]
    if r0<=0 or r1<=0 or h1==h0: return max(r0,r1)
    return math.exp(math.log(r0)+(math.log(r1)-math.log(r0))*(h-h0)/(h1-h0))
def gc(a1,o1,a2,o2):
    a1,o1,a2,o2=map(math.radians,(a1,o1,a2,o2))
    return 2*math.asin(math.sqrt(math.sin((a2-a1)/2)**2+math.cos(a1)*math.cos(a2)*math.sin((o2-o1)/2)**2))*R
def fly(h,V,gam,Vo,bankf=None,t0=0,vEnd=800,dt=0.5,ldk=1.0):
    # stan bezwładnościowy w płaszczyźnie: r, vr, vt (vt = poziomo bezwładnościowo); obrót: v_rel_t = vt − w, w = Vo_h − V_h na starcie
    g=math.radians(gam); vr=V*math.sin(g); vth=V*math.cos(g); w=math.sqrt(max(0,Vo*Vo-vr*vr))-vth
    r=R+h; vt=vth+w; x=0; t=0
    while t<4000:
        vrel_t=vt-w*(r/R); Vr=math.hypot(vr,vrel_t); gm=math.atan2(vr,vrel_t)
        if Vr<vEnd or r-R<15000: return x/1000, t
        rh=rho(r-R); q=0.5*rh*Vr*Vr; beta=ip(Vr,BX,BY); aD=q/beta; LD=ip(Vr,LDX,LDY)*ldk
        sig=math.radians(bankf(t0+t)) if bankf else 0.0
        aL=aD*LD*math.cos(sig)
        ar=-aD*math.sin(gm)+aL*math.cos(gm)-mu/r**2+vt*vt/r
        at=-aD*math.cos(gm)-aL*math.sin(gm)-vr*vt/r
        vr+=ar*dt; vt+=at*dt; r+=vr*dt; x+=vrel_t*dt*R/r; t+=dt
    return x/1000,t
if __name__=='__main__':
    T=[p['t'] for p in P]
    def at(t): return P[min(len(P)-1,bisect.bisect_left(T,t))]
    def bank(t): return at(t)['b']
    # punkt końcowy w logu: V=800
    pe=next(p for p in P if p['t']>84300 and p['V']<800)
    for t0 in (83374.1,83694.0,83994.0):
        p=at(t0)
        x,tt=fly(p['h'],p['V'],p['g'],p['Vo'],bankf=bank,t0=t0)
        real=gc(p['lat'],p['lon'],pe['lat'],pe['lon'])/1000
        x0,_=fly(p['h'],p['V'],p['g'],p['Vo'])
        print('od t=%.0f (h %.0f km, V %.0f): model z przechyleniem z logu %.0f km / %.0f s, log %.0f km / %.0f s | bez przechylenia %.0f km'%(t0,p['h']/1000,p['V'],x,tt,real,pe['t']-t0,x0))
