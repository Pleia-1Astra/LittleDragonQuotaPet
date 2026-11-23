using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using QuotaPet;

class Tests {
 static int count;
 sealed class StartupMemory:IStartupStore {public string Value;public bool Fail,Ignore;public int Writes,Deletes;public string Read(){if(Fail)throw new UnauthorizedAccessException();return Value;}public void Write(string value){if(Fail)throw new UnauthorizedAccessException();Writes++;if(!Ignore)Value=value;}public void Delete(){if(Fail)throw new UnauthorizedAccessException();Deletes++;if(!Ignore)Value=null;}}
 static void StartupTests(){
  string folder=Path.Combine(Path.GetTempPath(),"QuotaPet Startup 空格-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  try{
   string path=Path.Combine(folder,"LittleDragonQuotaPet.exe");File.WriteAllBytes(path,new byte[]{0});var store=new StartupMemory();var manager=new StartupManager(store,path);
   Assert(manager.Read()==null&&store.Writes==0,"startup defaults off without implicit registration");
   Assert(manager.Command=="\""+path+"\" --startup","startup command quotes Unicode and spaces and contains no credentials");
   manager.SetEnabled(true);Assert(store.Value==manager.Command&&manager.Matches(manager.Read()),"startup enable writes current executable");
   manager.SetEnabled(true);Assert(store.Value==manager.Command,"repeated startup enable has one fixed entry");
   store.Value="\"C:\\old\\LittleDragonQuotaPet.exe\"";Assert(!manager.Matches(manager.Read()),"moved executable startup path detected");manager.SetEnabled(true);Assert(manager.Matches(manager.Read()),"startup path updates explicitly");
   manager.SetEnabled(false);Assert(manager.Read()==null,"disable removes only app startup entry");manager.SetEnabled(false);Assert(manager.Read()==null,"disable absent startup entry is idempotent");
   store.Fail=true;Throws(()=>manager.Read(),"startup read permission failure surfaced");Throws(()=>manager.SetEnabled(true),"startup write permission failure surfaced");store.Fail=false;store.Ignore=true;Throws(()=>manager.SetEnabled(true),"startup readback detects ignored write");store.Ignore=false;
   File.Delete(path);Throws(()=>manager.SetEnabled(true),"missing executable cannot enable startup");manager.SetEnabled(false);Assert(manager.Read()==null,"disable remains possible after executable removed");
   Throws(()=>new StartupManager(store,"relative.exe"),"startup rejects relative path");Throws(()=>new StartupManager(store,path+"\" --demo"),"startup rejects injected arguments");Throws(()=>new StartupManager(store,path+".cmd"),"startup rejects non executable target");
  }finally{Directory.Delete(folder,true);}
 }
 static void PositionTests(){
  string temp=Path.Combine(Path.GetTempPath(),"QuotaPetPosition-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temp;
  try{
   Assert(Store.LoadPosition()==null,"missing position falls back without writing");
   var p=new PetPosition{Version=1,Screen="DISPLAY-副屏",X=.37,Y=.61};Assert(Store.SavePosition(p),"position saves independently without account/key");
   var loaded=Store.LoadPosition();Assert(loaded!=null&&loaded.X==p.X&&loaded.Y==p.Y&&loaded.Screen==p.Screen,"saved monitor and normalized anchor survive reload");
   Assert(!File.Exists(Path.Combine(temp,"settings.json"))&&!File.Exists(Path.Combine(temp,"credential.bin")),"position persistence never creates or decrypts account settings/key");
   p.X=Double.NaN;Assert(!Store.SavePosition(p),"nonfinite position rejected before serialization");p.X=1.2;Assert(!Store.SavePosition(p),"out of range position rejected");p.X=.4;p.Version=9;Assert(!Store.SavePosition(p),"unknown position format version rejected");
   File.WriteAllText(Path.Combine(temp,"position.json"),"{corrupt");Assert(Store.LoadPosition()==null&&String.IsNullOrEmpty(Store.LoadError),"corrupt position does not block credentials or application startup");
   File.WriteAllText(Path.Combine(temp,"position.json"),new String('x',5000));Assert(Store.LoadPosition()==null,"oversized position file rejected");
   File.Delete(Path.Combine(temp,"position.json"));Directory.CreateDirectory(Path.Combine(temp,"position.json"));p.Version=1;Assert(!Store.SavePosition(p),"position disk failure is reported without crashing");
  }finally{Store.TestDirectory=null;if(Directory.Exists(temp))Directory.Delete(temp,true);}
 }
 static void Assert(bool value,string label){if(!value)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);count++;}
 static void Throws(Action a,string label){try{a();}catch(ApiFailure){Assert(true,label);return;}throw new Exception("FAIL: "+label);}
 static void Main(){try{var run=Run();if(!run.Wait(TimeSpan.FromSeconds(40)))throw new Exception("Test deadline exceeded");run.GetAwaiter().GetResult();Console.WriteLine("TOTAL: "+count+" passed");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
 static async Task Run(){
  StartupTests();PositionTests();
  Assert(Sub2Client.NormalizeBase("http://localhost:123/")=="http://localhost:123/api/v1","API base");
  Assert(Sub2Client.NormalizeBase("https://example.com/api/v1")=="https://example.com/api/v1","explicit API base");
  Throws(()=>Sub2Client.NormalizeBase("file:///tmp"),"reject file URL");Throws(()=>Sub2Client.NormalizeBase("http://user:pass@example.com"),"reject userinfo");Throws(()=>Sub2Client.NormalizeBase("http://example.com/?token=secret"),"reject query");Throws(()=>Sub2Client.NormalizeBase("http://example.com/admin/accounts"),"reject UI path");
  var obj=Sub2Client.Unwrap("{\"code\":0,\"data\":{\"five_hour\":{\"utilization\":82.5,\"resets_at\":\"2030-01-01T12:00:00Z\"},\"seven_day\":{\"utilization\":103}}}");
  var a=Sub2Client.ParseUsage(12,"test",obj);Assert(a.FiveHour.UsedPercent==82.5,"percent is not multiplied by 100");Assert(a.SevenDay.UsedPercent==103,"percent over 100 preserved");Assert(a.FiveHour.ResetsAt.Value.Offset==TimeSpan.Zero,"RFC3339 reset timestamp");
  Assert(Sub2Client.IsScopedAdminKey("adm_sc_test")&&!Sub2Client.IsScopedAdminKey("legacy-admin-key"),"scoped admin key detection");
  var scoped=Sub2Client.ParseRestrictedAccount(12,"scoped",Sub2Client.Unwrap("{\"code\":0,\"data\":{\"id\":12,\"name\":\"scoped\",\"current_concurrency\":1,\"concurrency\":5}}"));
  Assert(scoped.RestrictedScope&&!scoped.QuotaAvailable&&scoped.Error==null&&scoped.CurrentConcurrency==1,"restricted key keeps readable account data without fabricating quota");
  var unusedAfterReset=Sub2Client.ParseUsage(7,"GPT No limit",Sub2Client.Unwrap("{\"five_hour\":{\"utilization\":0,\"resets_at\":\"2000-01-01T00:00:00Z\"},\"seven_day\":{\"utilization\":11}}"));
  Assert(unusedAfterReset.FiveHour.UsedPercent==0&&unusedAfterReset.SevenDay.UsedPercent==11&&unusedAfterReset.Error==null,"zero after reset is an explicit valid value, not missing quota");
  var missing=Sub2Client.ParseUsage(1,"missing",Sub2Client.Unwrap("{\"code\":0,\"data\":{\"five_hour\":null}}"));Assert(!missing.FiveHour.UsedPercent.HasValue&&!String.IsNullOrEmpty(missing.Error),"missing data not zero");
  var error=Sub2Client.ParseUsage(1,"error",Sub2Client.Unwrap("{\"code\":0,\"data\":{\"five_hour\":{\"utilization\":42},\"error\":\"sensitive upstream detail\"}}"));Assert(error.Error!=null&&!error.Error.Contains("sensitive"),"HTTP200 upstream error surfaced without raw sensitive text");
  Throws(()=>Sub2Client.Unwrap("{\"code\":0}"),"missing data object rejected");
  Throws(()=>Sub2Client.Unwrap("<html>login</html>"),"HTML rejected");Throws(()=>Sub2Client.Unwrap("{\"code\":1,\"message\":\"secret\"}"),"business error rejected");
  var negative=Sub2Client.ParseWindow(new Dictionary<string,object>{{"utilization",-1}});Assert(!negative.UsedPercent.HasValue,"negative percent unknown");
  var old=Sub2Client.ParseUsage(1,"old",Sub2Client.Unwrap("{\"five_hour\":{\"utilization\":42},\"updated_at\":\"2000-01-01T00:00:00Z\"}"));Assert(old.Stale&&old.Error==null,"stale sampling is a warning not a transport error");
  var clear=Encoding.UTF8.GetBytes("test-only-key");var locked=ProtectedData.Protect(clear,null,DataProtectionScope.CurrentUser);Assert(Encoding.UTF8.GetString(ProtectedData.Unprotect(locked,null,DataProtectionScope.CurrentUser))=="test-only-key","Windows DPAPI roundtrip");
  using(var demo=new PetController(true)){await demo.RefreshAsync(true);Assert(demo.IsDemo&&demo.Snapshot.Accounts.Count==4,"demo mode is isolated from persisted real configuration");int notifications=0;demo.AlertRaised+=(s,e)=>{throw new Exception("test subscriber failure");};demo.AlertRaised+=(s,e)=>notifications++;var check=typeof(PetController).GetMethod("Check",BindingFlags.Instance|BindingFlags.NonPublic);var account=new AccountQuota{Id=1,Name="A"};var window=new QuotaWindow{UsedPercent=96,ResetsAt=DateTimeOffset.UtcNow.AddHours(1)};check.Invoke(demo,new object[]{account,"5h",window});check.Invoke(demo,new object[]{account,"5h",window});Assert(notifications==1,"same threshold/cycle deduplicated and bad alert subscriber isolated");window.UsedPercent=82;check.Invoke(demo,new object[]{account,"5h",window});Assert(notifications==1,"lower crossed thresholds not replayed");window.UsedPercent=100;check.Invoke(demo,new object[]{account,"5h",window});Assert(notifications==2,"next threshold alerts");window.ResetsAt=window.ResetsAt.Value.AddHours(5);check.Invoke(demo,new object[]{account,"5h",window});Assert(notifications==3,"new reset cycle alerts again");demo.Changed+=(s,e)=>{throw new Exception("test Changed failure");};typeof(PetController).GetMethod("Notify",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(demo,null);Assert(true,"Changed subscriber failure isolated");demo.Config.Muted=true;window.ResetsAt=window.ResetsAt.Value.AddHours(5);check.Invoke(demo,new object[]{account,"5h",window});Assert(notifications==3,"mute suppresses notification");}
  Throws(()=>Sub2Client.Unwrap("{\"code\":\"0\",\"data\":{}}"),"string success code rejected");
  string temp=Path.Combine(Path.GetTempPath(),"QuotaPetTests-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temp;try{var cfg=new PetConfig{BaseUrl="http://localhost:123",AccountIds=new[]{1,2},AccountNames=new[]{"A","B"}};Store.Save(cfg,"local-test-key");Assert(Store.Key()=="local-test-key","credential bundle roundtrip");Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(temp,"credential.bin"))).Contains("local-test-key"),"saved credential not plaintext");var changed=new PetConfig{BaseUrl="http://localhost:456",AccountIds=new[]{1,2}};File.WriteAllText(Path.Combine(temp,"settings.json"),new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(changed));Throws(()=>Store.Key(),"credential bound to site, failed partial save cannot send to old site");Store.Save(cfg,"local-test-key");File.WriteAllBytes(Path.Combine(temp,"credential.bin"),new byte[]{1,2,3});Throws(()=>Store.Key(),"corrupt credential distinct from absent key");Store.ClearKey();Assert(Store.Key()=="","explicit clear removes credential");}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(temp))Directory.Delete(temp,true);}
  var pick=new TcpListener(IPAddress.Loopback,0);pick.Start();int port=((IPEndPoint)pick.LocalEndpoint).Port;pick.Stop();string root="http://127.0.0.1:"+port;using(var listener=new HttpListener()){
   listener.Prefixes.Add(root+"/");listener.Start();
   var firstStarted=new TaskCompletionSource<bool>();var finishFirst=new TaskCompletionSource<bool>();
   var server=Task.Run(async ()=>{for(int i=0;i<8;i++){var c=await listener.GetContextAsync();Assert(c.Request.Headers["x-api-key"]=="test-only-key","mock receives x-api-key #"+i);Assert(c.Request.HttpMethod=="GET","read-only method #"+i);string body="";string path=c.Request.Url.AbsolutePath;
    if(path.EndsWith("/accounts")){body="{\"code\":0,\"data\":{\"items\":[{\"id\":12,\"name\":\"A\"},{\"id\":13,\"name\":\"B\"}]}}";}
    else if(path.EndsWith("/12/usage")){body="{\"code\":0,\"data\":{\"five_hour\":{\"utilization\":88},\"seven_day\":{\"utilization\":15}}}";}
    else if(path.EndsWith("/13/usage")){c.Response.StatusCode=401;}
    else if(path.EndsWith("/14/usage")){c.Response.StatusCode=302;c.Response.RedirectLocation=root+"/must-not-follow";}
    else if(path.EndsWith("/15/usage")){body="{\"code\":0,\"data\":{\"five_hour\":null,\"error\":\"failed\"}}";}
    else if(path.EndsWith("/16/usage")){firstStarted.TrySetResult(true);await finishFirst.Task;body="{\"code\":0,\"data\":{\"five_hour\":{\"utilization\":99}}}";}
    else if(path.EndsWith("/17/usage")||path.EndsWith("/18/usage")){body="{\"code\":0,\"data\":{\"five_hour\":{\"utilization\":7},\"seven_day\":{\"utilization\":9}}}";}
    c.Response.ContentType="application/json";var bytes=Encoding.UTF8.GetBytes(body);await c.Response.OutputStream.WriteAsync(bytes,0,bytes.Length);c.Response.Close();}});
   var client=new Sub2Client(root,"test-only-key");var list=await client.ListAsync();Assert(list.Count==2&&list[1].Id==13,"mock account selection contract");var quota=await client.UsageAsync(12,"A");Assert(quota.FiveHour.UsedPercent==88&&quota.SevenDay.UsedPercent==15,"mock 5h/7d parse");try{await client.UsageAsync(13,"B");throw new Exception("expected 401");}catch(ApiFailure e){Assert(e.Message.Contains("401")&&!e.Message.Contains("test-only-key"),"401 sanitized");}try{await client.UsageAsync(14,"redirect");throw new Exception("expected redirect");}catch(ApiFailure){Assert(true,"redirect not followed / key not forwarded");}var failed=await client.UsageAsync(15,"error");Assert(failed.Error!=null,"mock HTTP200 usage error");
   string state=Path.Combine(Path.GetTempPath(),"QuotaPetRace-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=state;try{using(var ctl=new PetController()){
    ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{16,19},AccountNames=new[]{"old A","old B"}},"test-only-key");var pending=ctl.RefreshAsync(true);await firstStarted.Task;Assert(ctl.IsRefreshing,"active refresh exposed independently of snapshot");ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{17,18},AccountNames=new[]{"new A","new B"}},"test-only-key");Assert(ctl.Snapshot.Busy&&ctl.IsRefreshing,"save during refresh keeps pending busy state visible");finishFirst.TrySetResult(true);await pending;Assert(!ctl.IsRefreshing&&!ctl.Snapshot.Busy,"old request completion releases busy state");Assert(ctl.Snapshot.Accounts.Count==0,"in-flight old account data cannot overwrite new configuration");await ctl.RefreshAsync(true);Assert(ctl.Snapshot.Accounts.Count==2&&ctl.Snapshot.Accounts[0].Id==17&&ctl.Snapshot.Accounts[1].Id==18,"configuration switch fetches new accounts");
   }}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(state))Directory.Delete(state,true);}await server;listener.Stop();
  }
  await MultiAccountTests();
 }
 static async Task MultiAccountTests(){
  var legacy=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<PetConfig>("{\"AccountIds\":[7]}");Assert(legacy.PanelAutoCloseSeconds==15,"old configuration defaults auto close to 15 seconds");
  Assert(Sub2Client.NonNegativeInt(new Dictionary<string,object>{{"current_concurrency",-1}},"current_concurrency")==null,"negative concurrency stays unknown");Assert(Sub2Client.NonNegativeInt(new Dictionary<string,object>{{"current_concurrency",1.5}},"current_concurrency")==null,"fractional concurrency stays unknown");
  var single=new PetConfig{AccountIds=new[]{7}};PetConfig.NormalizeAccounts(single);Assert(single.AccountNames[0]=="账号 7"&&single.AccountEnabled[0],"single account accepted with generated name and enabled default");
  var many=new PetConfig{AccountIds=new[]{1,2,3,4},AccountNames=new[]{" A "},AccountEnabled=new[]{false}};PetConfig.NormalizeAccounts(many);Assert(many.AccountNames.Length==4&&many.AccountNames[0]=="A"&&many.AccountNames[3]=="账号 4","multi-account names normalized");Assert(!many.AccountEnabled[0]&&many.AccountEnabled[3],"short enabled array defaults missing entries to on");Assert(PetConfig.ResolveAccounts(many).Count==3,"disabled accounts excluded");
  Throws(()=>PetConfig.NormalizeAccounts(new PetConfig()),"zero accounts rejected");Throws(()=>PetConfig.NormalizeAccounts(new PetConfig{AccountIds=new[]{1,1}}),"duplicate IDs rejected");Throws(()=>PetConfig.NormalizeAccounts(new PetConfig{AccountIds=new[]{1,0}}),"nonpositive ID rejected");
  var big=new int[120];for(int i=0;i<big.Length;i++)big[i]=i+1;var bigCfg=new PetConfig{AccountIds=big};PetConfig.NormalizeAccounts(bigCfg);Assert(PetConfig.ResolveAccounts(bigCfg).Count==120,"no hard-coded two-account or 32-account limit");
  var pick=new TcpListener(IPAddress.Loopback,0);pick.Start();int port=((IPEndPoint)pick.LocalEndpoint).Port;pick.Stop();string root="http://127.0.0.1:"+port;
  string state=Path.Combine(Path.GetTempPath(),"QuotaPetMulti-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=state;
  using(var listener=new HttpListener()){
   listener.Prefixes.Add(root+"/");listener.Start();bool failFirst=false;string mode="normal";var paths=new List<string>();bool safeHeaders=true;int listRequests=0;
   var server=Task.Run(async()=>{try{while(listener.IsListening){var c=await listener.GetContextAsync();string path=c.Request.Url.AbsolutePath;lock(paths){paths.Add(path);safeHeaders=safeHeaders&&c.Request.Headers["x-api-key"]=="multi-fake-key"&&c.Request.HttpMethod=="GET";}
    string body="";
    if(path.EndsWith("/accounts")){
     System.Threading.Interlocked.Increment(ref listRequests);int page=Int32.Parse(c.Request.QueryString["page"]);var rows=new List<Dictionary<string,object>>();int first=(page-1)*100+1;int last=Math.Min(105,page*100);
     if(mode=="repeat"){first=1;last=100;}if(mode=="empty"&&page>1){first=1;last=0;}
     for(int id=first;id<=last;id++){var row=new Dictionary<string,object>{{"id",id},{"name","候选 "+id},{"concurrency",10}};if(mode!="missing")row["current_concurrency"]=id==31?1:0;rows.Add(row);}if(mode=="activity-fail")c.Response.StatusCode=503;
     var data=new Dictionary<string,object>{{"items",rows}};if(mode!="short")data["total"]=105;
     body=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new Dictionary<string,object>{{"code",0},{"data",data}});
    }else if(failFirst&&path.EndsWith("/31/usage")){c.Response.StatusCode=401;}
    else body="{\"code\":0,\"data\":{\"five_hour\":{\"utilization\":37},\"seven_day\":{\"utilization\":16}}}";
    c.Response.ContentType="application/json";var bytes=Encoding.UTF8.GetBytes(body);await c.Response.OutputStream.WriteAsync(bytes,0,bytes.Length);c.Response.Close();
   }}catch(HttpListenerException){}catch(ObjectDisposedException){}});
   try{
    var client=new Sub2Client(root,"multi-fake-key");var list=await client.ListAsync();Assert(list.Count==105&&list[104].Id==105&&listRequests==2,"candidate pagination reads beyond first 100 with total");
    mode="short";list=await client.ListAsync();Assert(list.Count==105,"short page terminates listing without total");mode="repeat";int before=listRequests;try{await client.ListAsync();throw new Exception("repeat page accepted");}catch(ApiFailure){Assert(listRequests-before==2,"repeated page rejected without long loop");}
    mode="empty";try{await client.ListAsync();throw new Exception("incomplete page accepted");}catch(ApiFailure){Assert(true,"premature empty page explicitly rejected");}mode="normal";
    using(var ctl=new PetController()){
     ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{31,32,33,34},AccountNames=new[]{"一","二","三","四"},AccountEnabled=new[]{true,true,true,false}},"multi-fake-key");
     await ctl.RefreshAsync(true);Assert(ctl.Snapshot.Accounts.Count==3&&ctl.Snapshot.Accounts[2].Id==33,"refresh covers all three enabled accounts");Assert(!paths.Exists(p=>p.EndsWith("/34/usage")),"disabled account never requested");
     await ctl.RefreshActivityAsync();Assert(ctl.Snapshot.Accounts[0].CurrentConcurrency==1&&ctl.Snapshot.Accounts[0].Concurrency==10&&ctl.Snapshot.Accounts[0].ActivityUpdatedAt.HasValue,"activity loads real concurrency by ID");Assert(ctl.Snapshot.Accounts[1].CurrentConcurrency==0,"zero concurrency retained as known idle");Assert(ctl.Snapshot.Accounts[0].FiveHour.UsedPercent==37,"activity leaves quota intact");
     mode="missing";await ctl.RefreshActivityAsync();Assert(!ctl.Snapshot.Accounts[0].CurrentConcurrency.HasValue,"missing activity does not reuse last active badge");mode="normal";await ctl.RefreshActivityAsync();mode="activity-fail";await ctl.RefreshActivityAsync();Assert(!ctl.Snapshot.Accounts[0].CurrentConcurrency.HasValue&&!ctl.Snapshot.Accounts[0].ActivityUpdatedAt.HasValue,"activity HTTP failure clears active state");mode="normal";
     ctl.Config.PanelAutoCloseSeconds=30;Store.Save(ctl.Config,null);Assert(Store.Load().PanelAutoCloseSeconds==30,"auto close preference persists");
     failFirst=true;await ctl.RefreshAsync(true);Assert(ctl.Snapshot.Accounts[0].Error!=null&&ctl.Snapshot.Accounts[0].FiveHour.UsedPercent==37,"failed account preserves last known quota");Assert(ctl.Snapshot.Accounts[2].Id==33&&ctl.Snapshot.Accounts[2].Error==null,"earlier failure does not block later accounts");Assert((int)typeof(PetController).GetField("failures",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(ctl)==0,"one failed account does not slow successful accounts");
     ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{31},AccountEnabled=new[]{false}},"multi-fake-key");int requests;lock(paths)requests=paths.Count;await ctl.RefreshAsync(true);Assert(!ctl.Snapshot.IsDemo&&ctl.Snapshot.Accounts.Count==0&&paths.Count==requests,"all disabled produces non-demo empty snapshot without requests");
     ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{32}},"multi-fake-key");await ctl.RefreshAsync(true);Assert(ctl.Snapshot.Accounts.Count==1&&ctl.Snapshot.Accounts[0].Id==32,"single enabled account refreshes");ctl.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=new[]{31}},"multi-fake-key");await ctl.RefreshAsync(true);Assert((int)typeof(PetController).GetField("failures",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(ctl)==1,"all failed accounts still back off");
     var loaded=Store.Load();Assert(loaded.AccountIds.Length==1&&loaded.AccountEnabled[0],"normalized multi-account config reloads");
    }
    Assert(safeHeaders,"all multi-account mock requests use GET and expected fake key");
   }finally{listener.Stop();Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(state))Directory.Delete(state,true);}await server;
  }
 }
}
