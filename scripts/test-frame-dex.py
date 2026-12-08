"""Run the shipped frame method's instruction stream with mock Android APIs.
Only the small instruction set of this method is implemented. This is not ART.
"""
from pathlib import Path
from struct import unpack_from, pack
import re, argparse, hashlib
if not __debug__: raise RuntimeError("Assertions required")
shipped=Path(__file__).resolve().parents[1]/'os/display.dex'
def read(fmt,pos):
    return unpack_from('<'+fmt,data,pos)
def uleb(pos):
    n=0
    for shift in range(0,35,7):
        b=data[pos];pos+=1;n|=(b&127)<<shift
        if b<128:return n,pos
    raise ValueError('invalid DEX uleb128')
def load_dex(path,legacy=False):
    global data,methods,strings,types,code_items,old
    old=legacy
    data=path.read_bytes()
    ns,so,nt,to,_,_,_,_,nm,mo,nc,co=read('12I',56)
    strings=[]
    for i in range(ns):
        p=uleb(read('I',so+4*i)[0])[1]
        strings.append(data[p:data.index(0,p)].decode('ascii'))
    types=[strings[read('I',to+i*4)[0]] for i in range(nt)]
    methods=[strings[read('I',mo+i*8+4)[0]] for i in range(nm)]
    assert nc==1
    p=read('I',co+24)[0]
    counts=[]
    for i in range(4):
        n,p=uleb(p);counts.append(n)
    assert counts==[0,0,8 if old else 10,0]
    index=0;code_items={}
    for _ in range(counts[2]):
        diff,p=uleb(p);index+=diff
        flags,p=uleb(p);code,p=uleb(p)
        code_items[methods[index]]=code

load_dex(shipped)
def instructions(name):
    off=code_items[name]
    return read(str(read('I',off+12)[0])+'H',off+16)

def ready(valid,signal):
    # Run the actual ready() instructions. On this OS, await on an empty
    # fence would return false. Verify it never gets called for that case.
    seq=instructions('ready')
    regs=[None]*16;regs[15]='image'
    pc=0;result=None;closed=0;waited=0
    for _ in range(32):
        ins=seq[pc];op=ins&255;reg=ins>>8
        if op in (0x6e,0x71):
            name=methods[seq[pc+1]];args=seq[pc+2]
            argv=[regs[(args>>(4*i))&15] for i in range(reg>>4)]
            if name=='getFence':assert argv==['image'];result='fence'
            elif name=='isValid':assert argv==['fence'];result=valid
            elif name=='ofMillis':assert argv[0]==120;result='duration'
            elif name=='await':
                assert argv==['fence','duration'] and (old or valid)
                waited+=1;result=valid and signal
            elif name=='close':assert argv==['fence'];closed+=1
            else:raise ValueError(name)
            pc+=3
        elif op in (0x0a,0x0c):regs[reg]=result;pc+=1
        elif op in (0x13,0x16):regs[reg]=seq[pc+1];pc+=2
        elif op in (0x29,0x39):pc+=seq[pc+1] if op==0x29 or regs[reg] else 2
        elif op==0x0f:
            assert closed==1 and waited==int(valid or old)
            return bool(regs[reg])
        else:raise ValueError(op)
    raise RuntimeError('ready instruction budget')

def run(pixels,fail_at='',exc='RuntimeException',cached=0,private=False,signal=True,reported=0,
        valid=True,surface=0,queued=True,copy_status=0):
    code=code_items['surfaceFrame' if surface else 'frame']
    regs,args,out,tries,debug,size=read('4H2I',code)
    assert (regs,args,tries)==(16,5 if surface else 4,1)
    words=read(str(size)+'H',code+16)
    table=(code+16+2*size+3)&~3
    start,length,off=read('IHH',table)
    assert off==1 and data[table+8]==1
    count=data[table+9];p=table+10
    handlers={}
    for i in range(count):
        ty,p=uleb(p);dest,p=uleb(p)
        assert words[dest]&255==13 and start+length<=dest
        handlers[types[ty].split('/')[-1][:-1]]=dest
    live=set()
    r=[0]*16
    r[-args:]=['port','reader',[bytearray(cached) if cached else None],0]+([surface] if surface else [])
    pc=0;result=None;wire=bytearray();closed=0
    for step in range(10000):
        pos=pc;w=words[pos];op=w&255;reg=w>>8;a=reg&15;b=reg>>4;pc+=1
        if op==0x0e:
            assert not live,live
            return bytes(wire),closed
        if op==0x07:r[a]=r[b]
        elif op in (0xa,0xc,0xd):r[reg]=result
        elif op==0x13:r[reg]=words[pc]-65536*(words[pc]>=32768);pc+=1
        elif op==0x14:r[reg]=words[pc]+(words[pc+1]<<16);pc+=2
        elif op==0x1a:r[reg]=strings[words[pc]];pc+=1
        elif op==0x21:r[a]=len(r[b])
        elif op==0x23:
            assert types[words[pc]]=='[B'
            r[a]=bytearray(r[b]);pc+=1
        elif op in (0x29,0x32,0x33,0x35,0x38,0x39,0x3c):
            branch=(op==0x29 or (op==0x32 and r[a]==r[b]) or (op==0x33 and r[a]!=r[b]) or
                    (op==0x39 and bool(r[reg])) or (op==0x35 and r[a]>=r[b]) or
                    (op==0x38 and not r[reg]) or (op==0x3c and r[reg]>0))
            pc=pos+words[pc]-65536*(words[pc]>=32768) if branch else pc+1
        elif op in (0x46,0x4d):
            arr=r[words[pc]&255];idx=r[words[pc]>>8];pc+=1
            if op==0x46:r[reg]=arr[idx]
            else:arr[idx]=r[reg]
        elif op==0xb0:r[a]+=r[b]
        elif op==0xb1:r[a]-=r[b]
        elif op in (0x6e,0x71):
            name=methods[words[pc]];packed=words[pc+1];pc+=2
            argv=[r[(packed>>(4*i))&15] for i in range(b)]
            if name==fail_at:
                assert start<=pos<start+length
                pc=handlers.get(exc,handlers['Exception']);result=exc;continue
            if name=='acquireLatestImage':result='image' if pixels and queued else None
            elif name=='getImageFormat':result=34 if private else 1
            elif name=='getPlanes':assert not private;result=['plane']
            elif name=='ready':assert private and argv==['image'];result=ready(valid,signal)
            elif name=='getSurface':assert argv==['reader'];result='slotSurface'
            elif name=='getWidth':result=720
            elif name=='getHeight':result=1280
            elif name=='createBitmap':
                assert argv==[720,1280,'config'];result='software';live.add(result)
            elif name=='copySurfaceInto':
                assert argv==['slotSurface',0,'software']
                result=copy_status
            elif name=='getHardwareBuffer':result='hardware';live.add(result)
            elif name=='getFormat':assert argv==['hardware'];result=5
            elif name=='wrapHardwareBuffer':
                assert argv==['hardware',0]
                result='wrapper';live.add(result)
            elif name=='valueOf':assert argv==['ARGB_8888'];result='config'
            elif name=='copy':
                assert argv==['wrapper','config',0]
                result='software';live.add(result)
            elif name=='getByteCount':assert argv==['software'];result=len(pixels)
            elif name=='getRowBytes':assert argv==['software'];result=2880
            elif name=='wrap':result=argv[0]
            elif name=='copyPixelsToBuffer':
                assert argv[0]=='software' and len(argv[1])>=len(pixels)
                argv[1][:len(pixels)]=pixels
            elif name=='recycle':live.remove(argv[0])
            elif name=='reported':assert argv==['UnsupportedOperationException'];result=reported
            elif name=='getBuffer':result=pixels
            elif name=='remaining':result=len(argv[0])
            elif name=='getRowStride':result=2880
            elif name=='get':
                source,buf,offset,n=argv
                assert n==len(source) and offset==0 and len(buf)>=n
                buf[:n]=source
            elif name=='close':
                if argv==['image']:assert not live;closed+=1
                else:assert argv==['hardware'];live.remove('hardware')
            elif name=='writeInt':wire.extend(pack('>i',argv[1]))
            elif name=='min':result=min(argv)
            elif name=='write':
                port,buf,offset,n=argv
                assert port=='port' and 0<n<=32768 and offset+n<=len(buf)
                wire.extend(buf[offset:offset+n])
            else:raise ValueError(name)
        else:raise ValueError((pos,hex(op)))
    raise RuntimeError('instruction budget exceeded')
assert run(None)==(bytes(4),0)
for n in [1,32767,32768,32769,720*1280*4,1152*720*4,1440*810*4]:
    pixels=(bytes(range(251))*(n//251+1))[:n]
    for cached in [0,n-1,n+8]:
        assert run(pixels,cached=cached)==(pack('>ii',n,2880)+pixels,1)
        assert run(pixels,cached=cached,private=True)==(pack('>iii',n,2880,5)+pixels,1)
print('PASS encoded frame method: idle, 21 direct and 21 PRIVATE byte-exact transfers including all presets and partial final chunks')
for method,exc,code in [('acquireLatestImage','UnsupportedOperationException',-11),
                        ('acquireLatestImage','RuntimeException',-12),
                        ('getPlanes','RuntimeException',-13),('getBuffer','RuntimeException',-13),
                        ('get','RuntimeException',-14),('getPlanes','LinkageError',-15)]:
    assert run(b'1234',method,exc)==(pack('>iii',-30,code,0),int(method!='acquireLatestImage'))
print('PASS 6 injected DEX failure paths: one status, acquired images released, no pixel payload')

for method,code,fmt in [('ready',-25,0),('getHardwareBuffer',-21,0),('wrapHardwareBuffer',-22,5),
                        ('copy',-23,5),('copyPixelsToBuffer',-24,5)]:
    for exc in ['RuntimeException','UnsupportedOperationException']:
        assert run(b'1234',method,exc,private=True)==(pack('>iii',-30,code,fmt),1)
assert run(b'1234',private=True,signal=False)==(pack('>iii',-30,-20,0),1)
assert run(b'1234','getPlanes','UnsupportedOperationException')==(pack('>iii',-30,-13,0),1)
assert run(b'1234','acquireLatestImage','UnsupportedOperationException',reported=5)==(pack('>iii',-30,-11,5),0)
pattern=next(re.compile(x) for x in strings if x.startswith('(?i)producer output'))
sample="The producer output buffer format 0x5 doesn't match the ImageReader's configured buffer format 0x1."
assert pattern.search(sample).group(1)=='5'
assert not pattern.search('configured buffer format 0x1') and not pattern.search('producer output buffer format 0x12345')
print('PASS PRIVATE failures, resource lifetimes, fence timeout, plane stage, producer-only numeric format')

def check_reader(density):
    # Decode the actual configure preamble through the call to getSurface.
    off=code_items['configure']
    insns=read(str(read('I',off+12)[0])+'H',off+16)
    regs=[0]*16
    regs[13:]=[720,1280,density]
    reader=None;pc=0
    for _ in range(32):
        w=insns[pc];op=w&255;reg=w>>8;a=reg&15;b=reg>>4
        if op in (0x34,0x3b,0x29):
            taken=op==0x29 or (op==0x34 and regs[a]<regs[b]) or (op==0x3b and regs[reg]>=0)
            pc+=insns[pc+1] if taken else 2
        elif op in (0x13,0x16):
            regs[reg]=insns[pc+1];pc+=2
        elif op==1:regs[a]=regs[b];pc+=1
        elif op==0xb1:regs[a]-=regs[b];pc+=1
        elif op==0x7b:regs[a]=-regs[b];pc+=1
        elif op==0x0c:assert reg==7 and reader;pc+=1
        elif op==0x6e:
            assert methods[insns[pc+1]]=='getSurface'
            return reader,regs[15]
        elif op in (0x71,0x77):
            assert methods[insns[pc+1]]=='newInstance'
            args=insns[pc+2]
            if op==0x77:
                assert reg==6 and args==0
                reader=regs[:5]
            else:
                assert b==4
                reader=[regs[args>>(4*i)&15] for i in range(b)]
            pc+=3
        else:raise ValueError((pc,hex(op)))
    raise ValueError('reader not reached')

for dpi in [200,280]:
    assert check_reader(dpi)==([720,1280,1,3],dpi)
    assert check_reader(-dpi)==([720,1280,2,3],dpi)
    assert check_reader(1024+dpi)==([720,1280,34,3,256],dpi)
print('PASS six encoded reader configurations, positive Android density and GPU sampling usage')

assert ready(False,False) and ready(True,True) and not ready(True,False)
pixels=bytes([35,44,55,255])*(720*1280)
assert run(pixels,private=True,valid=False,signal=False)==(pack('>iii',len(pixels),2880,5)+pixels,1)
assert run(pixels,'ready','IOException',private=True)==(pack('>iii',-30,-25,0),1)
print('PASS empty fence returns a complete frame, signaled and pending real fences remain distinct, I/O error is not timeout')
for mode,queued in [(1,True),(2,True),(2,False)]:
    assert run(pixels,surface=mode,queued=queued)==(pack('>iii',len(pixels),2880,0)+pixels,int(queued))
assert run(pixels,surface=1,queued=False)==(bytes(4),0)
for status in range(1,6):
    assert run(pixels,surface=2,copy_status=status)==(pack('>iii',-30,-30-status,0),1)
assert run(pixels,'copySurfaceInto','LinkageError',surface=2)==(pack('>iii',-30,-28,0),1)
assert run(pixels,'copySurfaceInto',surface=2)==(pack('>iii',-30,-27,0),1)
print('PASS encoded Surface path: new and static frames, idle, all 5 platform statuses, exception cleanup')

def keyboard(name,args,wire,events):
    # Interpret key and paste directly from the shipped DEX. Mock the Android
    # APIs, but use their actual argument layout and the packet's UTF-8 bytes.
    w=instructions(name);r=[None]*16;r[16-len(args):]=args;pc=0;result=None
    for _ in range(120):
        word=w[pc];op=word&255;reg=word>>8;a=reg&15;b=reg>>4
        if op==0x0f:return r[reg]
        if op in (1,4,7):
            r[a]=r[b]
            if op==4:r[a+1]=r[b+1]
        elif op in (10,11,12):r[reg]=result
        elif op==0x13:r[reg]=w[pc+1]-(65536 if w[pc+1]>=32768 else 0);pc+=1
        elif op==0x14:r[reg]=w[pc+1]+65536*w[pc+2];pc+=2
        elif op==0x1a:r[reg]=strings[w[pc+1]];pc+=1
        elif op==0x22:r[reg]={};pc+=1
        elif op==0x23:r[a]=bytearray(r[b]);pc+=1
        elif op in (0x3d,0x36,0x38):
            take=r[reg]<=0 if op==0x3d else r[a]>r[b] if op==0x36 else not r[reg]
            if take:pc+=w[pc+1];continue
            pc+=1
        elif op in (0x6e,0x70,0x71,0x72,0x76):
            method=methods[w[pc+1]];packed=w[pc+2];pc+=2
            regs=range(packed,packed+reg) if op==0x76 else ([(packed>>(4*i))&15 for i in range(4)]+[a])[:b]
            v=[r[i] for i in regs]
            if method=='uptimeMillis':result=984321
            elif method=='<init>':
                if len(v)==13:
                    assert v[1]==v[3]==984321 and v[7]==0 and v[9:]==[-1,0,0,257]
                    v[0].update(action=v[5],code=v[6],meta=v[8])
                else:v[0]['value']=v[1].decode(v[2])
            elif method=='setDisplayId':v[0]['display']=v[1]
            elif method=='getInstance':result='manager'
            elif method=='injectInputEvent':
                assert v[0]=='manager' and v[2]==2
                events.append(v[1]);result=1
            elif method=='readFully':assert v[0]=='port' and len(v[1])==len(wire);v[1][:]=wire
            elif method=='newPlainText':result=v[1]['value']
            elif method in ('getService','asInterface'):result='clipboard'
            elif method=='setPrimaryClip':
                assert op==0x72 and v==['clipboard',wire.decode(),'com.android.shell',0,0]
            elif method=='key':result=keyboard('key',v,wire,events)
            else:raise AssertionError(method)
        else:raise AssertionError((pc,op))
        pc+=1
    raise AssertionError('missing return')

for ctrl,code,meta in [(0,279,0),(1,50,4096)]:
    text='中文输入 🌸\\nHello'.encode()
    events=[]
    assert keyboard('paste',['port',19,len(text),ctrl],text,events)==1
    assert events==[dict(action=k,code=code,meta=meta,display=19) for k in [0,1]]
for n in (0,65537):assert keyboard('paste',['port',19,n,0],b'',[])==0
events=[]
assert keyboard('key',[18,0,29,1],b'',events)==1 and events==[dict(action=0,code=29,meta=1,display=18)]
print('PASS shipped DEX keyboard timestamps, source, shift, clipboard Unicode, two paste gestures, display targeting and payload limits')

args=argparse.ArgumentParser()
args.add_argument('--fixtures',type=Path)
args.add_argument('--r3',type=Path)
options=args.parse_args()
if options.fixtures:
    options.fixtures.mkdir(parents=True,exist_ok=True)
    for name,packet in [
            ('bgra',run(pixels,'acquireLatestImage','UnsupportedOperationException',reported=5)),
            ('emptyFence',run(pixels,private=True,valid=False,signal=False)),
            ('pending',run(pixels,private=True,valid=True,signal=False)),
            ('static',run(pixels,surface=2,queued=False))]:
        (options.fixtures/(name+'.bin')).write_bytes(packet[0])
if options.r3:
    assert hashlib.sha256(options.r3.read_bytes()).hexdigest()=='432703f6db36aeb7fee49760144435fa59a22bd4ca00280a2862daee47909002'
    fixed=run(pixels,private=True,valid=False,signal=False)
    load_dex(options.r3,True)
    before=run(pixels,private=True,valid=False,signal=False)
    assert before==(pack('>iii',-30,-20,0),1)
    assert fixed==(pack('>iii',len(pixels),2880,5)+pixels,1)
    print('PASS same empty-fence model: original R3 code returns -20, R4 returns 3686400 pixel bytes')
