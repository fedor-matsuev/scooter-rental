import os, sys; sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__)))); import config as CFG
# Атака «злоумышленник прочитал исходники»: порт рендера капчи → обучающая выборка → классификатор по позициям цифр.
import numpy as np, sys, pickle, base64, io
from PIL import Image
FONT = ["01110 10001 10011 10101 11001 10001 01110","00100 01100 00100 00100 00100 00100 01110",
 "01110 10001 00001 00010 00100 01000 11111","11110 00001 00001 01110 00001 00001 11110",
 "00010 00110 01010 10010 11111 00010 00010","11111 10000 11110 00001 00001 10001 01110",
 "00110 01000 10000 11110 10001 10001 01110","11111 00001 00010 00100 01000 01000 01000",
 "01110 10001 10001 01110 10001 10001 01110","01110 10001 10001 01111 00001 00010 01100"]
G = [np.array([[c=='1' for c in r] for r in f.split()]) for f in FONT]
INK = np.array([(31,58,95),(122,31,43),(29,92,63),(74,52,112),(138,90,0)],np.uint8)
W,H = 260,80
yy,xx = np.mgrid[0:H,0:W].astype(float)
def render(code, rnd):
    img = np.empty((H,W,3),np.uint8); v = 236+rnd.integers(-10,11,(H,W)); img[...,0]=v; img[...,1]=v-2; img[...,2]=v-6
    ax,ay = 2.5+rnd.random()*2, 2+rnd.random()*2; lx,ly = 14+rnd.random()*10, 18+rnd.random()*12
    p0,q0 = rnd.random()*6.28, rnd.random()*6.28
    sx = xx + ax*np.sin(yy/lx+p0); sy = yy + ay*np.sin(xx/ly+q0)
    for i,c in enumerate(code):
        cx = 32+i*49+rnd.integers(-3,4); cy = H//2+rnd.integers(-6,7); cell = 5.6+rnd.random()*1.2
        a = (rnd.random()-.5)*.52; sh=(rnd.random()-.5)*.4; col = INK[rnd.integers(5)]
        dx,dy = sx-cx, sy-cy; co,si = np.cos(-a),np.sin(-a)
        u = (dx*co-dy*si)/cell; vv=(dx*si+dy*co)/cell; u = u-sh*vv+2.5; vv=vv+3.5
        m = (u>=0)&(vv>=0)&(u<5)&(vv<7)&(abs(dx)<=34)&(abs(dy)<=34)
        ui,vi = np.clip(u.astype(int),0,4), np.clip(vv.astype(int),0,6)
        m &= G[int(c)][vi,ui]; img[m]=col
    for _ in range(6):
        col=INK[rnd.integers(5)]; x0,x1=rnd.integers(W,size=2); y0,y1=rnd.integers(H,size=2); t=1+rnd.integers(2)
        st=max(abs(x1-x0),abs(y1-y0))+1
        for s in range(st+1):
            x=x0+(x1-x0)*s//st; y=y0+(y1-y0)*s//st
            for k in range(t):
                if 0<=x<W and 0<=y+k<H: img[y+k,x]=col
    for _ in range(260): img[rnd.integers(H),rnd.integers(W)]=INK[rnd.integers(5)]
    return img
def crops(img):
    ink = (img.astype(int).sum(2) < 600).astype(np.float32)          # тёмные пиксели = чернила
    out=[]
    for i in range(5):
        c=32+i*49; win=np.zeros((80,80),np.float32); x0=max(0,c-40); x1=min(W,c+40)
        win[:, x0-(c-40):x0-(c-40)+(x1-x0)] = ink[:, x0:x1]
        out.append(win.reshape(40,2,40,2).mean((1,3)).ravel())     # 40×40
    return out
if __name__=="__main__":
    from sklearn.neural_network import MLPClassifier
    rnd=np.random.default_rng(1); X=[];Y=[]
    n=int(sys.argv[1]) if len(sys.argv)>1 else 4000
    for _ in range(n):
        code=''.join(str(d) for d in rnd.integers(10,size=5)); X+=crops(render(code,rnd)); Y+=list(code)
    X=np.array(X);Y=np.array(Y)
    clf=MLPClassifier((256,),max_iter=60,random_state=0).fit(X,Y)
    pickle.dump(clf,open(CFG.OUT+'/clf.pkl','wb'))
    rnd=np.random.default_rng(99); ok=0; T=300
    for _ in range(T):
        code=''.join(str(d) for d in rnd.integers(10,size=5)); ok+= ''.join(clf.predict(np.array(crops(render(code,rnd)))))==code
    print(f"offline: {ok}/{T} целых кодов на порте рендера")
