import math, numpy as np
from air2 import rho, step, R, mu, g0, wE
def fly(h0,g0d,V0,th0,k,K=23.0,ign=1.0,tmax=900,amax_cap=40):
    vrot=wE*R*math.cos(math.radians(49.5))*math.sin(math.radians(72))
    gam=math.radians(g0d)
    st=[R+h0,V0*math.sin(gam),V0*math.cos(gam)+vrot,57.39,32.0,1]
    t=0;dt=0.1;minh=h0
    while t<tmax:
        if st[5]==1 and st[4]<=0: st[5]=2; st[3]-=4.65; st[4]=14.0
        if st[5]==2 and st[4]<=0: return None
        T=0 if t<ign else (980 if st[5]==1 else 245)
        h=st[0]-R; vsx=st[2]-vrot; V=math.hypot(vsx,st[1]); q=0.5*rho(h)*V*V/1000; gs=math.atan2(st[1],vsx)
        want=math.radians(max(-10,th0-k*t))
        amax=math.radians(min(amax_cap, K/max(q,0.05)))
        th=gs+max(-amax,min(amax,want-gs))
        st,_,_,_=step(st,th,T,dt); t+=dt; minh=min(minh,st[0]-R)
        if st[0]-R<20000: return None
        r,vr,vt=st[0],st[1],st[2]; E=0.5*(vr*vr+vt*vt)-mu/r
        if E<0:
            a_=-mu/(2*E); e=math.sqrt(max(0,1+2*E*(r*vt)**2/mu**2)); pe=a_*(1-e)-R; ap=a_*(1+e)-R
            if pe>180000:
                left=455*g0*math.log(st[3]/(st[3]-st[4])) if st[5]==2 else -1
                return (ap/1000,pe/1000,left,minh/1000)
    return None
def best(h0,g0d,V0,K):
    b=None
    for th0 in range(0,80,4):
        for k in [x*0.02 for x in range(0,40)]:
            r=fly(h0,g0d,V0,th0,k,K)
            if r and r[0]<400 and (b is None or r[2]>b[0][2]): b=(r,th0,k)
    return b
for lab,h0,g0d,V0 in [('lot 20:02 (36 km, tor 6,6°, 1565 m/s)',35700,6.6,1565),('M6 bez podciągnięcia (27,7 km, 0°)',27700,0.5,1800),('podciągnięcie do 10° (34 km)',34100,10,1810),('do 15° (38 km)',38000,15,1700)]:
    for K in (23,60):
        b=best(h0,g0d,V0,K)
        print('%-40s moment ster. K=%d (α max %.0f° przy 7,6 kPa):'%(lab,K,K/7.6), ('orbita %.0f×%.0f km, zapas II st. %.0f m/s, min h %.1f km'%(b[0][0],b[0][1],b[0][2],b[0][3]) if b else 'BRAK ORBITY'))
