using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
// Isolated diagnostic: fake demo controller only, never starts network polling and never
// touches user credentials or the real service. Nothing here forces a garbage collection:
// memory and GC counters describe the running application as it is.
//
//   ResourceProbe.exe <assemblyPath> [secondsPerPhase] [repeats]
//
// Every phase runs for the same wall time and the whole schedule repeats, so two builds
// can be compared by running the same command and diffing the sample lines.
class ResourceProbe {
 static readonly string[] Phases=new[]{"visible-idle","action","panel-open","hidden","shown-again"};
 static object Field(object obj,string name){
  if(obj==null)return null;
  var f=obj.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
  return f==null?null:f.GetValue(obj);
 }
 static object Prop(object obj,string name){
  if(obj==null)return null;
  var p=obj.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
  if(p==null||!p.CanRead)return null;
  try{return p.GetValue(obj,null);}catch{return null;}
 }
 static void Invoke(object obj,string name,params object[] args){
  if(obj==null)return;
  var m=obj.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
  if(m!=null)m.Invoke(obj,args);
 }
 static string Text(object value){
  if(value==null)return "unavailable";
  return Convert.ToString(value,CultureInfo.InvariantCulture);
 }
 static double Number(object value,double fallback){
  if(value==null)return fallback;
  try{return Convert.ToDouble(value,CultureInfo.InvariantCulture);}catch{return fallback;}
 }
 static string Fixed(object value,string format){
  if(value==null)return "unavailable";
  return Number(value,0).ToString(format,CultureInfo.InvariantCulture);
 }
 static string Invariant(double value,string format){return value.ToString(format,CultureInfo.InvariantCulture);}
 [STAThread] static int Main(string[] args){
  // WPF resolves framework assemblies through windir even in an isolated process.
  Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);
  if(args.Length<1){Console.WriteLine("usage: ResourceProbe <assemblyPath> [secondsPerPhase] [repeats]");return 2;}
  double phaseSeconds=args.Length>1?double.Parse(args[1],CultureInfo.InvariantCulture):3;
  int repeats=args.Length>2?int.Parse(args[2],CultureInfo.InvariantCulture):1;
  if(phaseSeconds<1)phaseSeconds=1;
  if(repeats<1)repeats=1;
  try{
   var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
   var controllerType=assembly.GetType("QuotaPet.PetController");
   using(var controller=(IDisposable)Activator.CreateInstance(controllerType,new object[]{true})){
    var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
    var pet=(Window)Activator.CreateInstance(assembly.GetType("QuotaPet.PetWindow"),new object[]{controller});
    var motion=Field(pet,"_motion");
    // Keep the pointer out of the measurement: no real user cursor input is sampled.
    if(motion!=null)motion.GetType().GetField("FollowCursor").SetValue(motion,false);
    var animationRef=Field(pet,"_animation");
    var diagnostics=animationRef==null?null:animationRef.GetType().GetProperty("DiagnosticsEnabled");
    if(diagnostics!=null&&diagnostics.CanWrite)diagnostics.SetValue(animationRef,true,null);
    // Actions must be scheduled on the window's own motion clock, otherwise the clip is
    // already expired when the window next ticks.
    var motionClock=Field(pet,"_motionClock") as Stopwatch;
    var playAction=motion==null?null:motion.GetType().GetMethod("Play",new[]{typeof(string),typeof(double)});
    var process=Process.GetCurrentProcess();
    Console.WriteLine("probe=quota-pet assembly="+Path.GetFileName(Path.GetFullPath(args[0]))+" phaseSeconds="+Invariant(phaseSeconds,"F1")+" repeats="+repeats);
    Console.WriteLine("sample,repeat,phase,seconds,cpuMs,cpuPercentOneCore,managedMiB,privateMiB,workingMiB,gc0,gc1,gc2,clip,draws,uiDrawMsMean,prefetchHits,inlineDecodes,readyFrames,prefetchBuffers,retainedQpaBytes");
    int phaseIndex=0,phaseTick=0,repeatIndex=0,sampleIndex=0,actionTurn=0;
    var clock=Stopwatch.StartNew();
    double phaseStarted=0;
    int gc0=GC.CollectionCount(0),gc1=GC.CollectionCount(1),gc2=GC.CollectionCount(2);
    process.Refresh();
    double cpuStarted=process.TotalProcessorTime.TotalSeconds;
    Action enterPhase=null;
    Action sample=null;
    enterPhase=delegate{
     string phase=Phases[phaseIndex];
     try{
      if(phase=="panel-open")Invoke(pet,"OpenPanelForTest");
      if(phase=="hidden"){pet.Hide();Invoke(pet,"TrimHiddenResources",null,EventArgs.Empty);}
      if(phase=="shown-again")pet.Show();
      if(phase=="action"||phase=="visible-idle"){if(!pet.IsVisible)pet.Show();}
     }catch(Exception ex){Console.WriteLine("  phase-setup-error phase="+phase+" "+ex.GetType().Name);}
     clock.Restart();phaseStarted=0;phaseTick=0;
     process.Refresh();cpuStarted=process.TotalProcessorTime.TotalSeconds;
     gc0=GC.CollectionCount(0);gc1=GC.CollectionCount(1);gc2=GC.CollectionCount(2);
    };
    sample=delegate{
     double seconds=Math.Max(0.001,clock.Elapsed.TotalSeconds-phaseStarted);
     process.Refresh();
     double cpu=process.TotalProcessorTime.TotalSeconds-cpuStarted;
     var animation=Field(pet,"_animation");
     var poses=Field(pet,"_petPoses");
     var gaze=Field(pet,"_gazeFrames");
     Console.WriteLine(String.Join(",",new string[]{
      (sampleIndex++).ToString(CultureInfo.InvariantCulture),
      repeatIndex.ToString(CultureInfo.InvariantCulture),
      Phases[phaseIndex],
      Invariant(seconds,"F2"),
      Invariant(cpu*1000,"F1"),
      Invariant(100*cpu/seconds,"F2"),
      Invariant(GC.GetTotalMemory(false)/1048576.0,"F2"),
      Invariant(process.PrivateMemorySize64/1048576.0,"F2"),
      Invariant(process.WorkingSet64/1048576.0,"F2"),
      (GC.CollectionCount(0)-gc0).ToString(CultureInfo.InvariantCulture),
      (GC.CollectionCount(1)-gc1).ToString(CultureInfo.InvariantCulture),
      (GC.CollectionCount(2)-gc2).ToString(CultureInfo.InvariantCulture),
      Text(Prop(animation,"DisplayedClip")),
      Text(Prop(animation,"DrawCount")),
      Fixed(Prop(animation,"AverageDrawMilliseconds"),"F3"),
      Text(Prop(animation,"PrefetchHits")),
      Text(Prop(animation,"InlineDecodes")),
      Text(Prop(animation,"ReadyFrameCount")),
      Text(Prop(animation,"PrefetchBufferCount")),
      Text(Prop(animation,"LoadedBytes"))
     }));
     Console.WriteLine("  detail phase="+Phases[phaseIndex]+" poses="+(poses==null?"unavailable":((IDictionary)poses).Count.ToString(CultureInfo.InvariantCulture))+" atlasFrames="+(gaze==null?"unavailable":((Array)gaze).Length.ToString(CultureInfo.InvariantCulture))+" prefetchDropped="+Text(Prop(animation,"PrefetchDropped"))+" ready="+Text(Prop(animation,"ReadySummary"))+" lastMiss="+Text(Prop(animation,"LastMiss")));
     clock.Restart();phaseStarted=0;process.Refresh();cpuStarted=process.TotalProcessorTime.TotalSeconds;
     gc0=GC.CollectionCount(0);gc1=GC.CollectionCount(1);gc2=GC.CollectionCount(2);
    };
    var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    var actions=new[]{"cheerful","jump","greeting","shy"};
    timer.Tick+=delegate{
     phaseTick++;
     if(Phases[phaseIndex]=="action"&&playAction!=null){
      // Rotate real clips so clip switches, transitions and decode work are exercised.
      double now=motionClock==null?clock.Elapsed.TotalSeconds:motionClock.Elapsed.TotalSeconds;
      try{playAction.Invoke(motion,new object[]{actions[actionTurn%actions.Length],now});}catch(Exception){}
      actionTurn++;
     }
     if(phaseTick<(int)Math.Round(phaseSeconds))return;
     sample();
     phaseIndex++;
     if(phaseIndex>=Phases.Length){phaseIndex=0;repeatIndex++;}
     if(repeatIndex>=repeats){timer.Stop();pet.Close();app.Shutdown();return;}
     enterPhase();
    };
    enterPhase();
    timer.Start();
    app.Run();
   }
   return 0;
  }catch(Exception ex){Console.WriteLine(ex);return 1;}
 }
}
