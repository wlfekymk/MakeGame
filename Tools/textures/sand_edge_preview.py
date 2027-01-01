"""모래와 풀 땅의 경계(MGSandEdge.hlsl)를 Unity 없이 그려 본다. 왼쪽은 0.8.04, 오른쪽은 지금 식.
   python3 Tools/textures/sand_edge_preview.py 그림.png
   python3 Tools/textures/sand_edge_preview.py --blot   : ground.png가 바뀌면 C#이 읽는 ground_blot.bytes를 다시 만든다.
숫자는 MGSandEdge.hlsl, ForestDecor.SandEdge.cs와 같아야 한다. 경사가 고른 비탈로 그리고, 풀 포기와 소품, 그림자는 없다."""
import os, sys
import numpy as np
from PIL import Image
R=os.path.join(os.path.dirname(os.path.abspath(__file__)),'../../Assets/_Project/Resources/Textures/')
def lin(a):return np.where(a<=.04045,a/12.92,((a+.055)/1.055)**2.4)
def load(f,srgb=True):
    a=np.array(Image.open(R+f+'.png')).astype(np.float32)/255
    if srgb:a[...,:3]=lin(a[...,:3])
    m=[a]
    while m[-1].shape[0]>1:
        q=m[-1];m.append((q[::2,::2]+q[1::2,::2]+q[::2,1::2]+q[1::2,1::2])/4)
    return m
G=load('ground');T=load('turf_detail');S=load('sand')
def tex(M,u,v,px):  # px = uv footprint (per pixel)
    l=np.clip(np.log2(np.maximum(px*M[0].shape[0],1e-6)),0,len(M)-1);out=0
    l0=np.floor(l).astype(int);f=(l-l0)[...,None]
    def at(L):
        r=np.zeros(u.shape+(4,),np.float32)
        for k in np.unique(L):
            m=L==k;t=M[min(k,len(M)-1)];n=t.shape[0];x=u[m]*n-.5;y=(1-v[m])*n-.5;x0=np.floor(x).astype(int);y0=np.floor(y).astype(int);fx=(x-x0)[:,None];fy=(y-y0)[:,None]
            r[m]=(t[y0%n,x0%n]*(1-fx)+t[y0%n,(x0+1)%n]*fx)*(1-fy)+(t[(y0+1)%n,x0%n]*(1-fx)+t[(y0+1)%n,(x0+1)%n]*fx)*fy
        return r
    return at(l0)*(1-f)+at(np.minimum(l0+1,len(M)-1))*f
ss=lambda a,b,x:(lambda t:t*t*(3-2*t))(np.clip((x-a)/(b-a),0,1))
mix=lambda a,b,t:a*(1-t)+b*t
W=np.array([.2126,.7152,.0722])
def rot(x,z):return .7986*x-.6018*z,.6018*x+.7986*z
GC=lin(np.array([.541,.659,.310]))
def ground(x,z,px,near):
    rx,rz=rot(x,z);km=1/90
    macro=tex(G,x*km,z*km,px*km)[...,3];mid=tex(G,rx*km*5.3,rz*km*5.3,px*km*5.3)[...,3];bl=tex(G,z*km*2.37+.41,x*km*2.37+.41,px*km*2.37)[...,3]
    a=tex(G,x/3.2,z/3.2,px/3.2);b=tex(G,rx*.31/3.2,rz*.31/3.2,px*.31/3.2)
    t=mix(a,b,mix(.3,.7,ss(.35,.65,mid))[...,None])[...,:3]
    lush=np.clip(macro*.65+mid*.35,0,1)
    al=GC*t*mix(1,mix(np.array([1.04,1,.8]),np.array([.46,.66,.54]),ss(.24,.56,lush)[...,None]),.8)
    al=al*mix(1.06,.70,ss(.36,.6,mid*.6+(1-bl)*.4))[...,None];al=mix((al@W)[...,None],al,.86)
    e=ss(.58,.72,mid*.4+bl*.6)*.65
    pick=tex(G,x/23,z/23,px/23)[...,3];s=1/2.4;tx,tz=.4226*x-.9063*z,.9063*x+.4226*z
    q=mix(tex(T,x*s,z*s,px*s),tex(T,tx*s+.37,tz*s+.37,px*s),ss(.46,.54,pick)[...,None])
    al=al*mix(1,q[...,:3]*3,near[...,None]);e=np.clip(e*(1+(.6-q[...,3])*1.1*near),0,1)
    return mix(al,(al@W)[...,None]*np.array([1.45,.92,.52]),e[...,None]),q[...,3]
def render(mode,cam,look,sl=.10,W_=800,H_=450,ox=0):
    f=.5*H_/np.tan(np.radians(30));j,i=np.meshgrid(np.arange(W_),np.arange(H_))
    d=np.array(look)-np.array(cam);d=d/np.linalg.norm(d);r=np.cross([0,1,0],d);r/=np.linalg.norm(r);u=np.cross(d,r)
    v=d[None,None]*f+r*(j-W_/2+.5)[...,None]-u*(i-H_/2+.5)[...,None];v/=np.linalg.norm(v,axis=2)[...,None]
    t=np.where(v[...,1]<-.01,-cam[1]/np.minimum(v[...,1],-.01),400);t=np.minimum(t,120)
    x=cam[0]+v[...,0]*t+ox;z=cam[2]+v[...,2]*t;px=t/f/np.maximum(-v[...,1],.05)**.5
    near=1-ss(29,42,t);band=np.minimum((x-ox)*sl,9)-.0;span=np.clip((3.6 if mode else 3)*sl,.15,.9)
    e0=tex(G,x*.021+.19,z*.021+.19,px*.021)[...,3];e1=tex(G,z*.083,x*.083,px*.083)[...,3];e2=tex(G,x*.29+.37,z*.29+.37,px*.29)[...,3]
    st=tex(S,x*.25,z*.25,px*.25);rx,rz=rot(x,z);sw=tex(S,rx*.0925+.37,rz*.0925+.37,px*.0925)
    bw,bm,bf=[np.clip((e-.44)*3.2,-1,1) for e in(e0,e1,e2)]
    sand=st[...,:3]*mix(1,sw[...,1]/.85,.7)[...,None]*lin(np.array([.80,.74,.60]))
    sand=mix((sand@W)[...,None],sand,(.8+.12*bm)[...,None])*(1+.09*bw+.06*bm)[...,None]
    reach=np.clip(1+band/(span*2.4),0,1);blot=np.clip(np.clip((e0*.62+e1*.38-.27)*2.4,0,1)+(e2-.5)*.55,0,1);s=reach*1.91-.79-blot
    g,blade=ground(x,z,px,near);grassside=band>=0
    if mode==0:
        m=np.where(grassside,1,ss(0,.12,s))[...,None];c=mix(sand,g,m)
    else:
        bl=ss(.1,.9,np.clip((e0*.55+e1*.45-.27)*2.4,0,1))
        a=np.where(grassside,1,np.clip((reach-.10-.32*bl)/.58,0,1))
        e3=tex(G,rx*.57+.11*np.sin(z*1.9),rz*.57+.11*np.sin(x*2.3),px*.57)[...,3];c=layers(a,blade,e2,e3,st,sand,g,near)
    c=c*1.55;c=np.where((v[...,1]>=-.01)[...,None],np.array([.35,.55,.85]),c)
    return (np.clip(np.where(c<=.0031308,c*12.92,1.055*np.maximum(c,1e-6)**(1/2.4)-.055),0,1)*255).astype(np.uint8)
def layers(a,blade,e2,e3,st,sand,g,near):
    wide=np.clip((e2-.27)*2.4,0,1);tuft=np.clip((e3-.20)*2.0,0,1)
    gr=np.clip((a-.22)/.74,0,1)
    k=tuft*.44+wide*.22+blade*.16+st[...,3]*.18+(blade-.6)*.10; th=1.06-1.28*gr
    nearG=ss(th-.14,th+.14,k);far=ss(.15,.85,gr+(wide-.5)*.5*np.minimum(1,(1-gr)*4))
    grass=mix(far,nearG,near)
    soil=ss(.04,.55,a+((wide-.5)*.34+(tuft-.5)*.22+(st[...,3]-.5)*.6)*np.clip(a*5,0,1))
    L=mix(sand@W,g@W,.45)[...,None]
    sc=L*np.array([1.40,.93,.54])*(.34+.62*st[...,3:4])
    straw=(g*np.array([.2126,.7152,.0722])).sum(-1,keepdims=True)*np.array([1.12,.81,.24])
    gg=mix(g,straw,.78*(1-ss(.40,1,a))[...,None])
    cover=np.maximum(grass,soil*.90)
    return mix(sand,mix(sc,gg,(grass/np.maximum(cover,1e-3))[...,None]),cover[...,None])
if __name__=='__main__':
    if sys.argv[1]=='--blot':
        a=G[0][...,3]*255
        b=((a[::2,::2]+a[1::2,::2]+a[::2,1::2]+a[1::2,1::2])/4).round().astype(np.uint8)[::-1]
        open(R+'ground_blot.bytes','wb').write(b.tobytes());sys.exit()
    o=Image.new('RGB',(1600,1350))
    V=[((-5,1.7,0),(0,0,7),.10),((0,9,0),(-3.5,0,4),.06),((-7,1.7,-6),(-2,.6,9),.14)]
    for r,(c,l,sl) in enumerate(V):
        for k in(0,1):o.paste(Image.fromarray(render(k,c,l,sl,ox=53*r+5)),(800*k,450*r))
    o.save(sys.argv[1])
