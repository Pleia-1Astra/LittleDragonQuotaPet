using System;
using System.Collections.Generic;
using System.Globalization;
namespace QuotaPet {
 public sealed class UsageNotice:EventArgs {
  public int AccountId; public string Name; public bool Started,AlreadyActive; public string Detail; public string CurrentQuota; public int Revision;
  // Boundary sample is retained for quota/reset tooltips; CurrentQuota remains
  // the original used-percent text for existing consumers and diagnostics.
  public AccountQuota CurrentSample; public DateTimeOffset SampleBoundary;
  public string Title {get{return Started?(AlreadyActive?"正在使用":"开始使用"):"使用完毕";}}
 }
 // Only server concurrency defines occupancy. An unknown sample is never idle.
 // Sessions are process-local, account-level and not billing/request attribution.
 public sealed class UsageSession {
  public int Id; public string Name; public bool Started,InitialActive,Interrupted;
  public DateTimeOffset Began,Ended; public AccountQuota Baseline;
 }
 public sealed class UsageSessionTracker {
  sealed class State {public bool Active,Uncertain;public DateTimeOffset Last;public UsageSession Session,LastEnded;}
  readonly Dictionary<int,State> _states=new Dictionary<int,State>();
  public void Clear(){_states.Clear();}
  public List<UsageSession> Observe(int id,string name,int? concurrency,DateTimeOffset now) {
   if(concurrency.HasValue&&concurrency.Value<0)concurrency=null;
   var events=new List<UsageSession>();State state;
   if(!_states.TryGetValue(id,out state)){
    if(!concurrency.HasValue)return events;
    state=new State{Active=false,Last=now};_states.Add(id,state);
    if(concurrency.Value>0){state.Active=true;state.Session=new UsageSession{Id=id,Name=name,Started=true,InitialActive=true,Began=now};events.Add(state.Session);}
    return events;
   }
   if(!concurrency.HasValue){state.Uncertain=true;if(state.Active)state.Session.Interrupted=true;return events;}
   bool interrupted=state.Uncertain||now-state.Last>TimeSpan.FromSeconds(20)||now<state.Last;
   if(state.Active&&interrupted)state.Session.Interrupted=true;
   state.Last=now;state.Uncertain=false;
   if(concurrency.Value>0&&!state.Active){if(state.LastEnded!=null)state.LastEnded.Interrupted=true;state.Active=true;state.Session=new UsageSession{Id=id,Name=name,Started=true,Interrupted=interrupted,Began=now};events.Add(state.Session);}
   else if(concurrency.Value==0&&state.Active){state.Active=false;state.Session.Started=false;state.Session.Ended=now;events.Add(state.Session);state.LastEnded=state.Session;state.Session=null;}
   return events;
  }
  public static string Current(AccountQuota sample,DateTimeOffset boundary) {
   if(sample==null||sample.Stale||sample.SamplingWarning||!String.IsNullOrEmpty(sample.Error))return "当前已用\n5h 未知\n7d 未知";
   return "当前已用\n5h "+CurrentWindow(sample.FiveHour,boundary)+"\n7d "+CurrentWindow(sample.SevenDay,boundary);
  }
  static string CurrentWindow(QuotaWindow window,DateTimeOffset boundary) {
   if(window==null||!window.UsedPercent.HasValue||Double.IsNaN(window.UsedPercent.Value)||Double.IsInfinity(window.UsedPercent.Value)||window.UsedPercent.Value<0||(window.UpdatedAt.HasValue&&window.UpdatedAt.Value<boundary-TimeSpan.FromSeconds(20)))return "未知";
   // After a reset the service may report utilization=0 while retaining the
   // previous resets_at until the next request starts a new window. A valid
   // zero sample means unused (100% remaining), not an unknown quota. Positive
   // utilization from an elapsed window still cannot describe the current one.
   if(window.UsedPercent.Value>0&&window.ResetsAt.HasValue&&window.ResetsAt.Value<=boundary)return "未知";
   return window.UsedPercent.Value.ToString("0.##",CultureInfo.CurrentCulture)+"%";
  }
  sealed class DeltaResult {public string Text;public bool Known,Net;}
  static DeltaResult Unknown(string reason){return new DeltaResult{Text=reason};}
  static DeltaResult Delta(QuotaWindow before,QuotaWindow after,DateTimeOffset began,DateTimeOffset ended) {
   if(before==null||after==null||!before.UsedPercent.HasValue||!after.UsedPercent.HasValue)return Unknown("采样不足");
   double a=before.UsedPercent.Value,b=after.UsedPercent.Value;
   if(Double.IsNaN(a)||Double.IsInfinity(a)||a<0||Double.IsNaN(b)||Double.IsInfinity(b)||b<0)return Unknown("采样异常");
   if((before.UpdatedAt.HasValue&&before.UpdatedAt.Value<began-TimeSpan.FromSeconds(20))||(after.UpdatedAt.HasValue&&after.UpdatedAt.Value<ended-TimeSpan.FromSeconds(20)))return Unknown("旧采样");
   if(!before.ResetsAt.HasValue||!after.ResetsAt.HasValue)return Unknown("周期未知");
   // A different resets_at alone is NOT evidence of a reset: some services
   // return rolling/sliding estimates. Only an elapsed boundary prevents a
   // same-window comparison. Call it crossing a cycle, not a confirmed reset.
   if(before.ResetsAt.Value<=ended||after.ResetsAt.Value<=ended)return Unknown("跨周期");
   double delta=b-a;
   if(Double.IsNaN(delta)||Double.IsInfinity(delta))return Unknown("采样异常");
   if(delta<0)return Unknown("用量回退");
   return new DeltaResult{Known=true,Net=before.ResetsAt.Value!=after.ResetsAt.Value,Text=delta==0?"未观察到增加":"+"+delta.ToString("0.##",CultureInfo.CurrentCulture)+"%"};
  }
  public static string Summary(UsageSession session,AccountQuota end) {
   if(session.InitialActive)return "本次用量未知\n启动时已在使用";
   if(session.Interrupted)return "本次用量未知\n采样中断";
   if(session.Baseline==null||end==null||session.Baseline.Stale||end.Stale||session.Baseline.SamplingWarning||end.SamplingWarning||!String.IsNullOrEmpty(session.Baseline.Error)||!String.IsNullOrEmpty(end.Error))return "本次用量未知\n采样不足";
   var five=Delta(session.Baseline.FiveHour,end.FiveHour,session.Began,session.Ended);
   var seven=Delta(session.Baseline.SevenDay,end.SevenDay,session.Began,session.Ended);
   if(five.Known&&seven.Known&&five.Text=="未观察到增加"&&seven.Text==five.Text)return "本次用量\n未观察到增加";
   string title=!five.Known&&!seven.Known?"本次用量未知":five.Net||seven.Net?"额度净增（估算）":five.Known&&seven.Known?"本次约用":"本次用量";
   return title+"\n5h "+(five.Text=="未观察到增加"?"未增":five.Text)+"\n7d "+(seven.Text=="未观察到增加"?"未增":seven.Text);
  }
 }
}
