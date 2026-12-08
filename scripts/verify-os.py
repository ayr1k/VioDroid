"""Check the ISO as consumed by the Violet boot extractor. No guest is started."""
from pathlib import Path
import hashlib,struct,subprocess,sys,zlib

root=Path(__file__).resolve().parents[1]
iso=Path(sys.argv[1])
if sys.flags.optimize: raise RuntimeError("Run without -O")
with iso.open('rb') as f:
    digest=hashlib.file_digest(f,'sha256').hexdigest()
    assert 'ImageHash="'+digest+'"' in (root/'src/SystemImage.cs').read_text('utf8')
    for base in (16,18):
        f.seek(base*2048+80)
        assert f.read(8)==struct.pack('<I',iso.stat().st_size//2048)+struct.pack('>I',iso.stat().st_size//2048)
    for pos in [41514,82114]:
        f.seek(pos+2)
        rec=f.read(16)
        lba,n=struct.unpack_from('<I4xI',rec)
        assert struct.unpack_from('>I4xI',rec,4)==(lba,n)
        assert lba*2048==2342518784
print('Verified ISO SHA-256',digest)
rd=subprocess.check_output(['tar.exe','-xOf',str(iso),'initrd.img'])
assert len(rd)==n
assert hashlib.sha256(rd[:8492807]).hexdigest()=='f350030b9056d550daa9ea3a96ab0d91c7115c1052699fdfe0a500f0fc27ba23'
at=(8492807+3)&~3
entries={}
while at<len(rd):
    assert rd[at:at+6]==b'070701'
    fields=[int(rd[at+6+i*8:at+14+i*8],16) for i in range(13)]
    at+=110
    name=rd[at:at+fields[11]-1].decode('ascii')
    at=(at+fields[11]+3)&~3
    assert name not in entries
    entries[name]=rd[at:at+fields[6]]
    at=(at+fields[6]+3)&~3
assert list(entries)==['init','viodroid-boot.sh','viodroid.dex','TRAILER!!!'] and at==len(rd)
assert entries['init'].count(b'\nmount_data\n. /viodroid-boot.sh\nmount_sdcard\n')==1
boot=entries['viodroid-boot.sh']
assert boot==(root/'os/guest/boot.sh').read_bytes() and b'\r' not in boot
assert b'org.viodroid.Display' in boot and b'start viodroid_profile' in boot
print('Verified primary, Joliet, original ramdisk, init hook, guest service and boot profile')
dex=entries['viodroid.dex']
sys.path.insert(0,str(root/'os/build'))
import display
assert dex==(root/'os/display.dex').read_bytes()==display.dex.build()
assert dex[:8]==b'dex\n035\0' and hashlib.sha1(dex[32:]).digest()==dex[12:32]
assert struct.unpack_from('<I',dex,8)[0]==zlib.adler32(dex[12:])
size,header,endian,_,_,mp=struct.unpack_from('<6I',dex,32)
assert (size,header,endian)==(len(dex),112,0x12345678)
count=struct.unpack_from('<I',dex,mp)[0]
items=list(struct.iter_unpack('<HHII',dex[mp+4:]))
assert len(items)==count and [v[3] for v in items]==sorted(v[3] for v in items)
assert {v[0]:v[2] for v in items}[0x2001]==10
for name in ['createVirtualDisplay','acquireLatestImage','isValid','copySurfaceInto','surfaceFrame','wrapHardwareBuffer','copyPixelsToBuffer','getHardwareBuffer','injectInputEvent','setDisplayId','uptimeMillis','setPrimaryClip','readFully','paste','org/viodroid/Display']:
    assert name.encode() in dex
print('Verified reproducible DEX, header, maps and checksums. Runtime boot and ART execution remain untested.')
