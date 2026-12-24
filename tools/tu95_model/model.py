# Tu-95 – model podłużny (3 st. swobody) w aerodynamice KSP (stock), do strojenia autopilota MechJeba offline.
import math, numpy as np
def herm(keys,x):
    # krzywa KSP (Hermite) – keys: (t,v,in,out)
    if x<=keys[0][0]: return keys[0][1]
    for (t0,v0,i0,o0),(t1,v1,i1,o1) in zip(keys,keys[1:]):
        if x<=t1:
            d=t1-t0; s=(x-t0)/d; h00=2*s**3-3*s**2+1; h10=s**3-2*s**2+s; h01=-2*s**3+3*s**2; h11=s**3-s**2
            return h00*v0+h10*d*o0+h01*v1+h11*d*i1
    return keys[-1][1]
LIFT=[(0,0,0,1.965926),(0.258819,0.5114774,1.990092,1.905806),(0.5,0.9026583,0.7074468,-0.7074468),(0.7071068,0.5926583,-2.087948,-1.990095),(1,0,-2.014386,-2.014386)]
MACH=[(0,1,0,0),(0.3,0.5,-1.671345,-0.8273422),(1,0.125,-0.0005291355,-0.02625772)]
def lc(a):  # a [rad] -> siła względna ze znakiem
    s=math.sin(abs(a)); return math.copysign(herm(LIFT,min(1,s)),a)
G=9.81
class Tu:
    def __init__(s,mass=112.7,flaps=0.0,**kw):
        s.m=mass*1000; s.I=9.5e6*mass/112.7
        s.dLCw=48.0; s.zw=-0.7; s.iw=math.radians(3.0)
        s.dLCt=2.8; s.dLCe=3.2; s.zt=-21.4
        s.flapsK=1.0; s.flaps=flaps; s.flapMom=-7.0          # klapy: przyrost kąta skrzydła (efektywny)
        s.CdA=44.0; s.Tmax=472.0; s.elevMax=25.0; s.elevRate=40.0
        s.__dict__.update(kw)
    def forces(s,V,alpha,q,delta,Q,mach):
        lm=herm(MACH,mach)
        fl=math.radians(s.flaps)*0.127*s.flapsK            # klapy: jakby skrzydło miało większy kąt
        Lw=Q*0.036*s.dLCw*lc(alpha+s.iw+fl)*lm
        at=alpha - q*s.zt/V                                  # ogon za środkiem masy: +q zwiększa kąt na ogonie
        Lt=Q*0.036*(s.dLCt*lc(at)+s.dLCe*lc(at-math.radians(delta)))*lm   # delta>0: krawędź w górę (nos w górę)
        Mo=Lw*s.zw + Lt*s.zt - Q*0.036*s.dLCw*lm*0.0          # kN·m, + = nos w górę (z w przód)
        # klapy: moment nurkujący (siła za środkiem masy)
        Mo+= -Q*0.036*8*lc(fl)*lm*s.flapMom
        L=Lw+Lt; D=Q*s.CdA/1000+abs(L)*0.0
        return L,D,Mo
    def trim(s,V,h=100):
        rho=1.225*math.exp(-h/8500); Q=0.5*rho*V*V; mach=V/340
        # szukaj alpha, delta: L=W, M=0
        W=s.m*G/1000
        a=0.05;d=0.0
        for _ in range(200):
            L,D,M=s.forces(V,a,0,d,Q,mach)
            L2,_,M2=s.forces(V,a+1e-4,0,d,Q,mach); L3,_,M3=s.forces(V,a,0,d+1e-3,Q,mach)
            J=np.array([[(L2-L)/1e-4,(L3-L)/1e-3],[(M2-M)/1e-4,(M3-M)/1e-3]])
            dx=np.linalg.solve(J,[W-L,-M]); a+=dx[0]; d+=dx[1]
        return math.degrees(a),d
if __name__=='__main__':
    t=Tu()
    for V in (250,280,300,350,400):
        a,d=t.trim(V/3.6); print('113 t klapy 0  %d km/h: alfa %.1f°, ster %.1f° (nos w górę +)'%(V,a,d))
