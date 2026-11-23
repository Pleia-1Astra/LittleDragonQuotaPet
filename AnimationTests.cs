using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using QuotaPet;
class AnimationTests {
 static void LoadClip(PetAnimationPlayer player,string id){var wait=Stopwatch.StartNew();do{player.Draw(id,.5,-1,true);System.Threading.Thread.Sleep(5);}while((player.DisplayedClip!=id||player.LoadedCount==0)&&wait.ElapsedMilliseconds<5000);Check(player.DisplayedClip==id&&player.LoadedCount>0,"load for cache regression: "+id);}
 static int count;static void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS: "+name);}
 [STAThread] static int Main(){try{
  AppDomain.MonitoringIsEnabled=true;
  string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"art","motion60");int total=0;
  foreach(string path in Directory.GetFiles(dir,"*.qpa")){
   var clip=new PetAnimationBank(path);Check(clip.Fps==60&&clip.Count==310,"real 60fps 310-frame clip: "+Path.GetFileName(path));
   var data=new byte[clip.Width*clip.Height*4];var signatures=new HashSet<int>();bool hasAlpha=false;var t=Stopwatch.StartNew();
   for(int i=0;i<clip.Count;i++){clip.Decode(i,data);unchecked{int hash=17;for(int j=0;j<data.Length;j+=97)hash=hash*31+data[j];signatures.Add(hash);}if(data[3]==0)hasAlpha=true;}
   Check(signatures.Count>100&&hasAlpha,"distinct animated transparent frames: "+Path.GetFileName(path));
   Check(clip.At(0)==0&&clip.At(1.0/60+.00001)==1&&clip.At(1)==60&&clip.At(310.0/60)==0,"60Hz timeline and wrap: "+Path.GetFileName(path));
   Console.WriteLine("  decode mean ms="+(t.Elapsed.TotalMilliseconds/clip.Count).ToString("F2"));total++;
  }
  Check(total==24,"all 24 original 60fps resources imported");
  bool invalid=false;try{new PetAnimationBank(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"pet.png"));}catch(InvalidDataException){invalid=true;}Check(invalid,"reject non-animation payload");
  // Frame decoding must not wrap each frame in a fresh MemoryStream. The residual
  // allocation is DeflateStream's own inflater window, which .NET Framework gives us
  // no reuse hook for, so the real fix is to keep that work off the UI thread (below).
  var allocBank=new PetAnimationBank(Path.Combine(dir,"idle.qpa"));var allocBuffer=new byte[240*300*4];
  allocBank.Decode(0,allocBuffer);allocBank.Decode(1,allocBuffer);
  long allocFrom=AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
  for(int i=0;i<60;i++)allocBank.Decode(i,allocBuffer);
  long allocPerFrame=(AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize-allocFrom)/60;
  Console.WriteLine("  decode allocation bytes/frame="+allocPerFrame);
  Check(allocPerFrame<90000,"frame decode stays within the inflater allocation cost");
  // The reused per-thread reader must not pin the packed clip after TrimCache.
  var sliceField=typeof(PetAnimationBank).GetField("_slice",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
  var slice=sliceField.GetValue(null);
  var sliceData=slice.GetType().GetField("_data",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
  Check(sliceData.GetValue(slice)==null,"per-thread frame reader releases the packed clip after decoding");
  // Re-displaying the frame already on screen must not allocate per call (the old
  // implementation allocated a LinkedList node every tick). Run before any prefetch
  // worker exists so the process-wide allocation counter only sees this thread.
  var repeat=new PetAnimationPlayer(dir);repeat.PrefetchEnabled=false;
  var repeatWait=Stopwatch.StartNew();
  while(repeat.DisplayedClip!="idle"&&repeatWait.ElapsedMilliseconds<5000){repeat.Draw("idle",0,-1,true);System.Threading.Thread.Sleep(5);}
  Check(repeat.DisplayedClip=="idle","allocation baseline clip loads");
  repeat.Draw("idle",0,-1,true);
  long repeatFrom=AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
  for(int i=0;i<50;i++)repeat.Draw("idle",0,-1,true);
  long repeatPerCall=(AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize-repeatFrom)/50;
  Console.WriteLine("  repeated frame allocation bytes/call="+repeatPerCall);
  Check(repeatPerCall<150,"an already displayed frame allocates nothing: "+repeatPerCall+" bytes/call");
  var player=new PetAnimationPlayer(dir);var wait=Stopwatch.StartNew();while(player.Draw("wave",0,-1,false)==null&&wait.ElapsedMilliseconds<3000)System.Threading.Thread.Sleep(10);
  Check(player.DisplayedClip=="wave","runtime async player loads actual clip");
  bool cadence=true;for(int i=0;i<60;i++){player.Draw("wave",i/60.0+.000001,-1,false);cadence &= player.DisplayedFrame==i;}Check(cadence,"runtime displays 60 sequential source frames in one-second timeline");
  player.Draw("wave",3,-1,true);Check(player.DisplayedFrame==0,"reduced motion freezes source video");
  foreach(string id in new[]{"idle","jump","working","sleep-loop"}){wait.Restart();while(player.DisplayedClip!=id&&wait.ElapsedMilliseconds<3000){player.Draw(id,0,-1,false);System.Threading.Thread.Sleep(10);}}Check(player.LoadedCount<=3&&player.DisplayedClip=="sleep-loop","runtime cache bounded to three clips");
  player.Draw("does-not-exist",0,-1,false);Check(player.DisplayedClip=="sleep-loop","missing clip retains last valid frame");
  byte[] black={0,0,0,255},white={255,255,255,255},pixel=new byte[4];
  PetAnimationPlayer.BlendPixels(black,white,pixel,.5);Check(pixel[0]==128&&pixel[3]==255,"transition midpoint preserves opaque alpha");
  PetAnimationPlayer.BlendPixels(new byte[]{0,255,0,0},new byte[]{0,0,255,255},pixel,.5);Check(pixel[0]==0&&pixel[1]==0&&pixel[2]==255&&pixel[3]==128,"transition handles transparent edges without color bleed");
  PetAnimationPlayer.BlendPixels(black,white,pixel,0);Check(pixel[0]==0&&pixel[3]==255,"transition starts at exact old frame");PetAnimationPlayer.BlendPixels(black,white,pixel,1);Check(pixel[0]==255&&pixel[3]==255,"transition ends at exact new frame");
  // Preload two resources, then drive an exact test timeline independent of disk speed.
  foreach(string id in new[]{"wave","idle"}){wait.Restart();while(player.DisplayedClip!=id&&wait.ElapsedMilliseconds<3000){player.DrawAt(id,0,-1,true,0);System.Threading.Thread.Sleep(10);}}
  var start=player.DrawAt("wave",0,-1,false,10);var before=new byte[240*300*4];start.CopyPixels(before,240*4,0);
  Check(player.TransitionWeight==0,"clip switch starts smooth transition after source is available");
  var mid=player.DrawAt("wave",.1,-1,false,10.11);Check(Math.Abs(player.TransitionWeight-.5)<.00001,"clip transition has smooth midpoint at 110ms");
  var displayed=new byte[before.Length];mid.CopyPixels(displayed,240*4,0);player.DrawAt("idle",0,-1,false,10.12).CopyPixels(before,240*4,0);bool same=true;for(int i=0;i<before.Length;i++)if(before[i]!=displayed[i]){same=false;break;}Check(same,"interrupted transition starts from currently displayed mixed frame");
  player.DrawAt("idle",.3,-1,false,10.35);Check(player.TransitionWeight==1,"transition completes after 220ms");
  player.DrawAt("wave",0,-1,true,11);Check(player.TransitionWeight==1,"reduced motion bypasses transition");
  var cached=new PetAnimationPlayer(dir);LoadClip(cached,"idle");LoadClip(cached,"wave");LoadClip(cached,"working");
  cached.Draw("idle",.5,-1,true);LoadClip(cached,"jump");
  var cache=(Dictionary<string,PetAnimationBank>)typeof(PetAnimationPlayer).GetField("_cache",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(cached);
  Check(cache.ContainsKey("idle")&&!cache.ContainsKey("wave"),"LRU preserves recently used clip instead of FIFO");
  LoadClip(cached,"throw-loop");LoadClip(cached,"throw-start");LoadClip(cached,"wake");
  long bytes=0;foreach(var bank in cache.Values)bytes+=bank.CompressedBytes;
  Check(cached.LoadedCount<=3&&cached.LoadedBytes==bytes&&bytes<=PetAnimationPlayer.CacheBudgetBytes,"retained compressed cache obeys 64MiB byte budget");
  var last=cached.Draw("wake",.5,-1,true);cached.TrimCache();
  Check(cached.LoadedCount==0&&cached.LoadedBytes==0&&cached.DisplayedClip=="wake","trim releases all compressed arrays but retains displayed clip");
  Check(Object.ReferenceEquals(last,cached.Draw("missing-resource",0,-1,false))&&cached.IsUnavailable("missing-resource"),"trim retains last bitmap and reports missing clip");
  LoadClip(cached,"wake");Check(cached.LoadedBytes>0,"same displayed clip reloads after trim");
  var pendingTrim=new PetAnimationPlayer(dir);pendingTrim.Draw("wave",0,-1,false);pendingTrim.TrimCache();
  var drainWait=Stopwatch.StartNew();while(pendingTrim.DisplayedClip!="idle"&&drainWait.ElapsedMilliseconds<5000){pendingTrim.Draw("idle",.5,-1,true);System.Threading.Thread.Sleep(5);}
  Check(pendingTrim.DisplayedClip=="idle"&&pendingTrim.LoadedCount==1,"trim during async load discards obsolete result and resumes");
  var invalidDir=Path.Combine(Path.GetTempPath(),"QuotaPetAnimation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(invalidDir);
  try{using(var oversized=File.Create(Path.Combine(invalidDir,"large.qpa")))oversized.SetLength(PetAnimationPlayer.CacheBudgetBytes+1);var oversizedPlayer=new PetAnimationPlayer(invalidDir);oversizedPlayer.Draw("large",0,-1,false);Check(oversizedPlayer.IsUnavailable("large")&&oversizedPlayer.LoadedBytes==0,"oversized clip rejected before asynchronous whole-file read");File.WriteAllBytes(Path.Combine(invalidDir,"bad.qpa"),new byte[24]);var broken=new PetAnimationPlayer(invalidDir);var deadline=Stopwatch.StartNew();while(!broken.IsUnavailable("bad")&&deadline.ElapsedMilliseconds<3000){broken.Draw("bad",0,-1,false);System.Threading.Thread.Sleep(5);}Check(broken.IsUnavailable("bad")&&broken.LoadedCount==0,"failed async loading is consumed and not cached");broken.TrimCache();Check(broken.Draw("bad",0,-1,false)==null,"failed asset is not retried every frame");}finally{Directory.Delete(invalidDir,true);}
  // ----- background prefetch: bounded buffers, identical output, self-stopping -----
  var prefetch=new PetAnimationPlayer(dir);var prefetchWait=Stopwatch.StartNew();
  while(prefetch.DisplayedClip!="wave"&&prefetchWait.ElapsedMilliseconds<5000){prefetch.Draw("wave",0,-1,false);System.Threading.Thread.Sleep(5);}
  Check(prefetch.DisplayedClip=="wave","prefetch player loads the real clip");
  for(int i=0;i<40;i++){prefetch.Draw("wave",(i+1)/60.0,-1,false);System.Threading.Thread.Sleep(4);}
  Check(prefetch.PrefetchHits>=10,"sequential playback is served by background decode: hits="+prefetch.PrefetchHits+" inline="+prefetch.InlineDecodes);
  Check(prefetch.PrefetchBufferCount<=PetAnimationPlayer.MaxPrefetchBuffers&&prefetch.ReadyFrameCount<=PetAnimationPlayer.MaxPrefetchBuffers,"prefetch stays inside the bounded frame buffer pool");
  var direct=new PetAnimationBank(Path.Combine(dir,"wave.qpa"));
  var expectedPixels=new byte[240*300*4];var drawnPixels=new byte[240*300*4];int sampleFrame=37;
  direct.Decode(sampleFrame,expectedPixels);
  prefetch.DrawAt("wave",0,sampleFrame,false,30).CopyPixels(drawnPixels,240*4,0);
  bool identicalFrame=true;for(int i=0;i<expectedPixels.Length;i++)if(expectedPixels[i]!=drawnPixels[i]){identicalFrame=false;break;}
  Check(identicalFrame,"prefetched or inline frame is byte-identical to a direct decode");
  // Reduced motion toggled while a transition is still running must show the exact frame.
  var idleWait=Stopwatch.StartNew();
  while(prefetch.DisplayedClip!="idle"&&idleWait.ElapsedMilliseconds<5000){prefetch.DrawAt("idle",0,0,true,49);System.Threading.Thread.Sleep(5);}
  Check(prefetch.DisplayedClip=="idle","transition source clip loads");
  prefetch.DrawAt("wave",0,0,false,50);
  prefetch.DrawAt("wave",.05,0,false,50.1);
  var cancelled=prefetch.DrawAt("wave",0,0,true,50.12);
  Check(prefetch.TransitionWeight==1,"reduced motion cancels a running transition");
  var cancelledPixels=new byte[240*300*4];cancelled.CopyPixels(cancelledPixels,240*4,0);
  var waveBank=new PetAnimationBank(Path.Combine(dir,"wave.qpa"));var expectCancelled=new byte[240*300*4];waveBank.Decode(0,expectCancelled);
  bool cleanFrame=true;for(int i=0;i<expectCancelled.Length;i++)if(expectCancelled[i]!=cancelledPixels[i]){cleanFrame=false;break;}
  Check(cleanFrame,"cancelled transition shows the exact target frame, not a residual blend");
  // A corrupt frame must leave the displayed composition untouched.
  var corruptDir=Path.Combine(Path.GetTempPath(),"QuotaPetCorrupt-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(corruptDir);
  try{
   var raw=File.ReadAllBytes(Path.Combine(dir,"wave.qpa"));
   long firstOffset=BitConverter.ToInt64(raw,20);int firstLength=BitConverter.ToInt32(raw,28);
   var validFrame=new byte[firstLength];Array.Copy(raw,firstOffset,validFrame,0,firstLength);
   var truncated=new byte[16];Array.Copy(validFrame,0,truncated,0,truncated.Length);
   long header=20+2*12;long secondOffset=header+validFrame.Length;
   var file=new byte[secondOffset+truncated.Length];
   Array.Copy(raw,0,file,0,4);
   Array.Copy(BitConverter.GetBytes(240),0,file,4,4);Array.Copy(BitConverter.GetBytes(300),0,file,8,4);
   Array.Copy(BitConverter.GetBytes(60),0,file,12,4);Array.Copy(BitConverter.GetBytes(2),0,file,16,4);
   Array.Copy(BitConverter.GetBytes(header),0,file,20,8);Array.Copy(BitConverter.GetBytes(validFrame.Length),0,file,28,4);
   Array.Copy(BitConverter.GetBytes(secondOffset),0,file,32,8);Array.Copy(BitConverter.GetBytes(truncated.Length),0,file,40,4);
   Array.Copy(validFrame,0,file,header,validFrame.Length);Array.Copy(truncated,0,file,secondOffset,truncated.Length);
   File.WriteAllBytes(Path.Combine(corruptDir,"corrupt.qpa"),file);
   var corruptPlayer=new PetAnimationPlayer(corruptDir);
   var corruptWait=Stopwatch.StartNew();
   while(corruptPlayer.DisplayedClip!="corrupt"&&corruptWait.ElapsedMilliseconds<5000){corruptPlayer.DrawAt("corrupt",0,0,false,1);System.Threading.Thread.Sleep(5);}
   Check(corruptPlayer.DisplayedClip=="corrupt","corrupt asset loads its first valid frame");
   var goodPixels=new byte[240*300*4];var goodBitmap=corruptPlayer.DrawAt("corrupt",0,0,false,1.1);goodBitmap.CopyPixels(goodPixels,240*4,0);
   var afterFailure=corruptPlayer.DrawAt("corrupt",0,1,false,1.2);
   var afterPixels=new byte[240*300*4];
   Check(Object.ReferenceEquals(goodBitmap,afterFailure),"a damaged frame keeps the last valid bitmap");
   afterFailure.CopyPixels(afterPixels,240*4,0);
   bool preserved=true;for(int i=0;i<goodPixels.Length;i++)if(goodPixels[i]!=afterPixels[i]){preserved=false;break;}
   Check(preserved&&corruptPlayer.IsUnavailable("corrupt"),"a damaged frame never overwrites the displayed composition");
  }finally{Directory.Delete(corruptDir,true);}
  prefetch.TrimCache();
  Check(prefetch.ReadyFrameCount==0&&prefetch.LoadedCount==0,"trim drops decoded prefetch frames and compressed data");
  var stopWait=Stopwatch.StartNew();
  while(prefetch.PrefetchRunning&&stopWait.ElapsedMilliseconds<8000)System.Threading.Thread.Sleep(50);
  Check(!prefetch.PrefetchRunning,"idle prefetch worker exits instead of holding a thread");
  var noPrefetch=new PetAnimationPlayer(dir);noPrefetch.PrefetchEnabled=false;var noPrefetchWait=Stopwatch.StartNew();
  while(noPrefetch.DisplayedClip!="wave"&&noPrefetchWait.ElapsedMilliseconds<5000){noPrefetch.Draw("wave",0,-1,false);System.Threading.Thread.Sleep(5);}
  for(int i=0;i<10;i++)noPrefetch.Draw("wave",(i+1)/60.0,-1,false);
  Check(noPrefetch.DisplayedClip=="wave"&&noPrefetch.PrefetchHits==0&&!noPrefetch.PrefetchRunning,"prefetch can be disabled and still renders inline");
  Console.WriteLine("  ui draw mean ms="+prefetch.AverageDrawMilliseconds.ToString("F3")+" draws="+prefetch.DrawCount);
  Console.WriteLine("TOTAL ANIMATION: "+count+" passed");return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}}
}
