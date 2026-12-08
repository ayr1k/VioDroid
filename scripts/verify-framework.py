"""Verify the SyncFence branches and the Surface readback signature against
the pinned VioDroid system's framework.jar. No Android executable is run.
Usage: python -B scripts/verify-framework.py framework.jar
"""
import sys
from pathlib import Path
if not __debug__:raise RuntimeError('Assertions required')
import zipfile,struct,hashlib
digest=hashlib.sha256(Path(sys.argv[1]).read_bytes()).hexdigest()
assert digest=="8373ab89ddd6b9a8f63becb6eca096c59cd789e81dcc6d5243cf00a7030d04b3"
z=zipfile.ZipFile(sys.argv[1]);assert z.testzip() is None
print('PASS Android 13 framework.jar SHA256',digest)
def read(fmt,p):return struct.unpack_from('<'+fmt,data,p)
def ul(p):
 x=0
 for i in range(0,35,7):
  b=data[p];p+=1;x|=(b&127)<<i
  if b<128:return x,p
 raise ValueError()
def string(k):
 p=ul(read('I',so+k*4)[0])[1];return data[p:data.index(0,p)].decode('utf8','replace')
def ty(k):return string(read('I',to+k*4)[0])
def method(k):
 cls,pr,n=read('HHI',mo+k*8);_,ret,arg=read('III',po+pr*12)
 return ty(cls)+'.'+string(n)+'('+(''.join(map(ty,read(str(read('I',arg)[0])+'H',arg+4))) if arg else '')+')'+ty(ret)
def methods():
 for dn in z.namelist():
  if not dn.endswith('.dex'):continue
  global data,so,to,mo,po,fo
  data=z.read(dn)
  ns,so,nt,to,np,po,nf,fo,nm,mo,nc,co=read('12I',56)
  for c in range(nc):
   j=co+32*c;name=ty(read('I',j)[0])
   if name not in targets:continue
   p=read('I',j+24)[0];cnt=[]
   for _ in range(4):v,p=ul(p);cnt.append(v)
   for _ in range(2*(cnt[0]+cnt[1])):_,p=ul(p)
   for count in cnt[2:]:
    idx=0
    for _ in range(count):
     delta,p=ul(p);idx+=delta;flag,p=ul(p);code,p=ul(p)
     if not code:continue
     name=method(idx)
     yield name,read(str(read('I',code+12)[0])+'H',code+16)
targets=['Landroid/hardware/SyncFence;','Landroid/media/ImageReader$SurfaceImage;',
         'Landroid/graphics/HardwareRenderer;','Landroid/graphics/Bitmap;',
         'Landroid/view/PixelCopy;','Landroid/media/ImageUtils;']
seen=set()
for name,w in methods():
 if name.endswith('SyncFence;.<init>()V'):
  # Only mCloser is initialized in the empty constructor, mNativePtr stays 0.
  assert len(w)==11 and w[0]==0x1070 and w[3]==0x22 and w[5]==0x1070 and w[8]==0x105b
  assert string(read('I',fo+8*w[9]+4)[0])=='mCloser'
  seen.add('ctor')
 elif name.endswith('SyncFence;.createEmpty()Landroid/hardware/SyncFence;'):
  assert w[0]==0x22 and method(w[3]).endswith('SyncFence;.<init>()V')
  seen.add('empty')
 elif name.endswith('SurfaceImage;.getFence()Landroid/hardware/SyncFence;'):
  assert method(w[4]).endswith('nativeGetFenceFd()I')
  # const/4 v1,-1 and if-eq v0,v1 to the createEmpty invocation.
  assert w[7:9]==(0xf112,0x1032) and method(w[8+w[9]+1]).endswith('createEmpty()Landroid/hardware/SyncFence;')
  seen.add('image')
 elif name.endswith('SyncFence;.await(Ljava/time/Duration;)Z'):
  assert method(w[14]).endswith('SyncFence;.await(J)Z')
  seen.add('duration')
 elif name.endswith(('SyncFence;.await(J)Z','SyncFence;.isValid()Z')):
  # iget-wide v1; const-wide v3,0; cmp-long v3,v1,v3; if-eqz v3.
  assert w[3]==0x5153 and string(read('I',fo+8*w[4]+4)[0])=='mNativePtr'
  assert w[5:10]==(0x316,0,0x331,0x301,0x338)
  dest=9+w[10]
  assert w[dest]&0xf0ff==0x12 and w[dest+1]==0x1e and w[dest+2]==w[dest]-3
  seen.add('await' if 'await(' in name else 'valid')
 elif name.endswith('HardwareRenderer;.copySurfaceInto(Landroid/view/Surface;Landroid/graphics/Rect;Landroid/graphics/Bitmap;)I'):
  assert method(w[12]).endswith('nCopySurfaceInto(Landroid/view/Surface;IIIIJ)I')
  seen.add('readback')
 elif name.endswith('ImageUtils;.getNumPlanesForFormat(I)I'):
  assert w[2]==0x32c
  table=2+w[3];assert w[table]==0x200
  formats=[w[i]+(w[i+1]<<16) for i in range(table+2,table+2+2*w[table+1],2)]
  assert 5 not in formats and 34 in formats and 1 in formats
  seen.add('format')
assert seen=={'ctor','empty','image','duration','await','valid','readback','format'},seen
print('PASS SurfaceImage returns empty SyncFence for fd=-1. Both isValid() and await(Duration) return false with native pointer 0.')
print('PASS format 5 is absent from direct plane switch, PRIVATE supported, per-Surface HWUI readback present.')

targets=['Landroid/view/KeyEvent;','Landroid/content/IClipboard$Stub$Proxy;','Landroid/hardware/input/InputManager;','Landroid/widget/TextView;']
api=dict(methods())
assert 'Landroid/view/KeyEvent;.<init>(JJIIIIIIII)V' in api
assert 'Landroid/content/IClipboard$Stub$Proxy;.setPrimaryClip(Landroid/content/ClipData;Ljava/lang/String;Ljava/lang/String;I)V' in api
assert 'Landroid/hardware/input/InputManager;.injectInputEvent(Landroid/view/InputEvent;I)Z' in api
assert 279 in api['Landroid/widget/TextView;.doKeyDown(ILandroid/view/KeyEvent;Landroid/view/KeyEvent;)I']
print('PASS Android 13 timed keyboard, clipboard binder and TextView paste key in shipped framework')
