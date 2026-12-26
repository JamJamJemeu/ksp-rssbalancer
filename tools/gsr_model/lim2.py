# 27.12: przeliczenie bez limitu α 3° (lot 20:02 był bez ciągu – MiG bez pilota). Ciąg I st. 980 kN, limit tylko α ≤ amax.
import math, sys
from air2 import rho, step, R, mu, g0, wE
def fly(h0,g0d,V0,th0,k,amax_d,ign=1.0,tmax=900):
    vrot=wE*R*math.cos(math.radians(49.5))*math.sin(math.radians(72))
    gam=math.radians(g0d); st=[R+h0,V0*math.sin(gam),V0*math.cos(gam)+vrot,57.39,32.0,1]
    t=0;dt=0.1;minh=h0;qmax=0;qa=0
    while t<tmax:
        if st[5]==1 and st[4]<=0: st[5]=2; st[3]-=4.65; st[4]=14.0
        if st[5]==2 and st[4]<=0: return None
        T=0 if t<ign else (980 if st[5]==1 else 245)
        h=st[0]-R; vsx=st[2]-vrot; V=math.hypot(vsx,st[1]); q=0.5*rho(h)*V*V/1000; gs=math.atan2(st[1],vsx)
        want=math.radians(max(-10,th0-k*t)); am=math.radians(amax_d)
        a=max(-am,min(am,want-gs)); th=gs+a
        qmax=max(qmax,q); qa=max(qa,q*1000*abs(a))
        st,_,_,_=step(st,th,T,dt); t+=dt; minh=min(minh,st[0]-R)
        if st[0]-R<20000: return None
        r,vr,vt=st[0],st[1],st[2]; E=0.5*(vr*vr+vt*vt)-mu/r
        if E<0:
            a_=-mu/(2*E); e=math.sqrt(max(0,1+2*E*(r*vt)**2/mu**2)); pe=a_*(1-e)-R; ap=a_*(1+e)-R
            if pe>180000:
                left=455*g0*math.log(st[3]/(st[3]-st[4])) if st[5]==2 else -1
                return (ap/1000,pe/1000,left,minh/1000,qmax,qa)
    return None
def best(h0,g0d,V0,am):
    b=None
    for th0 in range(0,80,4):
        for k in [x*0.02 for x in range(0,40)]:
            r=fly(h0,g0d,V0,th0,k,am)
            if r and r[0]<400 and (b is None or r[2]>b[0][2]): b=(r,th0,k)
    return b
for lab,h0,g0d,V0 in [('„gotowy” (34 km, tor 10°)',34100,10,1810),('lot 20:02 (35,7 km, tor 6,6°)',35700,6.6,1565),('M6 poziomo (27,7 km, lot 20:18)',27700,0.5,1800)]:
    for am in (10,15,20,30):
        b=best(h0,g0d,V0,am)
        print('%-34s α≤%2d°: '%(lab,am)+('orbita %.0f×%.0f km, zapas II st. %4.0f m/s, min h %.1f km, q max %.1f kPa, q·α max %5.0f Pa·rad (nos %d°, -%.2f°/s)'%(b[0][0],b[0][1],b[0][2],b[0][3],b[0][4],b[0][5],b[1],b[2]) if b else 'BRAK ORBITY'))
