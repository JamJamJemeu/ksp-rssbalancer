import math, numpy as np, sys
sys.path.insert(0,__import__('os').path.dirname(__file__)); from model import *
class PID:
    def __init__(s,kp,ki,kd): s.kp,s.ki,s.kd=kp,ki,kd; s.I=0; s.pe=None
    def __call__(s,e,dt):
        s.I+=e*dt; s.I=max(-100/s.ki,min(100/s.ki,s.I)) if s.ki>0 else 0
        d=0 if s.pe is None else (e-s.pe)/dt; s.pe=e
        return s.kp*e+s.ki*s.I+s.kd*d
def run(vsfun, T=200, V0=85, h0=500, gains=(2,1,0.005), spd=None, plane=None, dt=0.02, vsSmooth=0.0, pitchLim=(15,20), log=False, thr0=0.4, vs0=0.0):
    p=plane or Tu()
    a0,d0=p.trim(V0,h0)
    V=V0; gam=math.asin(vs0/V0); th=math.radians(a0)+gam; q=0; h=h0; x=0
    delta=d0; thr=thr0; thrc=thr0
    pid=PID(*gains); pid.I=(d0/25*100)/gains[1] if gains[1]>0 else 0
    acc=PID(0.5,0.5,0.005); acc.I=thr0/0.5; Vp=V
    out=[]; vsT_s=None
    for k in range(int(T/dt)):
        t=k*dt
        rho=1.225*math.exp(-h/8500); Q=0.5*rho*V*V
        vs=V*math.sin(gam)
        vsT=vsfun(t,h,x,V,vs)
        if vsSmooth>0:
            vsT_s=vsT if vsT_s is None else vsT_s+max(-vsSmooth*dt,min(vsSmooth*dt,vsT-vsT_s)); vsT=vsT_s
        pitch=math.degrees(th)
        tgt=max(-pitchLim[0],min(pitchLim[1],pitch+(vsT-vs)/V*180/math.pi))
        err=tgt-pitch
        sp=max(-1,min(1,pid(err,dt)/100))
        dc=sp*p.elevMax; delta+=max(-p.elevRate*dt,min(p.elevRate*dt,dc-delta))
        if spd is not None:
            a=(V-Vp)/dt; Vp=V; at=(spd-V)/4; thrc=max(0,min(1,acc(at-a,dt)))
        thr+= (thrc-thr)*min(1,dt/2.0)
        alpha=th-gam
        L,D,M=p.forces(V,alpha,q,delta,Q,V/340)
        T_=p.Tmax*thr*max(0.3,1-V/250)
        F_t=(T_*math.cos(alpha)-D)*1000/p.m - G*math.sin(gam)
        F_n=(L+T_*math.sin(alpha))*1000/(p.m*V) - G*math.cos(gam)/V
        V+=F_t*dt; gam+=F_n*dt; q+=M*1000/p.I*dt; th+=q*dt
        h+=V*math.sin(gam)*dt; x+=V*math.cos(gam)*dt
        if k%int(0.5/dt)==0: out.append((t,h,vs,vsT,pitch,math.degrees(alpha),sp,delta,V*3.6,thr))
    return np.array(out)
if __name__=='__main__':
    # krąg: VS = 0.05*(500-h), start 430 m po wznoszeniu (jak w logu t=60 s)
    r=run(lambda t,h,x,V,vs: max(-15,min(15,0.05*(500-h))), T=150, V0=85, h0=430, spd=85, vs0=0)
    for row in r[::6]: print(' '.join('%7.1f'%v for v in row))
