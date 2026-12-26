import math, numpy as np
A=np.load('atm.npy')
def rho(h):
    if h<=30000: return float(np.exp(np.interp(h,A[:,0],np.log(A[:,1]))))
    return 0.0186*math.exp(-(h-30000)/6800)
mu=3.986004418e14; R=6371000.0; g0=9.80665; wE=7.2921e-5
CdA=2.5
def step(st,th,T,dt):
    r,vr,vt,m,fuel,stage=st
    h=r-R; vrot=wE*R*math.cos(math.radians(49.5))*math.sin(math.radians(72))
    vsx=vt-vrot; V=math.hypot(vsx,vr); q=0.5*rho(h)*V*V; gs=math.atan2(vr,vsx)
    aoa=th-gs; D=q*CdA*(1+8*aoa*aoa)/1000; a=T/m; gg=mu/r**2
    ar=a*math.sin(th)-gg+vt*vt/r-D/m*math.sin(gs); at=a*math.cos(th)-vr*vt/r-D/m*math.cos(gs)
    vr+=ar*dt; vt+=at*dt; r+=vr*dt
    if T>0: md=T/(455*g0)*dt; fuel-=md; m-=md
    return [r,vr,vt,m,fuel,stage],q,gs,aoa
def phaseA(QA,g0deg,ign,thmax,pitchRate=2.0):
    vrot=wE*R*math.cos(math.radians(49.5))*math.sin(math.radians(72))
    gam=math.radians(g0deg); V=1800
    st=[R+27700,V*math.sin(gam),V*math.cos(gam)+vrot,57.39,32.0,1]
    t=0;dt=0.05;th=gam;maxa=0;maxq=0;minh=1e9
    while t<200:
        T=980 if t>=ign else 0
        h=st[0]-R; vsx=st[2]-vrot; V=math.hypot(vsx,st[1]); q=0.5*rho(h)*V*V; gs=math.atan2(st[1],vsx)
        want=min(math.radians(thmax), gs+QA/max(q,1))
        th+=max(-math.radians(pitchRate)*dt,min(math.radians(pitchRate)*dt,want-th))  # obrót najwyżej pitchRate °/s
        if t<ign: th=gs   # przed zapłonem nos po prędkości
        st,q,gs,aoa=step(st,th,T,dt); t+=dt
        maxa=max(maxa,abs(math.degrees(aoa))) if q>2000 else maxa; maxq=max(maxq,q); minh=min(minh,st[0]-R)
        if q<5000 and t>ign+5: break
        if st[0]-R<15000: return None
    return st,t,maxa,maxq,minh,math.degrees(gs),math.degrees(th)
def phaseB(st0,t0):
    best=None
    for th0 in range(0,60,3):
        for k in [x*0.02 for x in range(0,30)]:
            st=list(st0);t=t0;dt=0.2
            ok=None
            while t<t0+800:
                if st[5]==1 and st[4]<=0: st[5]=2; st[3]-=4.65; st[4]=14.0
                if st[5]==2 and st[4]<=0: break
                T=980 if st[5]==1 else 245
                th=math.radians(max(-10,th0-k*(t-t0)))
                st,q,gs,aoa=step(st,th,T,dt); t+=dt
                r,vr,vt=st[0],st[1],st[2]; E=0.5*(vr*vr+vt*vt)-mu/r
                if r-R<20000: break
                if E<0:
                    a_=-mu/(2*E); e=math.sqrt(max(0,1+2*E*(r*vt)**2/mu**2)); pe=a_*(1-e)-R; ap=a_*(1+e)-R
                    if pe>180000:
                        if ap<300000: ok=(st[3],ap/1000,pe/1000,st[5],st[4])
                        break
            if ok and (best is None or ok[0]>best[0]): best=ok
    if not best: return None
    m,ap,pe,stg,fuel=best
    left=455*g0*math.log(m/(m-fuel)) if stg==2 else -1
    return ap,pe,stg,left
for g0deg in (1,5,10):
  for QA in (8000,15000,25000):
    for thmax in (25,35):
        a=phaseA(QA,g0deg,ign=3,thmax=thmax)
        if a is None: print('γ0 %2d QA %5d θmax %d: SPADŁ w fazie A'%(g0deg,QA,thmax)); continue
        st,t,maxa,maxq,minh,gs,th=a
        b=phaseB(st,t)
        print('γ0 %2d QA %5d θmax %d: koniec A t %3.0f s h %4.1f km γ %4.1f° V %4.0f, max α %4.1f°, max q %3.0f kPa, min h %4.1f -> %s'%(g0deg,QA,thmax,t,(st[0]-R)/1000,gs,math.hypot(st[2]-0,st[1]),maxa,maxq/1000,minh/1000, 'orbita apo %.0f pe %.0f, zapas II st. %.0f m/s'%(b[0],b[1],b[3]) if b else 'brak orbity'))
