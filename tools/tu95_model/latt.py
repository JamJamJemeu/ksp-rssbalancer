import sys; sys.path.insert(0,__import__('os').path.dirname(__file__)); from lat import *; import itertools
VAR=[(1,1,1,0),(2,0.6,1,0.3),(0.7,1.5,1,0),(2,1,0.7,0.5),(1,0.6,1.3,0.3),(1.5,1,1,0.5)]
def sc(g,hg):
    w=0; d=[]
    for Ik,ak,lk,lag in VAR:
        r=latsim(g,hg,psi0=-90,T=120,Ixx=8e6*Ik,ailk=ak,Lpk=lk,lag=lag)
        psi=r[:,2]; ov=max(0,psi.max()); res=np.abs(r[60:,2]).max()+np.abs(r[60:,3]).max()/100
        s=ov+res; d.append('%.0f/%.1f'%(ov,res)); w=max(w,s)
    return w,d
print('domyślne', sc((0.5,0.02,0.5),2.0))
res=[]
for kp,ki,kd,hg in itertools.product((0.5,1,2,3,4),(0,0.02,0.1),(0.5,1,2,4),(0.6,1.0,1.5,2.0)):
    w,d=sc((kp,ki if ki>0 else 1e-6,kd),hg); res.append((w,(kp,ki,kd,hg),d))
res.sort()
for r in res[:10]: print('%.1f'%r[0],r[1],' '.join(r[2]))
