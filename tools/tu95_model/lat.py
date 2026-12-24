import math, numpy as np, sys
sys.path.insert(0,__import__('os').path.dirname(__file__)); from sim import PID
def latsim(gains=(0.5,0.02,0.5), hgain=2.0, rollLim=30, T=150, Ixx=8e6, ailk=1.0, Lpk=1.0, lag=0.0, V=85, e0=0.0, psi0=0.0, leg=0.0, xtk=2500, dt=0.02, rate=0):
    Q=0.5*1.18*V*V; lm=0.6
    Lda=Q*0.036*2.2*1.966*math.radians(1)*lm*2*14*ailk      # kN·m na stopień lotki
    Lp=Q*0.036*1.966*lm*6360/V*Lpk                           # kN·m na rad/s
    phi=0; p=0; psi=psi0; y=e0; pid=PID(*gains); buf=[0.0]*max(1,int(lag/dt)); da=0; out=[]
    for k in range(int(T/dt)):
        t=k*dt
        hdgT=leg-math.degrees(math.atan2(y,xtk))
        err=((hdgT-psi+540)%360)-180
        rt=0 if abs(err)<0.2 else max(-rollLim,min(rollLim,err*hgain))
        if rate>0:  # ograniczenie szybkości zmiany zadanego przechylenia
            pass
        re=rt-math.degrees(phi)
        sr=max(-1,min(1,pid(re,dt)/100)); buf.append(sr); sr=buf.pop(0)
        dc=sr*20; da+=max(-50*dt,min(50*dt,dc-da))
        pd=(Lda*da - Lp*p)*1000/Ixx
        p+=pd*dt; phi+=p*dt
        psi+=math.degrees(9.81/V*math.tan(phi))*dt
        y+=V*math.sin(math.radians(psi-leg))*dt
        if k%int(1/dt)==0: out.append((t,math.degrees(phi),psi,y,sr,hdgT))
    return np.array(out)
if __name__=='__main__':
    for g,hg in (((0.5,0.02,0.5),2.0),):
        r=latsim(g,hg,psi0=-90,T=120)   # zakręt 90°
        print('zakręt 90°: przechylenie',' '.join('%.0f'%v for v in r[::3,1]))
        print('            kurs      ',' '.join('%.0f'%v for v in r[::3,2]))
