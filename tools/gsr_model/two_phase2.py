# 27.12: model rakiety Spirali z siłą nośną i oporem dopasowanymi do lotu 27.12 01:49 (T+9…60 s):
#   L = q·53·α [N], D = q·(4,43 + 96,4·α²) [N]. Dwie fazy: I st. „climb” (nos = min(P, γ + QA/q), obrót ≤ 2°/s) do wypalenia,
#   II st. jak PVG (θ = th2 − k2·t, najlepsze). Stan zapłonu z logu: h 32,8 km, tor 6,4°, V 1616 m/s, nos 6,5°.
import math, sys, io, contextlib
with contextlib.redirect_stdout(io.StringIO()):
    from air2 import rho, R, mu, g0, wE
CLS, CD0, KI = 53.0, 4.43, 96.4
vrot=wE*R*math.cos(math.radians(49.5))*math.sin(math.radians(72))
def step(st,th,T,dt):
    r,vr,vt,m,fuel,stg=st; h=r-R; vsx=vt-vrot; V=math.hypot(vsx,vr); q=0.5*rho(h)*V*V; gs=math.atan2(vr,vsx); a=th-gs
    L=q*CLS*a/1000; D=q*(CD0+KI*a*a)/1000; gg=mu/r**2
    ar=(T*math.sin(th)+L*math.cos(gs)-D*math.sin(gs))/m-gg+vt*vt/r
    at=(T*math.cos(th)-L*math.sin(gs)-D*math.cos(gs))/m-vr*vt/r
    vr+=ar*dt; vt+=at*dt; r+=vr*dt
    if T>0: md=T/(455*g0)*dt; fuel-=md; m-=md
    return [r,vr,vt,m,fuel,stg]
def run(h0,g0d,V0,P,QA,th2,k2,th_init=6.5,coast=2.0,trace=None):
    gam=math.radians(g0d); st=[R+h0,V0*math.sin(gam),V0*math.cos(gam)+vrot,57.0,31.7,1]
    t=0;dt=0.1;t2=None;burn=None;th=math.radians(th_init);amax=0
    while t<1200:
        h=st[0]-R; vsx=st[2]-vrot; V=math.hypot(vsx,st[1]); q=0.5*rho(h)*V*V; gs=math.atan2(st[1],vsx)
        if st[5]==1 and st[4]<=0: st[5]=2; st[3]-=4.65; st[4]=14.0; t2=t; burn=(h/1000,math.degrees(gs),V,t)
        if st[5]==2 and st[4]<=0: return None
        if st[5]==1:
            want=min(math.radians(P), gs+QA/max(q,1)); th+=max(-math.radians(2)*dt,min(math.radians(2)*dt,want-th)); T=980
        else:
            T=0 if t-t2<coast else 245; th=max(gs-math.radians(30), math.radians(th2-k2*(t-t2)))
        if q>500: amax=max(amax,abs(math.degrees(th-gs)))
        if trace is not None and abs(t-round(t))<0.05 and round(t)%10==0: trace.append((round(t),h/1000,math.degrees(gs),V,math.degrees(th)))
        st=step(st,th,T,dt); t+=dt
        if st[0]-R<20000: return None
        r,vr,vt=st[0],st[1],st[2]; E=0.5*(vr*vr+vt*vt)-mu/r
        if E<0 and st[5]==2:
            a_=-mu/(2*E); e=math.sqrt(max(0,1+2*E*(r*vt)**2/mu**2)); pe=a_*(1-e)-R; ap=a_*(1+e)-R
            if pe>180000: return (ap/1000,pe/1000,455*g0*math.log(st[3]/(st[3]-st[4])),burn,amax,t)
    return None
def best(h0,g0d,V0,P,QA):
    b=None
    for th2 in range(-10,40,2):
        for k2 in [x*0.01 for x in range(0,30,2)]:
            r=run(h0,g0d,V0,P,QA,th2,k2)
            if r and r[0]<450 and (b is None or r[2]>b[0][2]): b=(r,th2,k2)
    return b
if __name__=='__main__':
    # sprawdzenie: odtworzenie T+10…60 lotu 01:49 (nos 35°, QA 8000)
    tr=[]; run(32800,6.4,1616,35,8000,0,0,trace=tr)
    print('odtworzenie lotu (T log = t+5,2):', ' | '.join('T+%.0f h %.1f tor %.1f V %.0f'%(t+5.2,h,g,V) for t,h,g,V,_ in tr[:6]))
    print('log:                          T+10 h 33.6 tor 5.4 V 1689 | T+20 h 35.3 tor 6.2 V 1795 | T+30 h 37.6 tor 8.0 V 1879 | T+40 h 40.6 tor 9.3 V 1990 | T+50 h 44.1 tor 10.3 V 2121 | T+60 h 48.1 tor 11.0 V 2272')
    for P,QA in [(20,8000),(25,8000),(30,8000),(35,8000),(25,4000),(30,4000),(35,4000),(30,2000),(40,2000)]:
        b=best(32800,6.4,1616,P,QA)
        if b: r=b[0]; print('I st.: nos ≤%2d°, QA %5d: wypalenie T+%.0f %3.0f km, tor %4.1f°, V %4.0f | orbita %3.0f×%3.0f km, zapas II st. %4.0f m/s, α max %2.0f° (II st. nos %d° −%.2f°/s)'%(P,QA,r[3][3]+5.2,r[3][0],r[3][1],r[3][2],r[0],r[1],r[2],r[4],b[1],b[2]))
        else: print('I st.: nos ≤%2d°, QA %5d: BRAK ORBITY'%(P,QA))
