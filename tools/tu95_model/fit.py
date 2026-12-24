import sys; sys.path.insert(0,__import__('os').path.dirname(__file__)); import model, math, numpy as np
from sim import PID
from model import Tu, G
def run2(vsfun,T=120,V0=80,h0=480,gains=(2,1,0.005),Iк=1.0,ek=1.0,lag=0.0,vs0=6.5,flaps=7.5,dt=0.02,spd=71,vsT_lag=0):
    p=Tu(flaps=flaps,CdA=14.8,Tmax=210); p.I*=Iк
    orig=p.forces
    a0,d0=p.trim(V0,h0)
    V=V0; gam=math.asin(vs0/V0); th=math.radians(a0)+gam; q=0;h=h0;x=0
    # ster: skuteczność ek (mniejsza = trzeba więcej wychylenia) – trym dalej z modelu
    delta=d0; pid=PID(*gains); pid.I=(d0/ek/25*100)/gains[1]
    buf=[0.0]*max(1,int(lag/dt)); out=[]
    acc=PID(0.5,0.5,0.005); thr=0
    for k in range(int(T/dt)):
        rho=1.225*math.exp(-h/8500); Q=0.5*rho*V*V; vs=V*math.sin(gam)
        vsT=vsfun(k*dt,h,x,V,vs); pitch=math.degrees(th)
        tgt=max(-15,min(20,pitch+(vsT-vs)/V*57.2958)); sp=max(-1,min(1,pid(tgt-pitch,dt)/100))
        buf.append(sp); spd_=buf.pop(0)
        dc=spd_*25*ek; delta+=max(-40*dt,min(40*dt,dc-delta))
        alpha=th-gam; L,D,M=p.forces(V,alpha,q,delta,Q,V/340)
        Tt=p.Tmax*thr*max(0.3,1-V/250)
        V+=((Tt*math.cos(alpha)-D)*1000/p.m-G*math.sin(gam))*dt
        gam+=((L+Tt*math.sin(alpha))*1000/(p.m*V)-G*math.cos(gam)/V)*dt
        q+=M*1000/p.I*dt; th+=q*dt; h+=V*math.sin(gam)*dt; x+=V*math.cos(gam)*dt
        if k%int(1/dt)==0: out.append((k*dt,vs,sp,delta,V,h))
    return np.array(out)
def damp(vs, mean=None):
    # stosunek kolejnych półokresów (amplituda wokół średniej z końca)
    m=np.mean(vs[-30:]) if mean is None else mean; e=vs-m
    pk=[]; 
    for i in range(1,len(e)-1):
        if (e[i]>e[i-1] and e[i]>=e[i+1]) or (e[i]<e[i-1] and e[i]<=e[i+1]):
            if abs(e[i])>0.3: pk.append(abs(e[i]))
    return pk
if __name__=='__main__':
    real=[6.6,-15.8,4.6,-12.5,2.6,-10.2,0.6,-6.6]
    print('lot:',[abs(v+4.5) for v in real])
    for Ik in (1,2,3):
        for ek in (1,0.6,0.4):
            for lag in (0,0.5,1.0):
                r=run2(lambda t,h,x,V,vs:-4.2,Iк=Ik,ek=ek,lag=lag)
                pk=damp(r[:,1],-4.2)
                print('I×%d ster×%.1f opóźn %.1f s:'%(Ik,ek,lag),' '.join('%.1f'%v for v in pk[:8]))
