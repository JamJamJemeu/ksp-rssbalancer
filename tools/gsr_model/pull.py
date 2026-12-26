import math,sys
sys.path.insert(0,'/tmp/gsr')
from sim import *
def pull(rate_deg=0.15,endg=10,start=(27700,1800,math.radians(0.3),99.0)):
    h,V,g,m=start; t=0; dt=0.1
    while t<300:
        r=rho(h) if h<30000 else 0.0186*math.exp(-(h-30000)/6800)
        a=snd(min(h,30000)); M=V/a; q=0.5*r*V*V/1000
        gT=math.radians(endg)
        g+=max(-math.radians(rate_deg)*dt,min(math.radians(rate_deg)*dt,gT-g))
        T=thrust(M,r); D=q*dq(M)
        V+=((T-D)/m-9.81*math.sin(g))*dt; h+=V*math.sin(g)*dt; m-=2.56e-5*T*dt; t+=dt
        nz=1+V*math.radians(rate_deg)/9.81 if g<gT else 1
        if g>=gT-1e-4: return t,h,V/a,q,math.degrees(g),T,nz
for rd in (0.1,0.15,0.25,0.4):
    for eg in (8,10,15):
        t,h,M,q,g,T,nz=pull(rd,eg); print('tempo %.2f°/s cel %2d°: po %3.0f s h %4.1f km M %.2f q %4.1f kPa ciąg %4.0f kN, przeciążenie %.2f g'%(rd,eg,t,h/1000,M,q,T,nz))
