import numpy as np, math
mu=3.986004418e14; R=6371e3; Trot=86164.1; mu_m=4.9e12
sw=lambda v: np.array([v[0],v[2],v[1]])   # zup -> świat (KSP .xzy)
def cross(a,b): return np.cross(a,b)        # Unity Vector3d.Cross = ten sam wzór
lat0,lon0=45.92,63.34
def surf_zup(lat,lon,t): # obrót Ziemi wokół +z, na wschód
    th=math.radians(lon)+2*math.pi*t/Trot; la=math.radians(lat)
    return R*np.array([math.cos(la)*math.cos(th),math.cos(la)*math.sin(th),math.sin(la)])
def GWSP(lat,lon,t=0): return sw(surf_zup(lat,lon,t))   # świat „teraz” (t=0)
# Księżyc: kołowa, nachylenie 23°, LAN 40°, prograde
am=384400e3; nm=math.sqrt(3.986e14/am**3); inc=math.radians(23); LAN=math.radians(40)
def moon_zup(t,ph0=1.0):
    u=ph0+nm*t
    x=np.array([math.cos(u),math.sin(u),0])
    Ri=np.array([[1,0,0],[0,math.cos(inc),-math.sin(inc)],[0,math.sin(inc),math.cos(inc)]])
    Rl=np.array([[math.cos(LAN),-math.sin(LAN),0],[math.sin(LAN),math.cos(LAN),0],[0,0,1]])
    return am*(Rl@Ri@x)
axis_w=sw(np.array([0,0,1.0])); moon_w0=sw(moon_zup(0))
hand=1
def MoonDirAt(ut):
    mz0=moon_zup(0); mz=moon_zup(ut)
    az1=np.array([0,0,1.0]); az2=mz0-az1*np.dot(az1,mz0); az2/=np.linalg.norm(az2); az3=np.cross(az1,az2)
    bw1=axis_w/np.linalg.norm(axis_w); bw2=moon_w0-bw1*np.dot(bw1,moon_w0); bw2/=np.linalg.norm(bw2); bw3=cross(bw1,bw2)*hand
    v=np.dot(mz,az1)*bw1+np.dot(mz,az2)*bw2+np.dot(mz,az3)*bw3; return v/np.linalg.norm(v)
def Lat(pw):
    pz=np.array([pw[0],pw[2],pw[1]]); return math.degrees(math.asin(pz[2]/np.linalg.norm(pz))), math.degrees(math.atan2(pz[1],pz[0]))
def ParkN(inc_d,ut):
    dl=360*ut/Trot; p0=GWSP(lat0,lon0+dl); up=p0/np.linalg.norm(p0)
    e=GWSP(lat0,lon0+dl+0.01)-p0; e/=np.linalg.norm(e); n_=GWSP(lat0+0.01,lon0+dl)-p0; n_/=np.linalg.norm(n_)
    sb=min(1,math.cos(math.radians(inc_d))/math.cos(math.radians(lat0)))
    d=math.sqrt(1-sb*sb)*n_+sb*e; c=cross(up,d); return c/np.linalg.norm(c)
m0=MoonDirAt(0); m1=MoonDirAt(3600); mlat,mlon=Lat(moon_w0)
eM=GWSP(mlat,mlon+0.01)-GWSP(mlat,mlon); 
if np.dot(m1-m0,eM)<0: hand=-1
print('skrętność',hand)
r1=R+220e3; a=(r1+am)/2; tTr=math.pi*math.sqrt(a**3/mu); coast=3600
f=lambda t: np.dot(ParkN(51.6,t),MoonDirAt(t+coast+tTr))
t0=600; f0=f(t0); roots=[]
t1=t0+120
while t1<2*86400:
    f1=f(t1)
    if np.sign(f1)!=np.sign(f0):
        lo,hi,flo=t0,t1,f0
        for k in range(40):
            m=(lo+hi)/2; fm=f(m)
            if np.sign(fm)==np.sign(flo): lo,flo=m,fm
            else: hi=m
        roots.append((lo+hi)/2)
    t0,f0=t1,f1; t1+=120
print('okna [h]:',[round(r/3600,2) for r in roots])
# niezależne sprawdzenie w zup: start o L, statek na NE, płaszczyzna; Księżyc w chwili przylotu
for L in roots:
    p=surf_zup(lat0,lon0,L); up=p/np.linalg.norm(p); k=np.array([0,0,1.0])
    east=np.cross(k,up); east/=np.linalg.norm(east); north=np.cross(up,east)
    sb=math.cos(math.radians(51.6))/math.cos(math.radians(lat0)); d=math.sqrt(1-sb*sb)*north+sb*east
    nz=np.cross(up,d); nz/=np.linalg.norm(nz)
    incl=math.degrees(math.acos(abs(nz[2])))
    mz=moon_zup(L+coast+tTr); off=math.degrees(math.asin(np.dot(nz,mz/np.linalg.norm(mz))))
    print('L=%.2f h: nachylenie płaszczyzny %.2f°, Księżyc przy przylocie %.3f° od płaszczyzny'%(L/3600,incl,off))
# a bez okna (start teraz):
p=surf_zup(lat0,lon0,0); up=p/np.linalg.norm(p); east=np.cross([0,0,1.0],up); east/=np.linalg.norm(east); north=np.cross(up,east)
d=math.sqrt(1-sb*sb)*north+sb*east; nz=np.cross(up,d); nz/=np.linalg.norm(nz); mz=moon_zup(coast+tTr)
print('start teraz: %.1f°'%math.degrees(math.asin(np.dot(nz,mz/np.linalg.norm(mz)))), 'przelot %.2f d'%(tTr/86400))
