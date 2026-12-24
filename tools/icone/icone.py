# Ícone do Lastro: a marca de quatro barras do instalador, desenhada pixel a pixel em cada tamanho
import sys, struct, io
from PIL import Image, ImageDraw
# tamanho: (x, y, larga, curta, altura, passo, raio da barra, raio do fundo)
G={16:(3,1,10,6,2,4,0,3),20:(4,3,12,6,2,4,0,4),24:(5,3,14,7,3,5,0,5),32:(6,4,20,11,3,7,1,7),48:(9,7,30,16,4,10,1,11),64:(12,10,40,21,5,13,1,14),256:(48,43,160,85,21,49,5,56)}
def one(n,ink,mid):
    k=8 if n<256 else 4; im=Image.new('RGBA',(n*k,n*k),(0,0,0,0)); d=ImageDraw.Draw(im); x,y,w,s,h,p,r,b=G[n]
    d.rounded_rectangle((0,0,n*k-1,n*k-1),b*k,fill=(14,21,27,255))
    for i,(l,c) in enumerate([(w,ink),(s,ink),(w,mid),(s,ink)]):
        q=(x*k,(y+i*p)*k,(x+l)*k-1,(y+i*p+h)*k-1); d.rounded_rectangle(q,r*k,fill=c) if r else d.rectangle(q,fill=c)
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
ico('src/assets/lastro.ico',(242,244,243,255),(143,204,132,255)); ico('src/assets/pausado.ico',(138,146,147,255),(240,185,90,255))
s=Image.new('RGB',(900,560),(200,200,200))
for j,c in enumerate([((242,244,243,255),(143,204,132,255)),((138,146,147,255),(240,185,90,255))]):
    x=8
    for n in sorted(G):
        z=one(n,*c); z=z.resize((n*(4 if n<=32 else 1),)*2,Image.NEAREST); s.paste(z,(x,8+j*275),z); x+=z.width+10
s.save(sys.argv[1]+'/icones.png')
