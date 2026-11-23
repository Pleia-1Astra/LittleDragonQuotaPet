"""Import official GPT 60fps WebM into compact indexed QPA2 (tight-crop JPEG RGB + lossless Deflate Alpha) banks.
python prepare-motion60.py <motion zip> <ffmpeg executable>
Build-time only; runtime requires neither ffmpeg nor Python. Source video is decoded with libvpx-vp9 to retain alpha.
"""
import sys,subprocess,struct,zlib,json,hashlib,concurrent.futures
from pathlib import Path
from zipfile import ZipFile
from PIL import Image
from io import BytesIO
import numpy as np
root=Path(__file__).resolve().parent
archive=Path(sys.argv[1]);ffmpeg=sys.argv[2]
assert hashlib.sha256(archive.read_bytes()).hexdigest()=='db52ee89f764766710b2abbd74b8864bf1f3a30a4a311e0b3ef294c1ceda66a7'
out=root/'art/motion60';out.mkdir(parents=True,exist_ok=True)
cache=root/'inputs/motion60/video';cache.mkdir(parents=True,exist_ok=True)
W,H=240,300

def smart_bleed_rgb(crop_bgra):
 rgb=crop_bgra[:,:,[2,1,0]].astype(np.float32);a=crop_bgra[:,:,3]
 valid=(a>=16)
 if not np.any(valid):valid=(a>0)
 cur_rgb=rgb.copy();cur_rgb[~valid]=0.0;cur_v=valid.copy();ch,cw=cur_v.shape
 for _ in range(4):
  acc=np.zeros_like(cur_rgb);cnt=np.zeros((ch,cw),dtype=np.float32)
  for dy,dx in ((-1,0),(1,0),(0,-1),(0,1)):
   sy0,sy1=max(0,-dy),ch-max(0,dy);sx0,sx1=max(0,-dx),cw-max(0,dx)
   dy0,dy1=max(0,dy),ch-max(0,-dy);dx0,dx1=max(0,dx),cw-max(0,-dx)
   m=cur_v[sy0:sy1,sx0:sx1];acc[dy0:dy1,dx0:dx1]+=cur_rgb[sy0:sy1,sx0:sx1]*m[:,:,None];cnt[dy0:dy1,dx0:dx1]+=m
  fill=(~cur_v)&(cnt>0)
  if not np.any(fill):break
  cur_rgb[fill]=acc[fill]/cnt[fill,None];cur_v[fill]=True
 if np.any(~cur_v):cur_rgb[~cur_v]=0.0
 return np.clip(np.round(cur_rgb),0,255).astype(np.uint8)

def encode_qpa2_frame(raw):
 arr=np.frombuffer(raw,dtype=np.uint8).reshape(H,W,4);a=arr[:,:,3]
 ys,xs=np.where(a>0)
 if len(ys)==0:return struct.pack('<HHHHii',0,0,0,0,0,0)
 y0,y1=int(ys.min()),int(ys.max())+1;x0,x1=int(xs.min()),int(xs.max())+1
 cw,ch=x1-x0,y1-y0;crop=arr[y0:y1,x0:x1]
 jbuf=BytesIO();Image.fromarray(smart_bleed_rgb(crop),'RGB').save(jbuf,'JPEG',quality=86,subsampling=0,optimize=True)
 jb=jbuf.getvalue();ca=crop[:,:,3];sub_a=np.empty_like(ca);sub_a[:,0]=ca[:,0]
 if cw>1:sub_a[:,1:]=(ca[:,1:].astype(np.int16)-ca[:,:-1].astype(np.int16))&0xFF
 comp=zlib.compressobj(9,zlib.DEFLATED,-15);ab=comp.compress(sub_a.tobytes())+comp.flush()
 return struct.pack('<HHHHii',x0,y0,cw,ch,len(jb),len(ab))+jb+ab

def convert(entry):
 name=entry.split('/')[-2] if 'pet-characters' in entry else entry.split('/')[-2].split('-approved-')[0]
 target=out/(name+'.qpa')
 if target.exists():
  with target.open('rb') as f:
   h=struct.unpack('<4siiii',f.read(20))
  if h[0]==b'QPA2' and h[1:4]==(W,H,60):return {'id':name,'frames':h[4],'fps':60,'file':target.name,'source':entry,'sha256':hashlib.sha256(target.read_bytes()).hexdigest()}
 with ZipFile(archive) as z: data=z.read(entry)
 source=cache/(name+'.webm');source.write_bytes(data)
 # Full source canvas avoids clipping wings/jump; common 240x300 canvas for ALL poses/gaze.
 cmd=[ffmpeg,'-v','error','-c:v','libvpx-vp9','-i',str(source),'-vf',f'scale={W}:{H}:force_original_aspect_ratio=decrease,pad={W}:{H}:(ow-iw)/2:oh-ih:color=black@0,format=bgra','-fps_mode','passthrough','-f','rawvideo','pipe:1']
 p=subprocess.Popen(cmd,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
 frames=[];size=W*H*4
 while True:
  raw=p.stdout.read(size)
  if not raw:break
  assert len(raw)==size
  frames.append(encode_qpa2_frame(raw))
 error=p.stderr.read();assert p.wait()==0,error.decode(errors='replace')
 assert len(frames)>=100,(name,len(frames))
 temp=target.with_suffix('.tmp')
 with temp.open('wb') as f:
  f.write(struct.pack('<4siiii',b'QPA2',W,H,60,len(frames)))
  pos=20+len(frames)*12
  for data in frames:f.write(struct.pack('<qi',pos,len(data)));pos+=len(data)
  for data in frames:f.write(data)
 temp.replace(target)
 print(name,len(frames),'frames',target.stat().st_size,flush=True)
 return {'id':name,'frames':len(frames),'fps':60,'file':target.name,'source':entry,'sha256':hashlib.sha256(target.read_bytes()).hexdigest()}

with ZipFile(archive) as z: entries=[n for n in z.namelist() if n.endswith('/motion.webm')]
with concurrent.futures.ThreadPoolExecutor(max_workers=3) as ex: clips=list(ex.map(convert,entries))
(out/'manifest.json').write_text(json.dumps({'sourceURL':'https://github.com/lXiaoSel1/AI-Buddy/releases/download/v1.9.2/AI-Buddy-1.9.2-motion-chatgpt-60fps.zip','sourceSHA256':hashlib.sha256(archive.read_bytes()).hexdigest(),'format':'QPA2','width':W,'height':H,'fps':60,'clips':clips},indent=2),encoding='utf-8')

# First-frame fallbacks and gaze atlas share the full-video canvas to prevent scale/anchor jumps.
def frame(clip,index=0):
 data=(out/(clip+'.qpa')).read_bytes();magic=data[:4]
 offset,length=struct.unpack_from('<qi',data,20+index*12)
 payload=data[offset:offset+length]
 if magic==b'QPA1':
  raw=zlib.decompress(payload,-15)
  return Image.frombytes('RGBA',(W,H),raw,'raw','BGRA')
 x,y,cw,ch,jlen,alen=struct.unpack_from('<HHHHii',payload,0)
 out_arr=np.zeros((H,W,4),dtype=np.uint8)
 if cw>0 and ch>0:
  rgb=np.array(Image.open(BytesIO(payload[16:16+jlen])).convert('RGB'))
  sub=np.frombuffer(zlib.decompress(payload[16+jlen:16+jlen+alen],-15),dtype=np.uint8).reshape(ch,cw)
  alpha=np.cumsum(sub,axis=1,dtype=np.uint16).astype(np.uint8)
  block=np.zeros((ch,cw,4),dtype=np.uint8);mask=alpha>0
  block[mask,0:3]=rgb[mask];block[mask,3]=alpha[mask]
  out_arr[y:y+ch,x:x+cw]=block
 return Image.fromarray(out_arr,'RGBA')

for name,clip in {'pet.png':'idle','greeting.png':'wave','attention.png':'emotion-serious','working.png':'working','drag-left.png':'move-left','drag-right.png':'move-right','jump.png':'jump','cheerful.png':'emotion-cheerful','shy.png':'emotion-shy','sleep.png':'sleep-loop','wake.png':'wake'}.items():
 frame(clip).save(root/name if name=='pet.png' else root/'art'/name,optimize=True)
atlas=Image.new('RGBA',(W*12,H*10))
for i,n in enumerate(range(30,270,2)):atlas.paste(frame('look',n),((i%12)*W,(i//12)*H))
atlas.save(root/'art/gaze-atlas.png',optimize=True)
(root/'art/gaze-info.json').write_text(json.dumps({'frameWidth':W,'frameHeight':H,'count':120,'columns':12,'sourceFrames':list(range(30,270,2)),'runtimeGazeSource':'look.qpa; frames30..269; uses every source frame','eyeOrigin':[280/576,(300/624*260+40)/300]},indent=2),encoding='utf-8')
print('DONE',len(clips),'clips;',sum(c['frames'] for c in clips),'decoded frames',flush=True)
