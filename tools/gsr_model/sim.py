import sys, math, numpy as np
import os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); from model import *
A=np.loadtxt(os.path.join(os.path.dirname(os.path.abspath(__file__)),'atm.csv'),delimiter=',')
def rho(h): return float(np.exp(np.interp(h,A[:,0],np.log(A[:,1]))))
def snd(h): return float(np.interp(h,A[:,0],A[:,2]))
DQ=[(0,5.0),(0.8,5.28),(1.1,7.26),(1.4,5.39),(1.7,4.0),(2.0,3.27),(2.3,3.08),(2.6,2.92),(2.9,2.79),(3.2,2.71),(3.5,2.55),(4.1,2.57),(4.7,2.55),(7,2.6)]
SL=[(0,550),(1.4,556),(2,606),(3,670),(4,754),(4.7,764),(7,780)]
def dq(M): return np.interp(M,[a for a,b in DQ],[b for a,b in DQ])
def sl(M): return np.interp(M,[a for a,b in SL],[b for a,b in SL])
def qT(M,q0=22,m0=0.85,q1=42,m1=2.0):
    if M<=m0: return q0
    if M>=m1: return q1
    return q0+(q1-q0)*(M-m0)/(m1-m0)
def hFor(rhoT):
    lo,hi=-5000,60000
    for _ in range(40):
        mid=(lo+hi)/2
        if rho(mid)>rhoT: lo=mid
        else: hi=mid
    return (lo+hi)/2
def run(dragK=1.0, thrK=1.0, endM=6.0, qmax=50, dt=0.1, log=False, limiter=True, vsMax=60, kH=0.02, tau=2.0):
    h,V,g_,m=185.0,212.0,math.radians(4.3),109.4
    t=0; vsC=V*math.sin(g_); htPrev=None; dht=0; x=0; maxq=0; maxn=0; warn=None; cap=1.0; out=[]
    while t<1500:
        r=rho(h); a=snd(h); M=V/a; q=0.5*r*V*V/1000
        qt=qT(M)
        ht=hFor(2*qt*1000/(V*V))
        if htPrev is not None: dht+=min(1,dt/2.0)*((ht-htPrev)/dt-dht)
        htPrev=ht
        vsT=dht+kH*(ht-h)
        vsT=max(-15,min(vsMax,vsT))
        rate=max(0.5,min(2.0,V*0.004))
        vsC+=max(-rate*dt,min(rate*dt,vsT-vsC))
        # MechJeb VS hold -> gamma
        gT=math.asin(max(-1,min(1,vsC/V)))
        gdot=(gT-g_)/tau
        nz=1+V*gdot/9.81
        nz=max(-0.5,min(2.5,nz)); gdot=(nz-1)*9.81/V
        # throttle: speed hold cap at 1.15 qT, limiter
        Vcap=math.sqrt(2*1.15*qt*1000/r)
        thr=max(0,min(1,1-(V-Vcap)/30))
        if limiter:
            qp=q
            if qp>qmax*0.97: cap=max(0,cap-0.3*dt)
            else: cap=min(1,cap+0.1*dt)
            thr=min(thr,cap)
        T=thrust(M,r)*thrK*thr
        cl=m*9.81*math.cos(g_)/(q*sl(M))
        D=q*dq(M)*dragK
        gg=9.81*(6371/(6371+h/1000))**2
        V+=(T-D)/m*dt - gg*math.sin(g_)*dt
        g_+=gdot*dt; h+=V*math.sin(g_)*dt; x+=V*math.cos(g_)*dt
        m-=2.56e-5*T*dt; t+=dt
        maxq=max(maxq,q) if M>2.2 else maxq; maxn=max(maxn,nz)
        if log and abs(t%20)<dt/2: out.append((t,h,M,q,qt,V*math.sin(g_),thr,m,T))
        if M>=endM or h>=30000: break
    return t,h,M,q,m,x,maxq,maxn,out
if __name__=='__main__':
    t,h,M,q,m,x,mq,mn,out=run(log=True)
    for o in out: print('t %4.0f h %5.1f km M %.2f q %4.1f (cel %4.1f) vs %5.1f thr %.2f m %.1f T %.0f'%(o[0],o[1]/1000,o[2],o[3],o[4],o[5],o[6],o[7],o[8]))
    print('KONIEC t %.0f h %.1f km M %.2f q %.1f m %.1f droga %.0f km, max q (M>2.2) %.1f, max nz %.2f'%(t,h/1000,M,q,m,x/1000,mq,mn))
    for dk,tk in [(1.2,1),(1.4,1),(1,0.85),(1.3,0.85)]:
        r=run(dragK=dk,thrK=tk); print('drag x%.1f thrust x%.2f -> t %.0f h %.1f M %.2f q %.1f m %.1f maxq %.1f nz %.2f'%(dk,tk,r[0],r[1]/1000,r[2],r[3],r[4],r[6],r[7]))
