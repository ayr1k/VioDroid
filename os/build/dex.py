"""Minimal reproducible DEX 035 emitter. Only static methods and the instruction
formats used by the VioDroid display daemon are implemented. No SDK download."""
from struct import pack, pack_into
import hashlib, zlib

def uleb(n):
    return bytes([n]) if n<128 else bytes([128|(n&127)])+uleb(n>>7)

def shorty(proto):
    return ''.join('L' if t[0] in 'L[' else t[0] for t in proto)

class Code:
    def __init__(self, dex, method, regs):
        self.dex,self.method,self.regs=dex,method,regs
        self.region=None;self.words=[];self.labels={};self.patches=[];self.out=0
    def emit(self,*words):
        for w in words:
            assert 0<=w<=65535,w
            self.words.append(w)
    def ref(self,kind,value):
        self.patches.append((len(self.words),kind,value));self.emit(0)
    def label(self,name):
        assert name not in self.labels
        self.labels[name]=len(self.words)
    def branch(self,op,a,dest,b=0):
        self.emit(op|a<<8|b<<12);self.ref('label',dest)
    def const(self,r,k):
        if -32768<=k<=32767:self.emit(0x13|r<<8,k&65535)
        else:self.emit(0x14|r<<8,k&65535,(k>>16)&65535)
    def string(self,r,text):
        self.dex.strings.add(text);self.emit(0x1a|r<<8);self.ref('str',text)
    def typ(self,op,r,t):
        self.dex.type(t);self.emit(op|r<<8);self.ref('type',t)
    def mv(self,d,s,op=7):self.emit(op|d<<8|s<<12)
    def array(self,op,a,b,c):self.emit(op|a<<8,b|c<<8)
    def invoke(self,kind,owner,name,proto,regs=(),out=None):
        key=self.dex.add(owner,name,proto)
        args=sum(2 if x in ('J','D') else 1 for x in proto[1:])+(kind!='static')
        assert len(regs)==args and all(0<=x<self.regs for x in regs),(name,regs,args)
        self.out=max(self.out,args)
        op={'virtual':0x6e,'direct':0x70,'static':0x71,'interface':0x72}[kind]
        if args<=5:
            a,b,c,d,e=(list(regs)+[0]*5)[:5]
            self.emit(op|args<<12|e<<8);self.ref('method',key);self.emit(a|b<<4|c<<8|d<<12)
        else:
            assert list(regs)==list(range(regs[0],regs[0]+args))
            self.emit(op+6|args<<8);self.ref('method',key);self.emit(regs[0])
        if out is not None:
            assert proto[0]!='V'
            self.emit((12 if proto[0][0] in '[L' else 11 if proto[0] in ('J','D') else 10)|out<<8)
    def protect(self,start,end,handlers):
        # A single non-overlapping try_item with positive SLEB128 handler count.
        assert self.region is None and 0<len(handlers)<64
        for ty,_ in handlers:self.dex.type(ty)
        self.region=(start,end,handlers)
    def encode(self,tables):
        ins=sum(2 if x in ('J','D') else 1 for x in self.method[2][1:])
        for p,kind,v in self.patches:
            if kind=='label':
                rel=self.labels[v]-p+1
                assert rel and abs(rel)<32768
                self.words[p]=rel&65535
            else:self.words[p]=tables[kind][v]
        body=pack('<4H2I',self.regs,ins,self.out,int(self.region is not None),0,len(self.words))+pack('<%dH'%len(self.words),*self.words)
        if not self.region:return body
        start,end,handlers=self.region
        first,last=self.labels[start],self.labels[end]
        assert first<last<=len(self.words)
        body+=bytes(-len(body)%4)+pack('<IHH',first,last-first,1)+uleb(1)+uleb(len(handlers))
        for ty,dest in handlers:
            pc=self.labels[dest]
            assert pc>=last and self.words[pc]&255==0x0d
            body+=uleb(tables['type'][ty])+uleb(pc)
        return body

class Dex:
    def __init__(self,owner):
        self.strings=set();self.types=set();self.methods=set();self.code={}
        self.owner=owner;self.type(owner);self.type('Ljava/lang/Object;')
    def type(self,s):self.types.add(s);self.strings.add(s)
    def add(self,owner,name,proto):
        for t in (owner,)+proto:self.type(t)
        self.strings.update([name,shorty(proto)])
        key=(owner,name,proto);self.methods.add(key);return key
    def define(self,name,proto,regs=16):
        m=self.add(self.owner,name,proto);c=Code(self,m,regs);self.code[m]=c;return c
    def build(self):
        def index(seq):return {k:i for i,k in enumerate(seq)}
        s=index(sorted(self.strings));t=index(sorted(self.types))
        ps=index(sorted({m[2] for m in self.methods}))
        ms=index(sorted(self.methods,key=lambda m:(t[m[0]],s[m[1]],ps[m[2]])))
        tabs={'str':s,'type':t,'method':ms}
        buf=bytearray(112);entries=[(0,1,0)]
        def reserve(k,n,width):
            p=len(buf);entries.append((k,n,p));buf.extend(bytes(n*width));return p
        si=reserve(1,len(s),4);ti=reserve(2,len(t),4);pi=reserve(3,len(ps),12)
        mi=reserve(5,len(ms),8);ci=reserve(6,1,32);start=len(buf)
        def align():buf.extend(bytes(-len(buf)%4))
        def patch(pos,fmt,*v):pack_into('<'+fmt,buf,pos,*v)
        entries.append((0x2002,len(s),len(buf)))
        for text,i in s.items():
            patch(si+4*i,'I',len(buf));buf.extend(uleb(len(text))+text.encode('ascii')+b'\0')
        for ty,i in t.items():patch(ti+4*i,'I',s[ty])
        align();lists={():0};seqs=sorted({p[1:] for p in ps if len(p)>1})
        entries.append((0x1001,len(seqs),len(buf)))
        for args in seqs:
            lists[args]=len(buf);buf.extend(pack('<I%dH'%len(args),len(args),*(t[k] for k in args)));align()
        for p,i in ps.items():patch(pi+12*i,'III',s[shorty(p)],t[p[0]],lists[p[1:]])
        for (cl,name,p),i in ms.items():patch(mi+i*8,'HHI',t[cl],ps[p],s[name])
        entries.append((0x2001,len(self.code),len(buf)));offsets={}
        for m,c in self.code.items():
            align();offsets[ms[m]]=len(buf);buf.extend(c.encode(tabs))
        entries.append((0x2000,1,len(buf)))
        patch(ci,'8I',t[self.owner],0x11,t['Ljava/lang/Object;'],0,0xffffffff,0,len(buf),0)
        buf.extend(b'\0\0'+uleb(len(offsets))+b'\0');prev=0
        for i,pos in sorted(offsets.items()):
            buf.extend(uleb(i-prev)+uleb(9)+uleb(pos));prev=i
        align();mp=len(buf);entries.append((0x1000,1,mp));buf.extend(pack('<I',len(entries)))
        for kind,n,offset in entries:buf.extend(pack('<HHII',kind,0,n,offset))
        buf[:8]=b'dex\n035\0'
        patch(32,'20I',len(buf),112,0x12345678,0,0,mp,len(s),si,len(t),ti,len(ps),pi,0,0,len(ms),mi,1,ci,len(buf)-start,start)
        buf[12:32]=hashlib.sha1(buf[32:]).digest();patch(8,'I',zlib.adler32(buf[12:]))
        return bytes(buf)
