import re, sys, numpy as np
def mul(a,b):
    x1,y1,z1,w1=a; x2,y2,z2,w2=b
    return np.array([w1*x2+x1*w2+y1*z2-z1*y2, w1*y2-x1*z2+y1*w2+z1*x2, w1*z2+x1*y2-y1*x2+z1*w2, w1*w2-x1*x2-y1*y2-z1*z2])
inv=lambda q: np.array([-q[0],-q[1],-q[2],q[3]])
def rot(q,v):
    u=np.array(q[:3]); w=q[3]; return v+2*np.cross(u,np.cross(u,v)+w*v)
def fix(path, only):
    s=open(path,encoding='utf-8').read()
    i=s.index('\nPART\n{'); head=s[:i+1]; blocks=re.split(r'\n(?=PART\n\{)',s[i+1:])
    ids=[re.search(r'\n\tpart = (\S+)',b).group(1) for b in blocks]
    par={c:ids[k] for k,b in enumerate(blocks) for c in re.findall(r'\n\tlink = (\S+)',b)}
    P={i:np.array([float(x) for x in re.search(r'\n\tpos = (.*)',b).group(1).split(',')]) for i,b in zip(ids,blocks)}
    Q={i:np.array([float(x) for x in re.search(r'\n\trot = (.*)',b).group(1).split(',')]) for i,b in zip(ids,blocks)}
    f=lambda v:','.join(repr(float(round(x,7))) for x in v)
    out=[]
    for i,b in zip(ids,blocks):
        if any(re.match(o,i) for o in only):
            if i in par:
                p=par[i]; lp=rot(inv(Q[p]),P[i]-P[p]); lq=mul(inv(Q[p]),Q[i])
            else:
                lp=P[i]; lq=Q[i]
            for k,v in (('attPos','0,0,0'),('attPos0',f(lp)),('attRot',f(lq)),('attRot0',f(lq))):
                b,n=re.subn(r'(\n\t'+k+r' = ).*',lambda m:m.group(1)+v,b,count=1); assert n==1,(i,k)
            print('  %-42s parent %-42s local %s'%(i,par.get(i,'-'),f(lp)))
        out.append(b)
    open(path,'w',encoding='utf-8').write(head+'\n'.join(out)+('' if out[-1].endswith('\n') else '\n'))
ADP=[r'mirdockingmodule1_',r't\.dp_4226907191',r'Panel1p5_4262365352',r'Buran\.DOCKING\.PORT_4278861308']
print('ADAPTER:'); fix('ADAPTER BURAN-SALUT.craft', ADP)
print('TKS+ADAPTER:'); fix('TKS + ADAPTER BURAN-SALUT.craft', ADP+[r't\.dp_4293943912',r'rn\.tks\.fairing_',r'rn\.tks_4293945334'])
