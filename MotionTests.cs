using System;
using QuotaPet;
class MotionTests {
 static int count;
 static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS: "+name);}
 static bool Near(double a,double b){return Math.Abs(a-b)<0.001;}
 static int Main(){try{
  var m=new PetMotion();Check(m.Tick(0,false)=="idle","no pointer starts idle");
  foreach(var c in new[]{new[]{0.0,-100,0},new[]{100.0,0,90},new[]{0.0,100,180},new[]{-100.0,0,270}}){m=new PetMotion{ReducedMotion=true};m.Cursor(c[0],c[1],0,true);Check(m.Tick(0,false)=="look"&&Near(m.Angle,c[2])&&m.GazeFrame==(int)(c[2]/3),"cardinal direction "+c[2]);}
  m=new PetMotion();m.Cursor(0,0,0,true);Check(!m.HasGaze,"eye deadzone avoids jitter");m.Cursor(double.NaN,0,0,true);Check(!m.HasGaze,"invalid pointer ignored");
  m.Cursor(0,-100,0,true);m.Tick(0,false);m.Cursor(100,0,0.033,true);m.Tick(0.033,false);Check(m.Angle>0&&m.Angle<90,"gaze glides instead of snapping");for(int i=2;i<20;i++)m.Tick(i*.033,false);Check(Math.Abs(m.Angle-90)<0.1,"gaze converges to target");
  Check(PetMotion.Arc(359,1)==2&&PetMotion.Arc(1,359)==-2,"wrap crosses zero using shortest arc");
  m.FollowCursor=false;Check(m.Tick(1,false)=="idle","follow toggle disables gaze");m.Status="attention";Check(m.Tick(1,false)=="attention","attention retained without gaze");m.FollowCursor=true;Check(m.Tick(1,false)=="look","warnings keep cursor responsive while label stays informative");m.Status="working";Check(m.Tick(1,false)=="working","query pose takes priority over gaze");
  Check(m.Play("greeting",1)&&m.Tick(1,false)=="greeting","touch temporarily overrides base state");Check(m.Tick(6.2,false)=="working","action expires back to current state");m.Play("cheerful",3);m.Dragging=true;m.DragDirection=-1;Check(m.Tick(3,false)=="drag-left","drag left overrides manual pose");m.DragDirection=1;Check(m.Tick(3.1,false)=="drag-right","drag direction changes");m.Dragging=false;m.Status="idle";Check(m.Tick(8.2,false)=="look","release returns to gaze after action expires");
  Check(!m.Play("unknown",6),"unknown action rejected");m.Play("sleep",6);Check(m.Tick(6,false)=="sleep"&&m.Sleeping,"manual sleep holds");m.Cursor(10,100,7,false);Check(m.Tick(7,false)=="sleep","stationary cursor cannot wake pet");m.Cursor(20,100,8,true);Check(m.Tick(8,false)=="wake"&&!m.Sleeping,"real cursor movement wakes pet");Check(m.Tick(13.2,false)=="look","wake returns to gaze");
  m=new PetMotion();Check(m.Tick(299,true)=="idle"&&m.Tick(300,true)=="sleep","five minutes of inactivity sleeps");m.Status="working";Check(m.Tick(301,true)=="working"&&!m.Sleeping,"refresh wakes sleeping pet");m=new PetMotion();Check(m.Tick(400,false)=="idle","open panel suppresses automatic sleep");m.Dragging=true;Check(m.Tick(401,true)=="drag-right"&&!m.Sleeping,"dragging suppresses automatic sleep");
  m=new PetMotion();m.Play("jump",10);Check(m.Tick(14,false)=="jump","jump plays full original video instead of synthetic bob");Check(m.Tick(15.2,false)=="idle","full 310-frame action completes");m.Play("sleep-enter",20);m.Tick(25.2,false);Check(m.Sleeping,"sleep-enter transitions to sleep loop");Check(m.Play("throw-loop",26),"extra original 60fps clips selectable");
  for(int i=0;i<360;i++){m=new PetMotion{ReducedMotion=true};double a=i*Math.PI/180;m.Cursor(Math.Sin(a)*100,-Math.Cos(a)*100,0,true);m.Tick(0,false);if(m.GazeFrame<0||m.GazeFrame>=120)throw new Exception("frame out of range");}Check(true,"full 360-degree sweep always within atlas");
  // ----- time-based progress, exact settling and cheap stable gaze -----
  var exact=new PetMotion{ReducedMotion=true};exact.Cursor(200,0,0,true);double cardinalTarget=exact.Angle;
  m=new PetMotion();m.Play("greeting",10);m.Tick(10+PetMotion.ActionSeconds*0.5,false);
  Check(Math.Abs(m.ActionProgress-0.5)<0.01,"action progress follows wall clock instead of tick count");
  m=new PetMotion{ReducedMotion=true};m.Cursor(0,-200,0,true);m.Cursor(200,0,0,true);m.Tick(0,false);
  Check(m.Angle==cardinalTarget,"reduced motion reaches the exact target in one tick");
  m=new PetMotion();m.Cursor(0,-200,0,true);m.Cursor(200,0,0.016,true);
  for(int i=1;i<40;i++)m.Tick(i*0.016,false);
  Check(m.Angle==cardinalTarget,"gaze settles exactly on target instead of easing forever");
  m=new PetMotion();m.Cursor(200,0,0,true);m.Tick(1,false);double heldAngle=m.Angle;
  m.Tick(1,false);Check(Math.Abs(m.Angle-heldAngle)<1e-9,"a repeated timestamp does not advance the ease");
  // Sub-degree pointer noise must not retarget the eye, so no gaze frame is redrawn.
  m=new PetMotion();m.Cursor(0,-200,0,true);m.Tick(0,false);long steadyGaze=m.GazeVersion;int steadyFrame=m.GazeFrame;
  bool steady=true;
  for(int i=0;i<60;i++){
   double noise=(i%2==0?0.5:-0.5)*Math.PI/180;
   m.Cursor(Math.Sin(noise)*200,-Math.Cos(noise)*200,i*0.016,true);
   m.Tick(i*0.016,false);
   steady&=m.GazeFrame==steadyFrame&&m.GazeVersion==steadyGaze;
  }
  Check(steady,"sub-degree pointer noise never changes the rendered gaze frame");
  double turn=5*Math.PI/180;
  var exactTurn=new PetMotion{ReducedMotion=true};exactTurn.Cursor(Math.Sin(turn)*200,-Math.Cos(turn)*200,0,true);double turnTarget=exactTurn.Angle;
  m.Cursor(Math.Sin(turn)*200,-Math.Cos(turn)*200,2,true);
  for(int i=1;i<40;i++)m.Tick(2+i*0.016,false);
  Check(m.Angle==turnTarget,"gaze still follows real movement past the deadband");
  m=new PetMotion();m.Tick(0,false);long steadyPose=m.PoseVersion;
  m.Tick(0.016,false);Check(m.PoseVersion==steadyPose,"pose version stays stable while nothing changes");
  m.Play("jump",1);m.Tick(1,false);Check(m.PoseVersion==steadyPose+1&&m.LastPose=="jump","pose version reports the action change");
  var randomMotion=new PetMotion(new Random(123));double deadline=randomMotion.NextRandomAt;
  Check(deadline>=45&&deadline<=100,"random first deadline is bounded");
  Check(!randomMotion.TryRandom(deadline-1,true),"no random action before deadline");
  Check(randomMotion.TryRandom(deadline,true)&&randomMotion.Action!=null,"random action fires when eligible");string previous=randomMotion.Action;
  Check(randomMotion.LastActivity==0,"random action does not postpone automatic sleep");
  Check(!randomMotion.TryRandom(deadline+1,true)&&randomMotion.Action==previous,"random never interrupts active action");
  randomMotion.Tick(deadline+6,false);deadline=randomMotion.NextRandomAt;
  Check(randomMotion.TryRandom(deadline,true)&&randomMotion.Action!=previous,"consecutive random choices differ");
  foreach(string reason in new[]{"blocked","reduced","dragging","sleeping","working"}){
   var r=new PetMotion(new Random(1));if(reason=="reduced")r.ReducedMotion=true;if(reason=="dragging")r.Dragging=true;if(reason=="sleeping")r.Play("sleep",0);if(reason=="working")r.Status="working";
   Check(!r.TryRandom(200,reason!="blocked"),"random paused: "+reason);
   Check(r.NextRandomAt>=215,"interaction adds random grace: "+reason);
  }
  var calm=new PetMotion(new Random(2));calm.TryRandom(calm.NextRandomAt,true);calm.Tick(300,true);Check(calm.Sleeping,"automatic action still permits inactivity sleep");
  var gaze=new PetMotion();gaze.Cursor(0,-100,0,false);Check(gaze.GazeSettled,"initial gaze is settled");gaze.Cursor(100,0,1,true);Check(!gaze.GazeSettled,"retarget wakes gaze rendering");for(int i=0;i<80;i++)gaze.Tick(1+i*.02,false);Check(gaze.GazeSettled,"settled gaze can sleep rendering driver");
  Console.WriteLine("TOTAL MOTION: "+count+" passed");return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}}
}
