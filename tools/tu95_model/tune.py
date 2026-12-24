import sys; sys.path.insert(0,__import__('os').path.dirname(__file__)); from fit import *
V=[(1,1,0),(2,1,0.5),(3,0.6,0),(2,0.6,0.5),(3,1,0.5),(3,0.6,0.5)]
def score(g):
    worst=0; detail=[]
    for Ik,ek,lag in V:
        r=run2(lambda t,h,x,V_,vs:-4.2,gains=g,Iк=Ik,ek=ek,lag=lag,T=100)
        e=np.abs(r[:,1]+4.2)
        s=e[40:].max()             # ile zostaje po 40 s
        detail.append(s); worst=max(worst,s)
    return worst,detail
import itertools
res=[]
for kp,ki,kd in itertools.product((2,3,4,6),(0.1,0.25,0.5,1),(0.005,0.5,1,2)):
    w,d=score((kp,ki,kd)); res.append((w,(kp,ki,kd),d))
res.sort()
print('domyślne', score((2,1,0.005)))
for r in res[:12]: print('%.2f'%r[0], r[1], ' '.join('%.2f'%v for v in r[2]))
