"""VioDroid OS 1.0 guest display daemon, assembled directly for Android 13.
Each window has its own VirtualDisplay, ImageReader and touch down timestamp.
Requests are five big-endian ints. The port is local virtio, never a network port.
"""
from pathlib import Path
from dex import Dex
D='Lorg/viodroid/Display;'
S='Ljava/lang/String;'; O='Ljava/lang/Object;'; C='Landroid/content/Context;'
R='Landroid/media/ImageReader;'; IM='Landroid/media/Image;'; P='Landroid/media/Image$Plane;'
DM='Landroid/hardware/display/DisplayManager;'; VD='Landroid/hardware/display/VirtualDisplay;'
SCREEN='Landroid/view/Display;'; SURF='Landroid/view/Surface;'; FILE='Ljava/io/RandomAccessFile;'
B='Ljava/nio/ByteBuffer;'; MOTION='Landroid/view/MotionEvent;'; KEY='Landroid/view/KeyEvent;'
INPUT='Landroid/hardware/input/InputManager;'; EVENT='Landroid/view/InputEvent;'
THREAD='Landroid/app/ActivityThread;'
HB='Landroid/hardware/HardwareBuffer;'; BMP='Landroid/graphics/Bitmap;'
CFG='Landroid/graphics/Bitmap$Config;'; CS='Landroid/graphics/ColorSpace;'
FENCE='Landroid/hardware/SyncFence;'; DUR='Ljava/time/Duration;'
PAT='Ljava/util/regex/Pattern;'; MATCH='Ljava/util/regex/Matcher;'
THROW='Ljava/lang/Throwable;'
I='I';V='V'; Z='Z';J='J';F='F'
dex=Dex(D)
def static(c,owner,name,proto,regs=(),out=None):c.invoke('static',owner,name,proto,regs,out)
def call(c,owner,name,proto,regs,out=None):c.invoke('virtual',owner,name,proto,regs,out)
def ret(c,r=None):c.emit(0x0e if r is None else 0x0f|r<<8)
def make_reader(c,w,h,out):
    # Bit 16 adds a PRIVATE reader. Densities >=1024 encode GPU sampling.
    # Decode before createVirtualDisplay/resize. Negative values retain R2 RGBX.
    c.const(6,1024);c.branch(0x34,15,'direct',6)
    c.mv(15,6,0xb1);c.mv(0,w,1);c.mv(1,h,1);c.const(2,34);c.const(3,3)
    c.emit(0x0416,256) # const-wide/16 v4, USAGE_GPU_SAMPLED_IMAGE
    c.label('reader')
    static(c,R,'newInstance',(R,I,I,I,I,J),range(6),out)
    c.branch(0x29,0,'readerReady')
    c.label('direct')
    c.const(0,1);c.const(1,3);c.branch(0x3b,15,'cpu')
    c.const(0,2);c.mv(15,15,0x7b)
    c.label('cpu')
    static(c,R,'newInstance',(R,I,I,I,I),[w,h,0,1],out)
def get_id(c,display,out):
    call(c,VD,'getDisplay',(SCREEN,),[display],out)
    call(c,SCREEN,'getDisplayId',(I,),[out],out)
def send(c,port,r):call(c,FILE,'writeInt',(V,I),[port,r])
def reply(c,port,n):
    c.const(0,n);send(c,port,0);ret(c)
def inject(c,event,display):
    call(c,EVENT,'setDisplayId',(V,I),[event,display])
    static(c,INPUT,'getInstance',(INPUT,),[],0)
    c.const(1,2);call(c,INPUT,'injectInputEvent',(Z,EVENT,I),[0,event,1],2)
    ret(c,2)

# create or resize. Parameters start at v9. Keep the device alive on resize.
alloc=(I,DM,'['+VD,'['+R,I,I,I,I)
c=dex.define('configure',alloc)
make_reader(c,13,14,7)
c.label('readerReady')
call(c,R,'getSurface',(SURF,),[7],5)
c.array(0x46,8,10,12);c.branch(0x39,8,'resize')
c.mv(0,9);c.string(1,'VioDroid');c.mv(2,13,1);c.mv(3,14,1);c.mv(4,15,1)
# PUBLIC | PRESENTATION | OWN_CONTENT_ONLY | DESTROY_CONTENT_ON_REMOVAL
# Use TRUSTED only if Android already granted it to the system shell.
static(c,THREAD,'currentActivityThread',(THREAD,),[],6)
call(c,THREAD,'getSystemContext',('Landroid/app/ContextImpl;',),[6],6)
c.string(8,'android.permission.ADD_TRUSTED_DISPLAY')
call(c,C,'checkSelfPermission',(I,S),[6,8],8)
c.const(6,267);c.branch(0x39,8,'flags');c.const(6,1291)
c.label('flags')
call(c,DM,'createVirtualDisplay',(VD,S,I,I,I,SURF,I),range(7),8)
c.branch(0x38,8,'bad')
c.array(0x4d,8,10,12);c.branch(0x29,0,'ready')
c.label('resize')
call(c,VD,'resize',(V,I,I,I),[8,13,14,15])
call(c,VD,'setSurface',(V,SURF),[8,5])
c.array(0x46,0,11,12);call(c,R,'close',(V,),[0])
c.label('ready')
c.array(0x4d,7,11,12);get_id(c,8,1);ret(c,1)
c.label('bad');call(c,R,'close',(V,),[7]);c.const(0,-1);ret(c,0)

c.label('readerError');c.emit(0x000d);c.const(0,-16);ret(c,0)
c.protect('reader','readerReady',[('Ljava/lang/RuntimeException;','readerError')])

# Only the producer's numeric HAL format may leave the guest. Never send
# exception messages, which can contain other details of the current app.
reported=(I,THROW)
c=dex.define('reported',reported)
call(c,THROW,'getMessage',(S,),[15],0);c.branch(0x38,0,'unknown')
c.string(1,r'(?i)producer output buffer format\s+0x([0-9a-f]{1,4})\b')
static(c,PAT,'compile',(PAT,S),[1],1)
call(c,PAT,'matcher',(MATCH,'Ljava/lang/CharSequence;'),[1,0],1)
call(c,MATCH,'find',(Z,),[1],2);c.branch(0x38,2,'unknown')
c.const(2,1);call(c,MATCH,'group',(S,I),[1,2],0)
c.const(2,16);static(c,'Ljava/lang/Integer;','parseInt',(I,S,I),[0,2],0);ret(c,0)
c.label('unknown');c.const(0,0);ret(c,0)

# A PRIVATE image may still be in use by the producer. Bound the wait and
# release the fence even when the platform throws.
ready=(Z,IM)
c=dex.define('ready',ready)
call(c,IM,'getFence',(FENCE,),[15],0)
# The bundled Android 13 build returns false for await() on a newly
# created empty SyncFence. A missing producer fence needs no wait.
c.label('wait')
call(c,FENCE,'isValid',(Z,),[0],1)
c.branch(0x39,1,'valid');c.const(1,1);c.branch(0x29,0,'done')
c.label('valid');c.emit(0x0116,120)
static(c,DUR,'ofMillis',(DUR,J),[1,2],1)
call(c,FENCE,'await',(Z,DUR),[0,1],1)
c.label('done');call(c,FENCE,'close',(V,),[0]);ret(c,1)
c.label('failed');c.emit(0x010d);call(c,FENCE,'close',(V,),[0]);c.emit(0x0127)
c.protect('wait','done',[(THROW,'failed')])

def release(c,prefix):
    for reg,owner,action in [(0,BMP,'recycle'),(11,BMP,'recycle'),(10,HB,'close'),(8,IM,'close')]:
        skip=prefix+str(reg);c.branch(0x38,reg,skip)
        call(c,owner,action,(V,),[reg]);c.label(skip)

# v0 software bitmap, v8 image, v10 hardware buffer, v11 wrapped bitmap.
# v7 is the numeric producer format, v9 the failing operation.
frame=(V,FILE,R,'[[B',I)
c=dex.define('frame',frame)
for reg in [0,7,8,10,11]:c.const(reg,0)
c.const(9,-12);c.label('capture')
call(c,R,'acquireLatestImage',(IM,),[13],8);c.branch(0x38,8,'idle')
c.const(9,-13)
call(c,R,'getImageFormat',(I,),[13],1);c.const(2,34);c.branch(0x32,1,'hardware',2)
call(c,IM,'getPlanes',('['+P,),[8],1)
c.const(2,0);c.array(0x46,1,1,2)
call(c,P,'getBuffer',(B,),[1],3)
call(c,'Ljava/nio/Buffer;','remaining',(I,),[3],4)
call(c,P,'getRowStride',(I,),[1],5)
c.branch(0x29,0,'buffer')

c.label('hardware');c.const(9,-25)
static(c,D,'ready',ready,[8],1);c.const(9,-20);c.branch(0x38,1,'cleanup')
c.const(9,-21);call(c,IM,'getHardwareBuffer',(HB,),[8],10);c.branch(0x38,10,'cleanup')
call(c,HB,'getFormat',(I,),[10],7)
c.const(9,-22);c.const(2,0)
static(c,BMP,'wrapHardwareBuffer',(BMP,HB,CS),[10,2],11);c.branch(0x38,11,'cleanup')
c.const(9,-23);c.string(1,'ARGB_8888');static(c,CFG,'valueOf',(CFG,S),[1],1)
call(c,BMP,'copy',(BMP,CFG,Z),[11,1,2],0);c.branch(0x38,0,'cleanup')
call(c,BMP,'getByteCount',(I,),[0],4);call(c,BMP,'getRowBytes',(I,),[0],5)
# v3 is used only on the direct path and must merge with a reference.
c.const(3,0)
c.label('buffer')
c.array(0x46,6,14,15);c.branch(0x38,6,'alloc')
c.mv(1,6,0x21);c.branch(0x35,1,'copy',4)
c.label('alloc');c.typ(0x23,6|4<<4,'[B');c.array(0x4d,6,14,15)
c.label('copy');c.branch(0x39,0,'bitmap')
c.const(9,-14);call(c,B,'get',(B,'[B',I,I),[3,6,2,4]);c.branch(0x29,0,'captured')
c.label('bitmap');c.const(9,-24)
static(c,B,'wrap',(B,'[B'),[6],3)
call(c,BMP,'copyPixelsToBuffer',(V,'Ljava/nio/Buffer;'),[0,3])
c.label('captured');release(c,'normal')
send(c,12,4);send(c,12,5)
c.branch(0x38,10,'payload');send(c,12,7)
c.label('payload');c.const(7,32768)
c.label('write')
static(c,'Ljava/lang/Math;','min',(I,I,I),[7,4],5)
call(c,FILE,'write',(V,'[B',I,I),[12,6,2,5])
c.mv(2,5,0xb0);c.mv(4,5,0xb1);c.branch(0x3c,4,'write');ret(c)
c.label('idle');reply(c,12,0)
c.label('unsupported');c.emit(0x010d);c.const(2,-12)
c.branch(0x33,9,'cleanup',2)
static(c,D,'reported',reported,[1],7);c.const(9,-11);c.branch(0x29,0,'cleanup')
c.label('linkError');c.emit(0x010d);c.const(9,-15);c.branch(0x29,0,'cleanup')
c.label('captureError');c.emit(0x010d)
c.label('cleanup');release(c,'failure')
c.const(1,-30);send(c,12,1);send(c,12,9);send(c,12,7);ret(c)
c.protect('capture','captured',[('Ljava/lang/UnsupportedOperationException;','unsupported'),
    ('Ljava/lang/Exception;','captureError'),('Ljava/lang/LinkageError;','linkError')])

# Independent fallback for the pinned Android 13 framework. This is the
# same per-Surface readback used by PixelCopy. HWUI handles pixel conversion
# and synchronization. It never reads a screen by ID or the primary display.
# mode=2 retries the last queued buffer even if there is no new image. This
# matters when the previous read lost the only frame of a static application.
surface_frame=(V,FILE,R,'[[B',I,I)
c=dex.define('surfaceFrame',surface_frame)
c.const(0,0);c.const(8,0);c.const(9,-26);c.label('read')
call(c,R,'acquireLatestImage',(IM,),[12],8)
c.branch(0x39,8,'queued');c.const(1,2);c.branch(0x33,15,'idle',1)
c.label('queued')
call(c,R,'getSurface',(SURF,),[12],3)
call(c,R,'getWidth',(I,),[12],4);call(c,R,'getHeight',(I,),[12],5)
c.string(1,'ARGB_8888');static(c,CFG,'valueOf',(CFG,S),[1],1)
static(c,BMP,'createBitmap',(BMP,I,I,CFG),[4,5,1],0)
c.const(2,0);c.const(9,-27)
static(c,'Landroid/graphics/HardwareRenderer;','copySurfaceInto',(I,SURF,'Landroid/graphics/Rect;',BMP),[3,2,0],7)
c.branch(0x39,7,'status')
c.const(9,-24)
call(c,BMP,'getByteCount',(I,),[0],4);call(c,BMP,'getRowBytes',(I,),[0],5)
c.array(0x46,6,13,14);c.branch(0x38,6,'alloc')
c.mv(1,6,0x21);c.branch(0x35,1,'copy',4)
c.label('alloc');c.typ(0x23,6|4<<4,'[B');c.array(0x4d,6,13,14)
c.label('copy');static(c,B,'wrap',(B,'[B'),[6],3)
call(c,BMP,'copyPixelsToBuffer',(V,'Ljava/nio/Buffer;'),[0,3])
c.label('copied');call(c,BMP,'recycle',(V,),[0])
c.branch(0x38,8,'send');call(c,IM,'close',(V,),[8])
c.label('send');send(c,11,4);send(c,11,5);send(c,11,2)
c.const(7,32768);c.label('write')
static(c,'Ljava/lang/Math;','min',(I,I,I),[7,4],5)
call(c,FILE,'write',(V,'[B',I,I),[11,6,2,5])
c.mv(2,5,0xb0);c.mv(4,5,0xb1);c.branch(0x3c,4,'write');ret(c)
c.label('idle');reply(c,11,0)
c.label('status')
# PixelCopy statuses 1..5 become -31..-35.
c.const(9,-30);c.mv(9,7,0xb1);c.branch(0x29,0,'cleanup')
c.label('link');c.emit(0x010d);c.const(9,-28);c.branch(0x29,0,'cleanup')
c.label('failure');c.emit(0x010d)
c.label('cleanup')
c.branch(0x38,0,'image');call(c,BMP,'recycle',(V,),[0])
c.label('image');c.branch(0x38,8,'reject');call(c,IM,'close',(V,),[8])
c.label('reject');c.const(1,-30);send(c,11,1);send(c,11,9);c.const(2,0);send(c,11,2);ret(c)
c.protect('read','copied',[('Ljava/lang/Exception;','failure'),('Ljava/lang/LinkageError;','link')])

touch=(I,I,I,I,I,'[J',I)
c=dex.define('touch',touch)
static(c,'Landroid/os/SystemClock;','uptimeMillis',(J,),[],2)
c.branch(0x39,11,'move')
c.array(0x4c,2,14,15)
c.label('move');c.array(0x45,0,14,15)
c.mv(4,11,1);c.mv(5,12,0x82);c.mv(6,13,0x82);c.const(7,0)
static(c,MOTION,'obtain',(MOTION,J,J,I,F,F,I),range(8),8)
c.const(9,0x1002);call(c,MOTION,'setSource',(V,I),[8,9])
call(c,EVENT,'setDisplayId',(V,I),[8,10])
static(c,INPUT,'getInstance',(INPUT,),[],0);c.const(1,0)
call(c,INPUT,'injectInputEvent',(Z,EVENT,I),[0,8,1],2)
call(c,MOTION,'recycle',(V,),[8]);ret(c,2)
# Active Android uptime and SOURCE_KEYBOARD are required. The two-argument
# constructor has eventTime=0 and the dispatcher can discard it as stale.
key=(I,I,I,I,I)
c=dex.define('key',key)
static(c,'Landroid/os/SystemClock;','uptimeMillis',(J,),[],1)
c.mv(3,1,4);c.mv(5,13,1);c.mv(6,14,1);c.const(7,0);c.mv(8,15,1)
c.const(9,-1);c.const(10,0);c.const(11,0);c.mv(13,12,1);c.const(12,0x101)
c.typ(0x22,0,KEY);c.invoke('direct',KEY,'<init>',(V,J,J,I,I,I,I,I,I,I,I),range(13))
c.mv(3,0);inject(c,3,13)

# One bounded UTF-8 commit on this display. Never read the host clipboard
# from Android. Consume the whole payload before touching the binder.
clip='Landroid/content/ClipData;';seq='Ljava/lang/CharSequence;'
binder='Landroid/os/IBinder;';api='Landroid/content/IClipboard;'
paste=(I,FILE,I,I,I)
c=dex.define('paste',paste)
c.branch(0x3d,14,'bad');c.const(0,65536);c.branch(0x36,14,'bad',0)
c.typ(0x23,0|14<<4,'[B');call(c,FILE,'readFully',(V,'[B'),[12,0])
c.label('clip')
c.typ(0x22,1,S);c.string(2,'UTF-8');c.invoke('direct',S,'<init>',(V,'[B',S),[1,0,2])
c.string(2,'VioDroid');static(c,clip,'newPlainText',(clip,seq,seq),[2,1],1)
c.string(2,'clipboard');static(c,'Landroid/os/ServiceManager;','getService',(binder,S),[2],0)
static(c,'Landroid/content/IClipboard$Stub;','asInterface',(api,binder),[0],0)
c.string(2,'com.android.shell');c.const(3,0);c.const(4,0)
c.invoke('interface',api,'setPrimaryClip',(V,clip,S,S,I),[0,1,2,3,4])
c.const(0,0);c.const(1,279);c.const(2,0)
c.branch(0x38,15,'press');c.const(1,50);c.const(2,0x1000)
c.label('press');static(c,D,'key',key,[13,0,1,2],3)
c.const(0,1);static(c,D,'key',key,[13,0,1,2],4)
c.label('end');c.branch(0x38,3,'bad');ret(c,4)
c.label('bad');c.const(0,0);ret(c,0)
c.label('failed');c.emit(0x010d);c.const(0,-1);ret(c,0)
c.protect('clip','end',[(THROW,'failed')])

# handle(port, manager, displays, readers, buffers, downTimes)
handler=(V,FILE,DM,'['+VD,'['+R,'[[B','[J')
c=dex.define('handle',handler)
for n in range(5):call(c,FILE,'readInt',(I,),[10],n)
# v0 opcode v1 slot v2..4 arguments v5 temporary v6 display v7 ID
c.branch(0x3a,1,'bad');c.const(5,3);c.branch(0x35,1,'bad',5)
c.const(5,1);c.branch(0x32,0,'configure',5)
c.array(0x46,6,12,1);c.branch(0x38,6,'bad');get_id(c,6,7)
for op,label in [(2,'frame'),(3,'touch'),(4,'key'),(5,'close'),(6,'paste')]:
    c.const(5,op);c.branch(0x32,0,label,5)
c.label('bad');reply(c,10,-1)
c.label('frame');c.array(0x46,8,13,1);c.branch(0x39,2,'surface')
static(c,D,'frame',frame,[10,8,14,1]);ret(c)
c.label('surface');static(c,D,'surfaceFrame',surface_frame,[10,8,14,1,2]);ret(c)
c.label('paste');static(c,D,'paste',paste,[10,7,2,3],0);send(c,10,0);ret(c)
c.label('key');static(c,D,'key',key,[7,2,3,4],0);send(c,10,0);ret(c)
c.label('close');call(c,VD,'release',(V,),[6]);c.array(0x46,8,13,1);call(c,R,'close',(V,),[8])
c.const(5,0)
for arr in [12,13,14]:c.array(0x4d,5,arr,1)
reply(c,10,1)
c.label('touch')
# v0..5 = display, action, x, y, times, slot
c.mv(0,7,1);c.mv(5,1,1);c.mv(1,2,1);c.mv(2,3,1);c.mv(3,4,1);c.mv(4,15)
static(c,D,'touch',touch,range(6),0);send(c,10,0);ret(c)
c.label('configure')
# v0..6 = manager, displays, readers, slot, w, h, dpi
c.mv(6,4,1);c.mv(5,3,1);c.mv(4,2,1);c.mv(3,1,1);c.mv(0,11);c.mv(1,12);c.mv(2,13)
static(c,D,'configure',alloc,range(7),0);send(c,10,0);ret(c)

c=dex.define('main',(V,'['+S))
static(c,'Landroid/os/Looper;','prepareMainLooper',(V,))
static(c,THREAD,'systemMain',(THREAD,),[],6)
call(c,THREAD,'getSystemContext',('Landroid/app/ContextImpl;',),[6],6)
c.string(7,'com.android.shell');c.const(8,2)
call(c,C,'createPackageContext',(C,S,I),[6,7,8],6)
c.string(7,'display');call(c,C,'getSystemService',(O,S),[6,7],1);c.typ(0x1f,1,DM)
c.const(6,0);c.array(0x46,7,15,6);c.string(8,'rw');c.typ(0x22,0,FILE)
c.invoke('direct',FILE,'<init>',(V,S,S),[0,7,8])
c.const(6,3)
for dest,typ in [(2,'['+VD),(3,'['+R),(4,'[[B'),(5,'[J')]:c.typ(0x23,dest|6<<4,typ)
# The host must wait for the port to reopen before sending any binary commands.
# Wire v1: version, number of independently addressable slots, RGBA+touch+key+recoverable frame errors.
for value in (0x56443130,3,127):
    c.const(6,value);send(c,0,6)
c.label('next');static(c,D,'handle',handler,range(6));c.branch(0x29,0,'next')
if __name__=='__main__':
    path=Path(__file__).resolve().parents[1]/'display.dex'
    path.write_bytes(dex.build());print(path.name,path.stat().st_size)
