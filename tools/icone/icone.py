# Ícone do Lastro: um L de duas barras, com o pé em maré. As barras caem no pixel inteiro em cada tamanho. Mesmas medidas de src/Lastro.App/Brand.cs
import sys, math, struct, io
from PIL import Image, ImageDraw, ImageChops
# tamanho: (altura da barra, vão, x, barra curta, pé)
G={16:(3,1,4,4,9),20:(4,1,5,5,11),24:(5,1,6,6,13),32:(6,2,8,8,17),40:(8,2,10,10,22),48:(9,2,12,12,27),64:(12,3,16,16,36),256:(50,11,64,62,144)}
BASE=(14,21,27)
def one(n,ink,mid):
    deep,light=mid; k=16 if n<=64 else 4; N=n*k; h,g,x,w,l=G[n]; y0=(n-3*h-2*g)//2; r=.3*n/16*k if n>32 else 0; a=(.42 if n>32 else .5)*n/16
    im=Image.new('RGBA',(N,N),(0,0,0,0)); d=ImageDraw.Draw(im); d.rounded_rectangle((0,0,N-1,N-1),round(n*56/256)*k,fill=BASE+(255,))
    for i in range(2): y=y0+i*(h+g); d.rounded_rectangle((x*k,y*k,(x+w)*k-1,(y+h)*k-1),r,fill=ink)
    y=y0+2*(h+g); clip=Image.new('L',(N,N),0); ImageDraw.Draw(clip).rounded_rectangle((x*k,(y-g)*k,(x+l)*k-1,(y+h)*k-1),r,fill=255)
    def wave(amp,phase,base,c):
        m=Image.new('L',(N,N),0); P=[((x+l*i/160)*k,(base+amp*math.sin(2*math.pi*(i/160-phase)))*k) for i in range(161)]
        ImageDraw.Draw(m).polygon(P+[((x+l)*k,(y+h)*k),(x*k,(y+h)*k)],fill=255); im.paste(Image.new('RGBA',(N,N),c+(255,)),(0,0),ImageChops.multiply(m,clip))
    wave(a,.45,y+a*.95,deep); wave(a*.9,0,y+a*2.1,light)
    return im.resize((n,n),Image.BOX)
def ico(f,ink,mid):
    parts=[]
    for n in sorted(G):
        o=io.BytesIO(); one(n,ink,mid).save(o,'PNG'); 
        if n<256:
            im=one(n,ink,mid); px=im.tobytes('raw','BGRA',0,-1); mask=b'\0'*(((n+31)//32*4)*n)
            data=struct.pack('<IiiHHIIiiII',40,n,n*2,1,32,0,len(px)+len(mask),0,0,0,0)+px+mask
        else: data=o.getvalue()
        parts.append((n,data))
    off=6+16*len(parts); head=struct.pack('<HHH',0,1,len(parts)); body=b''
    for n,data in parts: head+=struct.pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(data),off+len(body)); body+=data
    open(f,'wb').write(head+body)
SEA=(58,128,226),(86,192,226); WARN=(196,132,44),(240,185,90)
ico('src/assets/lastro.ico',(242,244,243,255),SEA); ico('src/assets/pausado.ico',(138,146,147,255),WARN)
s=Image.new('RGB',(1100,560),(200,200,200))
for j,c in enumerate([((242,244,243,255),SEA),((138,146,147,255),WARN)]):
    x=8
    for n in sorted(G):
        z=one(n,*c); z=z.resize((n*(4 if n<=32 else 1),)*2,Image.NEAREST); s.paste(z,(x,8+j*275),z); x+=z.width+10
s.save(sys.argv[1]+'/icones.png')
