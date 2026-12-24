import sys; sys.path.insert(0,__import__('os').path.dirname(__file__)); import math, numpy as np
from sim import PID; from model import Tu, G
P=dict(steep=3,aim=-300,flareH=30,flareDeg=1.5,flareTd=450,flareFinal=8,tdVs=0.8,flareTime=4,flareFinalTime=1.5,flareEasK=1.18,appEasK=1.35,vSt=52.5)
def land(gains=(2,1,0.005),Ik=1,ek=1,lag=0,flaps=30,CdA=20,T=200,h0=480,V0=80,dt=0.02,vsDist=0.0,lagT=0):
    p=Tu(flaps=flaps,CdA=CdA,Tmax=210); p.I*=Ik
    tp=math.tan(math.radians(P['steep']))
    d0=h0/tp+P['aim']; x=-d0           # x: wzdłuż osi, próg w 0
    a0,dl0=p.trim(V0,h0); V=V0; gam=-math.atan(tp)+vsDist/V0; th=math.radians(a0)+gam; q=0; h=h0
    delta=dl0; pid=PID(*gains); pid.I=(dl0/ek/25*100)/gains[1]; buf=[0.0]*max(1,int(lag/dt))
    acc=PID(0.5,0.5,0.005); thr=0.0; thrc=0; Vp=V; out=[]; phase=''
    for k in range(int(T/dt)):
        t=k*dt; rho=1.225; Q=0.5*rho*V*V; vs=V*math.sin(gam); d=-x; hr=h
        sink=max(0,-vs); flH=max(P['flareH'],sink*P['flareTime']); flF=max(P['flareFinal'],sink*P['flareFinalTime'])
        vh=V*math.cos(gam)
        if hr<flF: vsT=-max(P['tdVs'],hr*0.1); phase='fin'
        elif h<flH: tf=math.tan(math.radians(P['flareDeg'])); ht=(d+P['flareTd'])*tf; vsT=max(-vh*tf+0.15*(ht-h),-30); phase='flare'
        else: ht=(d-P['aim'])*tp; vsT=min(0,-vh*tp+0.08*(ht-h)); phase='path'
        easT=(P['flareEasK'] if phase!='path' else P['appEasK'])*P['vSt']
        pitch=math.degrees(th); tgt=max(-15,min(20,pitch+(vsT-vs)/V*57.2958))
        sp=max(-1,min(1,pid(tgt-pitch,dt)/100)); buf.append(sp); spd=buf.pop(0)
        delta+=max(-40*dt,min(40*dt,spd*25*ek-delta))
        if phase=='fin': thrc=0
        else:
            a=(V-Vp)/dt; at=(easT-V)/4; thrc=max(0,min(1,acc(at-a,dt)))
        Vp=V; thr+=(thrc-thr)*min(1,dt/2)
        alpha=th-gam; L,D,M=p.forces(V,alpha,q,delta,Q,V/340); Tt=p.Tmax*thr*max(0.3,1-V/250)
        V+=((Tt*math.cos(alpha)-D)*1000/p.m-G*math.sin(gam))*dt
        gam+=((L+Tt*math.sin(alpha))*1000/(p.m*V)-G*math.cos(gam)/V)*dt
        q+=M*1000/p.I*dt; th+=q*dt; h+=V*math.sin(gam)*dt; x+=V*math.cos(gam)*dt
        if k%int(1/dt)==0: out.append((t,h,vs,vsT,V*3.6,pitch,phase))
        if h<=0: return dict(vs=vs,x=x,V=V*3.6,pitch=pitch,trace=out)
    return dict(vs=None,x=x,V=V*3.6,pitch=pitch,trace=out)
if __name__=='__main__':
    for g in ((2,1,0.005),(4,0.5,1)):
        for var in ((1,1,0),(2,1,0.5),(3,0.6,0),(2,0.6,0.5),(3,1,0.5)):
            r=land(g,*var,vsDist=6)
            print(g,var,'przyziemienie: opadanie %s m/s, %.0f m za progiem, %.0f km/h, pochylenie %.1f°'%(('%.1f'%r['vs']) if r['vs'] is not None else '-',r['x'],r['V'],r['pitch']))
