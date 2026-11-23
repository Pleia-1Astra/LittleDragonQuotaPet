using System;
namespace QuotaPet {
 // Independent local motion state; no hooks, network, or credential access.
 public sealed class PetMotion {
  public bool FollowCursor=true;
  public bool ReducedMotion;
  public bool Dragging;
  public int DragDirection=1;
  public string Status="idle";
  // All original motion clips are 310 frames at 60fps; an action therefore advances by
  // wall-clock time, never by tick count.
  public const double ActionSeconds=310.0/60;
  // Pointer noise below this angle keeps the current gaze target. One gaze frame covers
  // 3 degrees, so this only filters sub-degree jitter that would otherwise re-ease the
  // eye (and re-decode a gaze frame) on every mouse event.
  public const double GazeDeadbandDegrees=0.75;
  // Once the eye is this close it snaps to the target, so the eased value cannot crawl
  // forever and the rendered gaze frame becomes stable.
  public const double GazeSettleDegrees=0.05;
  public double Angle { get; private set; }
  public bool HasGaze { get; private set; }
  public double LastActivity { get; private set; }
  public string Action { get; private set; }
  public double ActionStart { get; private set; }
  // Change counters let the renderer skip identical frames without diffing strings.
  public long PoseVersion { get; private set; }
  public long GazeVersion { get; private set; }
  public string LastPose { get { return _lastPose; } }
  double _until, _previousTick=-1, _now;
  double _target;
  bool _sleeping;
  string _lastPose;
  int _lastGazeFrame=-1;
  public bool Sleeping { get {return _sleeping;} }
  public bool GazeSettled {get{return HasGaze&&Math.Abs(Arc(Angle,_target))<=GazeSettleDegrees;}}
  readonly Random _random;
  double _nextRandom;
  int _lastRandom=-1;
  static readonly string[] GentleActions={"greeting","cheerful","shy","emotion-confused","emotion-starry","waiting"};
  public PetMotion():this(new Random()){}
  public PetMotion(Random random){_random=random;_nextRandom=45+_random.NextDouble()*55;}
  public double NextRandomAt {get{return _nextRandom;}}
  public bool TryRandom(double now,bool allowed){
   if(!allowed||ReducedMotion||Dragging||_sleeping||Action!=null||Status!="idle"){
    // Keep a calm grace period after interaction; never fire an overdue burst.
    _nextRandom=Math.Max(_nextRandom,now+15);return false;
   }
   if(now<_nextRandom)return false;
   int choice=_random.Next(_lastRandom<0?GentleActions.Length:GentleActions.Length-1);if(choice>=_lastRandom&&_lastRandom>=0)choice++;
   _lastRandom=choice;_nextRandom=now+45+_random.NextDouble()*55;
   // Autonomous motion must not keep the five-minute sleep deadline alive.
   double activity=LastActivity;bool played=Play(GentleActions[choice],now);LastActivity=activity;return played;
  }
  public static double Wrap(double value){return (value%360+360)%360;}
  public static double Arc(double from,double to){return Wrap(to-from+180)-180;}
  public double ActionProgress {
   get {
    if(Action==null)return 0;
    double duration=_until-ActionStart;
    if(duration<=0)return 1;
    return Math.Max(0,Math.Min(1,(_now-ActionStart)/duration));
   }
  }
  public static int FrameOf(double angle){return ((int)Math.Round(Wrap(angle)/3))%120;}
  public void Cursor(double x,double y,double now,bool moved){
   if(double.IsNaN(x)||double.IsNaN(y)||double.IsInfinity(x)||double.IsInfinity(y))return;
   if(moved){LastActivity=now;if(_sleeping)Play("wake",now);}
   // Coordinates are relative to the eyes in WPF device-independent pixels.
   if(x*x+y*y<=144)return;
   double target=Wrap(Math.Atan2(x,-y)*180/Math.PI);
   if(!HasGaze){_target=target;Angle=target;HasGaze=true;return;}
   if(Math.Abs(Arc(_target,target))<GazeDeadbandDegrees)return;
   _target=target;
  }
  public void Touch(double now){LastActivity=now;if(_sleeping)Play("wake",now);}
  public bool Play(string action,double now){
   switch(action){
    case "greeting":case "jump":case "cheerful":case "shy":case "wake":
    case "emotion-angry":case "emotion-confused":case "emotion-exasperated":case "emotion-frightened":case "emotion-serious":case "emotion-starry":case "fail":case "reviewing":case "waiting":case "working":case "look-demo":case "sleep-enter":case "throw-start":case "throw-loop":case "land-recover":
     break;
    case "sleep":_sleeping=true;Action=null;LastActivity=now;return true;
    default:return false;
   }
   _sleeping=false;Action=action;ActionStart=now;_until=now+ActionSeconds;LastActivity=now;return true;
  }
  public string Tick(double now,bool allowSleep){
   double dt=_previousTick<0?1.0/60:Math.Max(0,Math.Min(0.1,now-_previousTick));_previousTick=now;_now=now;
   if(HasGaze){
    double delta=Arc(Angle,_target);
    if(ReducedMotion||Math.Abs(delta)<=GazeSettleDegrees)Angle=_target;
    else Angle=Wrap(Angle+delta*(1-Math.Exp(-dt/0.065)));
   }
   if(Action!=null&&now>=_until){if(Action=="sleep-enter")_sleeping=true;Action=null;}
   if(Status=="working"&&_sleeping){_sleeping=false;LastActivity=now;}
   if(allowSleep&&!Dragging&&Status!="working"&&Action==null&&now-LastActivity>=300)_sleeping=true;
   string pose;
   if(Dragging)pose=DragDirection<0?"drag-left":"drag-right";
   else if(Action!=null)pose=Action;
   else if(_sleeping)pose="sleep";
   else if(Status=="working")pose="working";
   else if(FollowCursor&&HasGaze)pose="look";
   else pose=Status;
   if(pose!=_lastPose){_lastPose=pose;PoseVersion++;}
   int gazeFrame=FrameOf(Angle);
   if(gazeFrame!=_lastGazeFrame){_lastGazeFrame=gazeFrame;GazeVersion++;}
   return pose;
  }
  public int GazeFrame { get {return FrameOf(Angle);} }
 }
}
