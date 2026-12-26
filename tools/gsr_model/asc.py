import math
mu=3.986004418e14; R=6371000.0; g0=9.80665
def run(th0,k,show=False):
    # stan: polar 2D, inercjalnie; start 28 km, prędkość inercjalna 2090 m/s, tor 10° w górę
    r=R+27900; vr=2090*math.sin(math.radians(10)); vt=2090*math.cos(math.radians(10))
    m=57.39; t=0; dt=0.2; stage=1; fuel=32.0; T=980; isp=455
    used=0
    while True:
        if stage==1 and fuel<=0: stage=2; m-=4.65; fuel=14.0; T=245
        if stage==2 and fuel<=0: return None
        # kąt ciągu nad horyzontem: liniowo malejący
        th=math.radians(max(-5,th0-k*t))
        h=r-R
        # opór ~ pomijalny powyżej 30 km poza początkiem: D/q~1.0 m2
        rho=0.0255*math.exp(-(h-28000)/6800)
        v=math.hypot(vr,vt); q=0.5*rho*v*v
        D=q*1.0/1000
        a=T/m
        ar=a*math.sin(th)-mu/r**2+vt*vt/r - D/m*vr/v
        at=a*math.cos(th)-vr*vt/r - D/m*vt/v
        vr+=ar*dt; vt+=at*dt; r+=vr*dt; t+=dt
        mdot=T/(isp*g0); fuel-=mdot*dt; m-=mdot*dt; used+=a*dt
        # warunek: orbita z perygeum >= 190 km i apo ~200 → koniec
        E=0.5*(vr*vr+vt*vt)-mu/r; aax=-mu/(2*E) if E<0 else 1e12
        hh=r*vt; e=math.sqrt(max(0,1+2*E*hh*hh/mu**2))
        pe=aax*(1-e)-R; ap=aax*(1+e)-R
        if pe>180000: return (t,used,ap/1000,pe/1000,stage,fuel,m)
        if r<R+20000 or t>1500: return None
best=None
for th0 in range(10,60,2):
    for k in [x*0.01 for x in range(2,40)]:
        res=run(th0,k)
        if res and res[2]<260 and (best is None or res[1]<best[1]): best=(res[1],th0,k,res)
print('najlepiej: Δv zużyte %.0f m/s, θ0 %d°, k %.2f °/s → t %.0f s, apo %.0f pe %.0f km, stopień %d, zostało paliwa %.1f t, masa %.1f t'%(best[0],best[1],best[2],best[3][0],best[3][2],best[3][3],best[3][4],best[3][5],best[3][6]))
left=455*g0*math.log(best[3][6]/(best[3][6]-best[3][5])) if best[3][4]==2 else None
print('zapas Δv w II stopniu: %.0f m/s'%left if left else '')
