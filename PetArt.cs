using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuotaPet {
 // Keep native alpha for the GPT character. Legacy opaque green-screen art is still supported.
 // Edge-connected background removal protects matching colors inside the character.
 public static class PetArt {
  public static BitmapSource[] LoadGaze(string path){
   if(!File.Exists(path))return new BitmapSource[0];
   var atlas=Load(path);
   if(atlas.PixelWidth!=2880||atlas.PixelHeight!=3000)throw new InvalidDataException("Unexpected gaze atlas dimensions");
   var frames=new BitmapSource[120];
   for(int i=0;i<frames.Length;i++){var frame=new CroppedBitmap(atlas,new System.Windows.Int32Rect((i%12)*240,(i/12)*300,240,300));frame.Freeze();frames[i]=frame;}
   return frames;
  }
  public static BitmapSource Load(string path){
   BitmapFrame frame;using(var stream=File.OpenRead(path)){var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);frame=decoder.Frames[0];}
   var source=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
   // Inspect only the top-left pixel first: native-alpha art needs no green-screen chroma
   // key pass and can skip allocating a full-frame pixel copy (34.5MB for gaze-atlas.png).
   var corner=new byte[4];source.CopyPixels(new System.Windows.Int32Rect(0,0,1,1),corner,4,0);
   int b=corner[0],g=corner[1],r=corner[2];bool green=corner[3]==255&&g>r+12&&g>b+8;
   if(!green){source.Freeze();return source;}
   int w=source.PixelWidth,h=source.PixelHeight;int stride=w*4;var p=new byte[stride*h];source.CopyPixels(p,stride,0);
   var seen=new bool[w*h];var queue=new Queue<int>();Action<int> add=index=>{if(seen[index])return;int o=index*4;int d=Math.Abs(p[o]-b)+Math.Abs(p[o+1]-g)+Math.Abs(p[o+2]-r);if(d<=85){seen[index]=true;queue.Enqueue(index);}};
   for(int x=0;x<w;x++){add(x);add((h-1)*w+x);}for(int y=0;y<h;y++){add(y*w);add(y*w+w-1);}while(queue.Count>0){int i=queue.Dequeue();p[i*4+3]=0;int x=i%w,y=i/w;if(x>0)add(i-1);if(x+1<w)add(i+1);if(y>0)add(i-w);if(y+1<h)add(i+w);}
   var output=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,p,stride);output.Freeze();return output;
  }
 }
}
