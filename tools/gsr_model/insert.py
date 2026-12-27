# 27.12: własne naprowadzanie II stopnia Spirali (próżnia) – „orient = insert <km>”.
# Co krok: t_go = (v_circ − v_h)/a (a = T/m), przyspieszenie pionowe liniowe w czasie a_v(t) = A + B·t takie, że po t_go:
#   v_s = 0 i h = h_cel. Komenda: sinθ = (A + g − v_h²/r)/a (obcięte do ±0,95 – reszta i tak do przodu). Wyłączenie, gdy perygeum ≥ cel−15 km.
# Stan startowy z lotu 27.12 04:24 (log rakiety po rozdzieleniu): h 101,5 km, v_s 1011,6, v_orb 4857,7, m 20,69 t, T 245 kN, Isp 455.
import math
mu=3.986004418e14; R=6371000.0; g0=9.80665
def sim(h0,vs0,vorb0,m0,fuel,T=245e3,isp=455.0,ht=200e3,dt=0.05,lim=0.95,log=False):
    r=R+h0; vr=vs0; vt=math.sqrt(max(0,vorb0**2-vs0**2)); m=m0*1000; fuel=fuel*1000; t=0; md=T/(isp*g0)   # masy w kg
    while fuel>0 and t<2000:
        a=T/m; vc=math.sqrt(mu/r); tgo=max(1.0,(vc-vt)/a)
        dh=ht-(r-R)
        # a_v(t)=A+B t ; vr+A t+B t²/2=0 ; dh = vr t + A t²/2 + B t³/6
        Bq=(6*vr*tgo - 12*dh + 6*vr*tgo)/tgo**3 if False else None
        # rozwiązanie: z 1) A = -(vr + B t²/2)/t ; wstaw do 2): dh = vr t − (vr t)/2 − B t³/4 + B t³/6 = vr t/2 − B t³/12
        B=(vr*tgo/2 - dh)*12/tgo**3; A=-(vr+B*tgo**2/2)/tgo
        need=A + mu/r**2 - vt*vt/r
        s=max(-lim,min(lim,need/a)); th=math.asin(s)
        ar=a*s - mu/r**2 + vt*vt/r; at=a*math.cos(th) - vr*vt/r
        vr+=ar*dt; vt+=at*dt; r+=vr*dt; m-=md*dt; fuel-=md*dt; t+=dt
        E=0.5*(vr*vr+vt*vt)-mu/r; hh=r*vt
        if E<0:
            aa=-mu/(2*E); e=math.sqrt(max(0,1+2*E*hh*hh/mu**2)); pe=aa*(1-e)-R; ap=aa*(1+e)-R
            if log and abs(t-round(t))<dt/2 and round(t)%20==0: print('  t %3.0f h %5.1f km vs %6.1f vt %6.0f θ %5.1f° ap %5.0f pe %6.0f'%(t,(r-R)/1000,vr,vt,math.degrees(th),ap/1000,pe/1000))
            if pe>=ht-15e3: return (t,ap/1000,pe/1000,fuel*isp*g0/1*0, isp*g0*math.log(m/(m-fuel)))
    return None
fuel=20.686-6.69   # paliwo II st. (13,999 t) – masa po rozdzieleniu 20,69 t
fuel=13.999-0.17   # ~3 s palenia przed włączeniem
r=sim(101532,1011.6,4857.7,20.52,fuel,log=True)
print('z lotu 04:24 → wyłączenie po %.0f s: orbita %.0f × %.0f km, zostało Δv %.0f m/s'%(r[0],r[1],r[2],r[4]) if r else 'BRAK ORBITY')
for lab,h,vs,vo in [('gorszy start: 90 km, vs 700, 4600',90e3,700,4600),('lepszy: 110 km, vs 1300, 4800',110e3,1300,4800),('niski: 85 km, vs 400, 4300',85e3,400,4300)]:
    r=sim(h,vs,vo,20.69,13.999)
    print(lab,'→','orbita %.0f × %.0f km, zostało %.0f m/s'%(r[1],r[2],r[4]) if r else 'BRAK ORBITY')
