using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuotaPet;
class ArtTests {
 static int count;
 static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);count++;}
 [STAThread] static int Main(){string temp=Path.Combine(Path.GetTempPath(),"PetArt-"+Guid.NewGuid().ToString("N")+".png");try{
  int width=0,height=0;
  foreach(string relative in new[]{"pet.png","art/greeting.png","art/attention.png","art/working.png","art/drag-left.png","art/drag-right.png","art/jump.png","art/cheerful.png","art/shy.png","art/sleep.png","art/wake.png"}){
   var image=PetArt.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,relative));int w=image.PixelWidth,h=image.PixelHeight;
   if(width==0){width=w;height=h;}
   Check(w==width&&h==height,relative+" shares aligned canvas");
   var p=new byte[w*h*4];image.CopyPixels(p,w*4,0);int clear=0,solid=0,partial=0;
   for(int i=3;i<p.Length;i+=4){if(p[i]==0)clear++;else {solid++;if(p[i]<255)partial++;}}
   Check(p[3]==0&&p[(w*h-1)*4+3]==0&&clear>w*h/10&&solid>w*h/8,relative+" transparent background and visible foreground");
   Check(partial>0&&image.IsFrozen,relative+" soft alpha edges and immutable render");
   int edge=0;for(int x=0;x<w;x++)edge+=p[x*4+3]+p[((h-1)*w+x)*4+3];for(int y=0;y<h;y++)edge+=p[(y*w)*4+3]+p[(y*w+w-1)*4+3];
   Check(edge==0,relative+" no clipping at image boundary");
  }
  var gaze=PetArt.LoadGaze(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"art/gaze-atlas.png"));
  Check(gaze.Length==120,"120 calibrated gaze tiles loaded");
  bool aligned=true,transparent=true;foreach(var tile in gaze){aligned &= tile.PixelWidth==width&&tile.PixelHeight==height&&tile.IsFrozen;var data=new byte[width*height*4];tile.CopyPixels(data,width*4,0);transparent &= data[3]==0;}
  Check(aligned&&transparent,"every gaze tile is aligned frozen and transparent");
  Check(gaze[0]!=gaze[30]&&gaze[30]!=gaze[60],"direction tiles are independent immutable crops");
  Check(PetArt.LoadGaze(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png")).Length==0,"missing gaze atlas degrades without exception");
  // Transparent pixels may contain arbitrary RGB; those must never trigger chroma keying.
  byte[] rgba={0,255,0,0,0,255,0,255,0,255,0,0,0,255,0,0};
  var bitmap=BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,rgba,8);
  var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var f=File.Create(temp))png.Save(f);
  var loaded=PetArt.Load(temp);var pixels=new byte[16];loaded.CopyPixels(pixels,8,0);
  Check(pixels[7]==255,"native alpha preserves green foreground next to transparent corner");
  rgba=new byte[]{0,255,0,255,0,0,255,255,0,255,0,255,0,255,0,255};
  bitmap=BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,rgba,8);png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var f=File.Create(temp))png.Save(f);
  loaded=PetArt.Load(temp);loaded.CopyPixels(pixels,8,0);Check(pixels[3]==0&&pixels[7]==255,"legacy opaque green background still supported");
  Console.WriteLine("TOTAL ART: "+count+" passed; canvas="+width+"x"+height);return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}finally{if(File.Exists(temp))File.Delete(temp);}}
}
