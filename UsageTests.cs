using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using QuotaPet;
class UsageTests {
 static int count;
 static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS: "+name);}
 static AccountQuota Sample(double five,double seven,DateTimeOffset reset){return new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=five,ResetsAt=reset},SevenDay=new QuotaWindow{UsedPercent=seven,ResetsAt=reset.AddDays(6)}};}
 static async Task WaitFor(Func<bool> ready){for(int i=0;i<500&&!ready();i++)await Task.Delay(10);Check(ready(),"async boundary notice completed");}
 static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("TOTAL USAGE: "+count+" passed");return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}}
 static async Task Run(){
  var now=DateTimeOffset.UtcNow;var tracker=new UsageSessionTracker();
  Check(tracker.Observe(1,"A",null,now).Count==0,"unknown initial sample never starts or ends");
  Check(tracker.Observe(1,"A",0,now).Count==0,"initial idle is silent");
  var begin=tracker.Observe(1,"A",1,now.AddSeconds(5));Check(begin.Count==1&&begin[0].Started&&!begin[0].InitialActive,"idle to active starts once");
  var session=begin[0];session.Baseline=Sample(20,30,now.AddHours(2));
  Check(tracker.Observe(1,"A",3,now.AddSeconds(10)).Count==0,"concurrency changes do not split session");
  var end=tracker.Observe(1,"A",0,now.AddSeconds(15));Check(end.Count==1&&!end[0].Started&&Object.ReferenceEquals(session,end[0]),"last active to zero ends same account session");
  var summary=UsageSessionTracker.Summary(session,Sample(21.25,30.5,now.AddHours(2)));
  Check(summary.Contains("5h +1.25%\n7d +0.5%")&&summary.Contains("本次约用"),"end reports percentage-point differences not money");
  Check(summary.Split('\n').Length==3&&!summary.Contains(" · ")&&summary.Contains("1.25%")&&summary.Contains("0.5%"),"session changes have full percent symbols on separate lines");
  Check(tracker.Observe(1,"A",0,now.AddSeconds(20)).Count==0,"repeated idle does not duplicate end");
  Check(UsageSessionTracker.Summary(session,Sample(20,30,now.AddHours(2))).Contains("未观察到"),"zero difference is not claimed as zero billed consumption");
  Check(UsageSessionTracker.Summary(session,Sample(19,29,now.AddHours(2))).Contains("回退"),"negative differences cannot become negative usage");
  var shiftedBack=UsageSessionTracker.Summary(session,Sample(1,1,now.AddHours(7)));
  Check(shiftedBack.Contains("回退")&&!shiftedBack.Contains("约用")&&!shiftedBack.Contains("重置"),"different future reset plus lower usage is unknown rollback not confirmed reset");
  var rolling=UsageSessionTracker.Summary(session,Sample(21.25,30.5,now.AddHours(2).AddSeconds(10)));
  Check(rolling=="额度净增（估算）\n5h +1.25%\n7d +0.5%","future reset timestamp drift reports observed net increase not reset");
  var rolledUnchanged=UsageSessionTracker.Summary(session,Sample(20,30,now.AddHours(3)));
  Check(rolledUnchanged.Contains("未观察到增加")&&!rolledUnchanged.Contains("重置"),"moving timestamps with unchanged utilization do not fabricate consumption");
  var earlierFuture=UsageSessionTracker.Summary(session,Sample(21,31,now.AddHours(1)));
  Check(earlierFuture.Contains("净增")&&earlierFuture.Contains("+1%"),"backward timestamp movement still in future is not a reset");
  var noCycle=Sample(22,31,now.AddHours(2));noCycle.FiveHour.ResetsAt=null;Check(UsageSessionTracker.Summary(session,noCycle).Contains("周期未知"),"missing cycle is explicitly unknown");
  var old=Sample(22,31,now.AddHours(2));old.FiveHour.UpdatedAt=now.AddMinutes(-2);Check(UsageSessionTracker.Summary(session,old).Contains("旧采样"),"old server snapshot rejected");
  Check(UsageSessionTracker.Summary(session,null).Contains("采样不足"),"failed endpoint yields unknown");
  var invalid=Sample(22,31,now.AddHours(2));invalid.Stale=true;Check(UsageSessionTracker.Summary(session,invalid).Contains("采样不足"),"stale quota cannot be used as endpoint");
  invalid.Stale=false;invalid.Error="upstream error";Check(UsageSessionTracker.Summary(session,invalid).Contains("采样不足"),"business error quota cannot be treated as successful sample");
  var expired=Sample(20,30,now.AddSeconds(10));var expiredSession=new UsageSession{Began=now,Ended=now.AddSeconds(15),Baseline=expired};Check(UsageSessionTracker.Summary(expiredSession,Sample(21,31,now.AddSeconds(10))).Contains("跨周期"),"elapsed boundary cannot certify same quota cycle");
  var crossed=UsageSessionTracker.Summary(expiredSession,Sample(25,35,now.AddHours(5)));
  Check(crossed.Contains("5h 跨周期")&&!crossed.Contains("5h +5%")&&crossed.Contains("7d +5%"),"elapsed window remains unknown even when utilization rises while other window stays valid");
  var bothExpiredSample=Sample(20,30,now.AddSeconds(10));bothExpiredSample.SevenDay.ResetsAt=now.AddSeconds(12);
  var bothExpiredSession=new UsageSession{Began=now,Ended=now.AddSeconds(15),Baseline=bothExpiredSample};
  var bothExpired=UsageSessionTracker.Summary(bothExpiredSession,Sample(25,35,now.AddHours(5)));
  Check(bothExpired=="本次用量未知\n5h 跨周期\n7d 跨周期","both crossed windows use explicit unknown header instead of approx reset");
  var oneWindow=Sample(21,31,now.AddHours(2));oneWindow.FiveHour.ResetsAt=now.AddSeconds(5);
  var mixed=UsageSessionTracker.Summary(session,oneWindow);
  Check(mixed=="本次用量\n5h 跨周期\n7d +1%","one invalid cycle preserves valid other window without misleading approx header");
  var overlap=new UsageSessionTracker();overlap.Observe(3,"Overlap",0,now);overlap.Observe(3,"Overlap",1,now.AddSeconds(5));var pendingEnd=overlap.Observe(3,"Overlap",0,now.AddSeconds(10))[0];overlap.Observe(3,"Overlap",1,now.AddSeconds(15));Check(pendingEnd.Interrupted,"new occupancy invalidates still-pending previous end probe");
  var initial=new UsageSessionTracker();var started=initial.Observe(9,"B",2,now);Check(started.Count==1&&started[0].InitialActive,"already active at startup is explicitly marked");var initialEnd=initial.Observe(9,"B",0,now.AddSeconds(5));Check(UsageSessionTracker.Summary(initialEnd[0],null).Contains("启动时"),"startup active cannot fabricate a baseline");
  begin=tracker.Observe(1,"A",1,now.AddSeconds(25));tracker.Observe(1,"A",null,now.AddSeconds(30));Check(tracker.Observe(1,"A",null,now.AddSeconds(35)).Count==0,"missing samples do not report false finish");end=tracker.Observe(1,"A",0,now.AddSeconds(40));Check(end.Count==1&&UsageSessionTracker.Summary(end[0],null).Contains("中断"),"unknown interval invalidates complete estimate");
  tracker.Observe(2,"C",0,now);begin=tracker.Observe(2,"C",1,now.AddSeconds(30));Check(begin[0].Interrupted,"long idle observation gap marks uncertain start");
  var multi=new UsageSessionTracker();multi.Observe(1,"A",0,now);multi.Observe(2,"B",0,now);Check(multi.Observe(1,"A",1,now.AddSeconds(5)).Count==1&&multi.Observe(2,"B",1,now.AddSeconds(5)).Count==1,"multiple accounts track independently");multi.Clear();Check(multi.Observe(1,"New site",0,now.AddSeconds(10)).Count==0,"clear/config switch discards old sessions");
  Check(new PetConfig().UsageNotifications,"old configurations inherit enabled usage bubbles");
  Check(UsageSessionTracker.Current(Sample(20.25,130.5,now.AddHours(2)),now).Contains("5h 20.25%\n7d 130.5%"),"current quota shows used percentages and preserves over-100 values");
  Check(UsageSessionTracker.Current(null,now).Contains("5h 未知\n7d 未知"),"failed current sample is unknown not zero");
  var currentOld=Sample(20,30,now.AddHours(2));currentOld.SevenDay.UpdatedAt=now.AddMinutes(-2);Check(UsageSessionTracker.Current(currentOld,now).Contains("7d 未知"),"current quota rejects stale upstream timestamps");
  var unusedReset=Sample(0,11,now.AddMinutes(-1));unusedReset.FiveHour.UpdatedAt=now;
  Check(UsageSessionTracker.Current(unusedReset,now)=="当前已用\n5h 0%\n7d 11%","valid zero utilization survives an elapsed previous reset timestamp");
  unusedReset.FiveHour.ResetsAt=now;
  Check(UsageSessionTracker.Current(unusedReset,now).Contains("5h 0%"),"zero at the exact reset boundary is still a known unused quota");
  unusedReset.FiveHour.ResetsAt=null;
  Check(UsageSessionTracker.Current(unusedReset,now).Contains("5h 0%"),"unused quota does not need a new window timestamp");
  unusedReset.SevenDay.UsedPercent=0;unusedReset.SevenDay.ResetsAt=now.AddDays(-1);
  Check(UsageSessionTracker.Current(unusedReset,now).Contains("7d 0%"),"the same unused-after-reset rule applies independently to the weekly window");
  unusedReset.FiveHour.UpdatedAt=now.AddMinutes(-2);
  Check(UsageSessionTracker.Current(unusedReset,now).Contains("5h 未知"),"an old zero sample is not promoted to a full balance");
  unusedReset.FiveHour.UpdatedAt=now;unusedReset.Stale=true;
  Check(UsageSessionTracker.Current(unusedReset,now).Contains("5h 未知"),"a stale account remains unknown even with zero utilization");
  unusedReset.Stale=false;unusedReset.Error="query failed";
  Check(UsageSessionTracker.Current(unusedReset,now).Contains("5h 未知"),"a failed query remains unknown even with zero utilization");
  Check(UsageSessionTracker.Current(Sample(5,11,now.AddMinutes(-1)),now).Contains("5h 未知"),"positive usage in an elapsed window is not reused as current quota");
  var resetSession=new UsageSession{Began=now.AddMinutes(-2),Ended=now,Baseline=Sample(99,11,now.AddMinutes(-1))};
  Check(UsageSessionTracker.Summary(resetSession,Sample(0,11,now.AddHours(5))).Contains("5h 跨周期"),"displaying a reset balance does not fabricate same-session consumption");
  var partial=Sample(20,30,now.AddHours(2));partial.FiveHour=null;Check(UsageSessionTracker.Current(partial,now).Contains("5h 未知\n7d 30%"),"missing current window does not hide valid other window");
  string dir=Path.Combine(Path.GetTempPath(),"QuotaUsage-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=dir;
  Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,"settings.json"),"{\"BaseUrl\":\"https://example.invalid\",\"AccountIds\":[7]}");Check(Store.Load().UsageNotifications,"deserializing old config without feature flag preserves enabled default");
  var tcp=new TcpListener(IPAddress.Loopback,0);tcp.Start();int port=((IPEndPoint)tcp.LocalEndpoint).Port;tcp.Stop();string root="http://127.0.0.1:"+port;
  using(var listener=new HttpListener()){
   listener.Prefixes.Add(root+"/");listener.Start();int concurrency=0,usageCalls=0;bool failed=false,safe=true,holdBoundary=false;double used=20;string reset="2099-01-01T00:00:00Z",weekReset="2099-01-07T00:00:00Z";var boundaryEntered=new TaskCompletionSource<bool>();var boundaryRelease=new TaskCompletionSource<bool>();
   var server=Task.Run(async()=>{try{while(listener.IsListening){var c=await listener.GetContextAsync();safe=safe&&c.Request.HttpMethod=="GET"&&c.Request.Headers["x-api-key"]=="usage-test-key";string body;
    if(c.Request.Url.AbsolutePath.EndsWith("/accounts")){if(failed)c.Response.StatusCode=503;body="{\"items\":[{\"id\":7,\"current_concurrency\":"+concurrency+",\"concurrency\":10}],\"total\":1}";}
    else {System.Threading.Interlocked.Increment(ref usageCalls);if(holdBoundary){boundaryEntered.TrySetResult(true);await boundaryRelease.Task;}body="{\"five_hour\":{\"utilization\":"+used.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"resets_at\":\""+reset+"\"},\"seven_day\":{\"utilization\":30,\"resets_at\":\""+weekReset+"\"}}";}
    byte[] data=Encoding.UTF8.GetBytes(body);await c.Response.OutputStream.WriteAsync(data,0,data.Length);c.Response.Close();
   }}catch(HttpListenerException){}catch(ObjectDisposedException){}});
   try{using(var ctl=new PetController()){
    ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{7},AccountNames=new[]{"测试账号"}},"usage-test-key");
    var notices=new List<UsageNotice>();ctl.UsageNoticeRaised+=(s,e)=>{lock(notices)notices.Add(e);};
    await ctl.RefreshActivityAsync();Check(notices.Count==0&&usageCalls==0,"idle activity needs no usage endpoint requests");
    concurrency=1;await ctl.RefreshActivityAsync();await WaitFor(()=>usageCalls>=1);await Task.Delay(50);await WaitFor(()=>notices.Count==1);Check(notices[0].Started&&notices[0].Name=="测试账号"&&notices[0].CurrentQuota.Contains("5h 20%\n7d 30%")&&String.IsNullOrEmpty(notices[0].Detail),"start notice includes account current quota after boundary sampling");
    Check(notices[0].CurrentSample!=null&&notices[0].CurrentSample.FiveHour.UsedPercent==20&&notices[0].CurrentSample.FiveHour.ResetsAt.HasValue&&notices[0].SampleBoundary!=default(DateTimeOffset),"start carries the boundary sample and reset time for remaining tiles");
    await ctl.RefreshActivityAsync();Check(notices.Count==1&&usageCalls==1,"stable active sample neither repeats notice nor probes usage");
    reset="2099-01-01T00:00:09Z";weekReset="2099-01-07T00:00:09Z";used=22.5;concurrency=0;await ctl.RefreshActivityAsync();await WaitFor(()=>notices.Count>=2);Check(!notices[1].Started&&notices[1].Name=="测试账号"&&notices[1].CurrentQuota.Contains("5h 22.5%\n7d 30%")&&notices[1].Detail.Contains("2.5")&&usageCalls==2,"end notice includes account current quota and separate session consumption");
    Check(notices[1].CurrentSample!=null&&notices[1].CurrentSample.FiveHour.UsedPercent==22.5&&notices[1].SampleBoundary>=notices[0].SampleBoundary,"finish carries its own endpoint sample separately from session delta");
    Check(notices[1].Detail.Contains("额度净增")&&!notices[1].Detail.Contains("重置")&&notices[1].Detail.Contains("+2.5%"),"HTTP boundary snapshots with moving resets show net delta instead of reset label");
    ctl.Config.Muted=true;concurrency=1;await ctl.RefreshActivityAsync();await Task.Delay(80);Check(notices.Count==2,"mute suppresses usage bubbles");
    ctl.Config.Muted=false;failed=true;await ctl.RefreshActivityAsync();Check(notices.Count==2,"failed activity is not treated as idle");failed=false;concurrency=0;await ctl.RefreshActivityAsync();await WaitFor(()=>notices.Count>=3);Check(notices[2].Detail.Contains("中断"),"controller reports interrupted estimate after failure");
    var stale=notices[0];ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{7},UsageNotifications=false},"usage-test-key");Check(!ctl.IsCurrentNotice(stale),"configuration switch invalidates queued old notifications");int before=usageCalls;concurrency=1;await ctl.RefreshActivityAsync();await Task.Delay(60);Check(notices.Count==3&&usageCalls==before,"disabled feature does not probe usage or emit");Check(!Store.Load().UsageNotifications,"notification preference persists");
    Check(safe,"all boundary and activity calls are GET with invented key");
    concurrency=1;used=35;int initialCount=notices.Count;ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{7},AccountNames=new[]{"启动已用"}},"usage-test-key");await ctl.RefreshActivityAsync();await WaitFor(()=>notices.Count==initialCount+1);
    Check(notices[initialCount].AlreadyActive&&notices[initialCount].Title=="正在使用"&&notices[initialCount].CurrentQuota.Contains("5h 35%"),"initially-active account also gets sampled current quota without fabricated start");
    concurrency=0;used=36;await ctl.RefreshActivityAsync();await WaitFor(()=>notices.Count==initialCount+2);Check(notices[initialCount+1].CurrentQuota.Contains("5h 36%")&&notices[initialCount+1].Detail.Contains("启动时"),"initially-active finish shows current quota even when consumption unknown");
    concurrency=0;ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{7},AccountNames=new[]{"重置未使用"}},"usage-test-key");await ctl.RefreshActivityAsync();
    int beforeUnusedReset=notices.Count;reset=DateTimeOffset.UtcNow.AddMinutes(-1).ToString("o");used=0;concurrency=1;
    await ctl.RefreshActivityAsync();await WaitFor(()=>notices.Count==beforeUnusedReset+1);
    Check(notices[beforeUnusedReset].CurrentSample.FiveHour.UsedPercent==0&&notices[beforeUnusedReset].CurrentQuota.Contains("5h 0%\n7d 30%"),"HTTP boundary sampling keeps a reset unused quota known for the reminder");
    concurrency=0;await ctl.RefreshActivityAsync();await WaitFor(()=>notices.Count==beforeUnusedReset+2);
    Check(notices[beforeUnusedReset+1].CurrentQuota.Contains("5h 0%")&&notices[beforeUnusedReset+1].Detail.Contains("跨周期"),"finish retains unused current quota while treating cross-cycle consumption separately");
    reset="2099-01-01T00:00:09Z";
    concurrency=0;ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{7},AccountNames=new[]{"后台检测"}},"usage-test-key");await ctl.RefreshActivityAsync();
    var saturated=(System.Threading.SemaphoreSlim)typeof(PetController).GetField("usageProbeGate",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(ctl);for(int i=0;i<4;i++)saturated.Wait();int busyCalls=usageCalls;int busyNotices=notices.Count;
    concurrency=1;await ctl.RefreshActivityAsync();concurrency=0;await ctl.RefreshActivityAsync();Check(usageCalls==busyCalls&&notices.Count==busyNotices+2&&notices[notices.Count-1].Detail.Contains("采样不足"),"saturated boundary gate skips requests and reports unknown without backlog");saturated.Release(4);
    using(var canceled=new System.Threading.CancellationTokenSource()){canceled.Cancel();bool rejected=false;try{await new Sub2Client(root,"usage-test-key").ListAsync(canceled.Token);}catch(OperationCanceledException){rejected=true;}Check(rejected,"canceled activity list stops before requesting pagination");}
    int noticeBefore=notices.Count;ctl.Start();Check(ctl.ActivityMonitorRunning,"background activity monitor enabled without any UI panel");
    concurrency=1;await WaitFor(()=>notices.Count>noticeBefore);Check(notices[notices.Count-1].Started,"background timer detects start with no panel");
    // Configure while a boundary request is in flight: its result must never emit to the new site/config.
    concurrency=0;await ctl.RefreshActivityAsync();await WaitFor(()=>notices.Count>noticeBefore+1);
    holdBoundary=true;concurrency=1;await ctl.RefreshActivityAsync();await boundaryEntered.Task;
    int beforeSwitch=notices.Count;ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{7},UsageNotifications=false},"usage-test-key");boundaryRelease.TrySetResult(true);await Task.Delay(150);Check(notices.Count==beforeSwitch,"old in-flight boundary completion cannot emit after config switch");
    Check(!ctl.ActivityMonitorRunning,"disabled notifications relinquish background activity ownership");
    Check(safe,"background monitoring and boundary probes stay GET-only");
   }}finally{listener.Stop();}await server;
  }
  Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(dir))Directory.Delete(dir,true);
 }
}
