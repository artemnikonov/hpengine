# Makes PadButtons.ttf (gamepad button pictures, UEPadPrompts.cs). Needs fonttools.
#   python3 padbuttons.py NotoSans-Bold.ttf PadButtons.ttf
import sys, math
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.boundsPen import BoundsPen
from fontTools.ttLib import TTFont
src=TTFont(sys.argv[1]); gs=src.getGlyphSet(); cmap=src.getBestCmap()
CY=300; L=170; R=50          # vertical centre, side bearings
def circ(p,cx,cy,r,rev=False):
    n=8; k=r/math.cos(math.pi/n)
    pts=[(cx+k*math.cos(2*math.pi*i/n),cy+k*math.sin(2*math.pi*i/n)) for i in range(n)]
    on=[((pts[i][0]+pts[(i+1)%n][0])/2,(pts[i][1]+pts[(i+1)%n][1])/2) for i in range(n)]
    if rev:
        p.moveTo(on[-1])
        for i in range(n-1,-1,-1): p.qCurveTo(pts[i],on[i-1])
    else:
        p.moveTo(on[-1])
        for i in range(n): p.qCurveTo(pts[i],on[i])
    p.closePath()
def poly(p,pts):
    p.moveTo(pts[0]); [p.lineTo(q) for q in pts[1:]]; p.closePath()
def rrect(p,x0,y0,x1,y1,tl,tr,br,bl):      # counter-clockwise
    p.moveTo((x0+bl,y0)); p.lineTo((x1-br,y0)); p.qCurveTo((x1,y0),(x1,y0+br)); p.lineTo((x1,y1-tr)); p.qCurveTo((x1,y1),(x1-tr,y1))
    p.lineTo((x0+tl,y1)); p.qCurveTo((x0,y1),(x0,y1-tl)); p.lineTo((x0,y0+bl)); p.qCurveTo((x0,y0),(x0+bl,y0)); p.closePath()
def text(p,s,cx,cy,h,maxw):
    rec=[];x=0
    for c in s:
        g=cmap[ord(c)]; r=DecomposingRecordingPen(gs); gs[g].draw(r); rec.append((r,x)); x+=gs[g].width
    b=BoundsPen(None)
    for r,dx in rec: r.replay(TransformPen(b,(1,0,0,1,dx,0)))
    x0,y0,x1,y1=b.bounds; cap=714
    k=min(h/cap,maxw/(x1-x0)); my=(y0+y1)/2 if s in '+-' else cap/2
    for r,dx in rec: r.replay(TransformPen(p,(k,0,0,k,cx+(dx-(x0+x1)/2)*k,cy-my*k)))
D=920; W=1180
G={}   # name -> (width, draw)
dc=L+D/2; wc=L+W/2
G['disc']=(D,lambda p:circ(p,dc,CY,D/2))
G['ring']=(D,lambda p:(circ(p,dc,CY,D/2),circ(p,dc,CY,D/2-60,True)))
for c in 'ABXY+-': G['l_'+c]=(D,lambda p,c=c:text(p,c,dc,CY,560,600))
def cross(p):
    a,t=285,52
    for s in(1,-1):
        u=(math.sqrt(.5),s*math.sqrt(.5)); v=(-u[1],u[0])
        poly(p,[(dc+u[0]*a*i*1.05+v[0]*t*j,CY+u[1]*a*i*1.05+v[1]*t*j) for i,j in((-1,-1),(1,-1),(1,1),(-1,1))])
G['cross']=(D,cross)
G['circle']=(D,lambda p:(circ(p,dc,CY,300),circ(p,dc,CY,198,True)))
def sq(p):
    a,b=255,157; poly(p,[(dc-a,CY-a),(dc+a,CY-a),(dc+a,CY+a),(dc-a,CY+a)]); poly(p,[(dc-b,CY-b),(dc-b,CY+b),(dc+b,CY+b),(dc+b,CY-b)])
G['square']=(D,sq)
def tri(p):
    def t(r): return [(dc+r*math.cos(math.radians(a)),CY-30+r*math.sin(math.radians(a))) for a in(210,330,90)]
    poly(p,t(360)); poly(p,t(360-200)[::-1])
G['triangle']=(D,tri)
G['bumper']=(W,lambda p:rrect(p,L,CY-330,L+W,CY+330,330,330,120,120))
G['trigger']=(W,lambda p:rrect(p,L+60,CY-430,L+W-60,CY+430,420,420,130,130))
for s in('LB','RB','LT','RT','L1','R1','L2','R2','L','R','ZL','ZR'): G['w_'+s]=(W,lambda p,s=s:text(p,s,wc,CY-20,440,760))
for s in('L','R'):                     # stick, and the stick pressed in
    G['s_'+s]=(D,lambda p,s=s:text(p,s,dc,CY,430,400))
G['stickring']=(D,lambda p:(circ(p,dc,CY,D/2-85),circ(p,dc,CY,D/2-135,True)))
for s in('LS','RS','L3','R3'): G['s_'+s]=(D,lambda p,s=s:text(p,s,dc,CY,380,520))
G['lines']=(D,lambda p:[poly(p,[(dc-230,CY+y-36),(dc+230,CY+y-36),(dc+230,CY+y+36),(dc-230,CY+y+36)]) for y in(-160,0,160)])
def view(p):
    for ox,oy in((-75,75),(75,-75)):
        a,b=170,115; poly(p,[(dc+ox-a,CY+oy-a),(dc+ox+a,CY+oy-a),(dc+ox+a,CY+oy+a),(dc+ox-a,CY+oy+a)]); poly(p,[(dc+ox-b,CY+oy-b),(dc+ox-b,CY+oy+b),(dc+ox+b,CY+oy+b),(dc+ox+b,CY+oy-b)])
G['view']=(D,view)
def dpad(p):
    a,b=430,150; poly(p,[(dc-b,CY-a),(dc+b,CY-a),(dc+b,CY+a),(dc-b,CY+a)]); poly(p,[(dc-a,CY-b),(dc+a,CY-b),(dc+a,CY+b),(dc-a,CY+b)])
G['dpad']=(D,dpad)
for n,(x,y) in dict(up=(0,1),down=(0,-1),left=(-1,0),right=(1,0)).items():
    G['d_'+n]=(D,lambda p,x=x,y=y:poly(p,(lambda q:q)([(dc+x*390+0*y,CY+y*390),(dc+x*190-y*110,CY+y*190+x*110),(dc+x*190+y*110,CY+y*190-x*110)])))
# the 2015 Steam Controller: the Back and Start arrows, a trackpad's rim
for n,s in(('back',-1),('start',1)): G[n]=(D,lambda p,s=s:poly(p,[(dc+s*250,CY),(dc-s*170,CY-s*240),(dc-s*170,CY+s*240)]))
G['padring']=(D,lambda p:(circ(p,dc,CY,D/2-50),circ(p,dc,CY,D/2-95,True)))
names=list(G); order=['.notdef']+names
fb=FontBuilder(1000,isTTF=True); fb.setupGlyphOrder(order); fb.setupCharacterMap({0xE200+i:n for i,n in enumerate(names)})
gl={'.notdef':TTGlyphPen(None).glyph()}; m={'.notdef':(500,0)}
for n,(w,d) in G.items():
    p=TTGlyphPen(None); d(p); gl[n]=p.glyph(); m[n]=(L+w+R,0)
fb.setupGlyf(gl); fb.setupHorizontalMetrics({n:(a,gl[n].xMin if n!='.notdef' else 0) for n,(a,_) in m.items()})
fb.setupHorizontalHeader(ascent=800,descent=-200); fb.setupNameTable(dict(familyName='PadButtons',styleName='Regular')); fb.setupOS2(usWinAscent=800,usWinDescent=200); fb.setupPost()
fb.save(sys.argv[2])   # glyph i of `names` is U+E200 + i: UEPadPrompts.cs lists them in this order
