# 27.12: dwie fazy – I st.: „climb” (nos = min(P, γ + QA/q)) do wypalenia; II st.: PVG (tu: najlepsze θ = th2 − k2·t, θ ≥ γ−30°)
# Stan zapłonu z lotu 27.12 01:49 (log rakiety T+5,2): h 32,8 km, tor 6,4°, V 1616 m/s.
import math, sys, io, contextlib
with contextlib.redirect_stdout(io.StringIO()):
    from air2 import rho, step, R, mu, g0, wE
def run(h0,g0d,V0,P,QA,th2,k2,coast=2.0):
    vrot=wE*R*math.cos(math.radians(49.5))*math.sin(math.radians(72))
    gam=math.radians(g0d); st=[R+h0,V0*math.sin(gam),V0*math.cos(gam)+vrot,57.39,32.0,1]
    t=0;dt=0.1;t2=None;qamax=0;amax=0;burn=None
    while t<1200:
        h=st[0]-R; vsx=st[2]-vrot; V=math.hypot(vsx,st[1]); q=0.5*rho(h)*V*V; gs=math.atan2(st[1],vsx)
        if st[5]==1 and st[4]<=0:
            st[5]=2; st[3]-=4.65; st[4]=14.0; t2=t; burn=(h/1000,math.degrees(gs),V)
        if st[5]==2 and st[4]<=0: return None
        if st[5]==1:
            th=min(math.radians(P), gs+QA/max(q,1)); T=980
        else:
            T=0 if t-t2<coast else 245
            th=max(gs-math.radians(30), math.radians(th2-k2*(t-t2)))
        a=th-gs; qamax=max(qamax,q*abs(a)); amax=max(amax,abs(math.degrees(a)) if q>500 else 0)
        st,_,_,_=step(st,th,T,dt); t+=dt
        if st[0]-R<20000: return None
        r,vr,vt=st[0],st[1],st[2]; E=0.5*(vr*vr+vt*vt)-mu/r
        if E<0:
            a_=-mu/(2*E); e=math.sqrt(max(0,1+2*E*(r*vt)**2/mu**2)); pe=a_*(1-e)-R; ap=a_*(1+e)-R
            if pe>180000 and st[5]==2:
                left=455*g0*math.log(st[3]/(st[3]-st[4]))
                return (ap/1000,pe/1000,left,burn,qamax,amax,t)
    return None
h0,g0d,V0=[float(x) for x in (sys.argv[1:4] if len(sys.argv)>3 else (32800,6.4,1616))]
for P in (25,30,35,40,45):
    b=None
    for th2 in range(-10,40,2):
        for k2 in [x*0.01 for x in range(0,30)]:
            r=run(h0,g0d,V0,P,8000,th2,k2)
            if r and r[0]<450 and (b is None or r[2]>b[0][2]): b=(r,th2,k2)
    if b:
        r=b[0]; print('nos I st. ≤%d°: wypalenie I st. %.0f km, tor %.1f°, V %.0f m/s | orbita %.0f×%.0f km, zapas II st. %.0f m/s, α max %.0f°, q·α max %.0f Pa·rad, czas %.0f s'%(P,r[3][0],r[3][1],r[3][2],r[0],r[1],r[2],r[5],r[4],r[6]))
    else: print('nos I st. ≤%d°: BRAK ORBITY'%P)
