# Offline verification only: inspect alpha bounds, never modify artwork.
import pathlib,struct,zlib,json
root=pathlib.Path(__file__).parent/'art'/'motion60'
result={}
for p in sorted(root.glob('*.qpa')):
 data=p.read_bytes();w,h,fps,n=struct.unpack_from('<4i',data,4);tops=[];bottoms=[]
 for i in range(n):
  off,size=struct.unpack_from('<qi',data,20+12*i)
  frame=zlib.decompress(data[off:off+size],-15)
  occupied=[y for y in range(h) if max(frame[y*w*4+3:(y+1)*w*4:4],default=0)>8]
  if occupied:tops.append(occupied[0]);bottoms.append(occupied[-1]+1)
 result[p.stem]={'top':min(tops),'bottom':max(bottoms),'maxTop':max(tops),'frames':n}
 print(p.stem,result[p.stem])
(root.parent.parent/'motion-bounds.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
