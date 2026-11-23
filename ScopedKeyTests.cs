using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using QuotaPet;

class ScopedKeyTests {
 static int count;
 static void Assert(bool value,string label){if(!value)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);count++;}
 sealed class Mock:IDisposable {
  readonly HttpListener listener=new HttpListener();readonly Task worker;
  public readonly string Root;public int Lists,Usages,Redirects,Unexpected;public bool Safe=true,FailHealthy;
  public Mock(){
   var pick=new TcpListener(IPAddress.Loopback,0);pick.Start();int port=((IPEndPoint)pick.LocalEndpoint).Port;pick.Stop();Root="http://127.0.0.1:"+port;
   listener.Prefixes.Add(Root+"/");listener.Start();worker=Task.Run(async()=>{
    try{while(listener.IsListening){var c=await listener.GetContextAsync();string path=c.Request.Url.AbsolutePath;Safe=Safe&&c.Request.HttpMethod=="GET"&&c.Request.Headers["x-api-key"]=="adm_sc_mock_only";string body="";
     if(path=="/api/v1/admin/accounts"){Lists++;body="{\"items\":[{\"id\":2,\"name\":\"denied\",\"current_concurrency\":1},{\"id\":4,\"name\":\"missing route\"},{\"id\":13,\"name\":\"snapshot\",\"five_hour\":{\"utilization\":24},\"seven_day\":{\"utilization\":6}}],\"total\":3}";}
     else if(path=="/must-not-follow"){Redirects++;body="{}";}
     else if(path.StartsWith("/api/v1/admin/accounts/")&&path.EndsWith("/usage")){
      Usages++;int id=Int32.Parse(path.Split('/')[5]);
      if(id==2||id==12||id==13)c.Response.StatusCode=403;
      else if(id==4)c.Response.StatusCode=404;
      else if(id==6)c.Response.StatusCode=401;
      else if(id==7)c.Response.StatusCode=429;
      else if(id==8||(id==3&&FailHealthy))c.Response.StatusCode=503;
      else if(id==9){c.Response.StatusCode=302;c.Response.RedirectLocation=Root+"/must-not-follow";}
      else if(id==5)body="{\"five_hour\":null,\"seven_day\":null}";
      else if(id==10)body="{\"five_hour\":{\"utilization\":40},\"needs_reauth\":true,\"error\":\"private-upstream-message\"}";
      else if(id==11)body="{\"five_hour\":{\"utilization\":40},\"updated_at\":\"2000-01-01T00:00:00Z\"}";
      else body="{\"five_hour\":{\"utilization\":0,\"resets_at\":\"2030-01-01T00:00:00Z\"},\"seven_day\":{\"utilization\":68}}";
     }else{Unexpected++;c.Response.StatusCode=500;}
     c.Response.ContentType="application/json";var bytes=Encoding.UTF8.GetBytes(body);await c.Response.OutputStream.WriteAsync(bytes,0,bytes.Length);c.Response.Close();
    }}catch(HttpListenerException){if(listener.IsListening)throw;}catch(ObjectDisposedException){if(listener.IsListening)throw;}
   });
  }
  public void Dispose(){listener.Stop();listener.Close();worker.GetAwaiter().GetResult();}
 }
 static async Task Fails(Sub2Client client,int id,int? status,string label){try{await client.UsageAsync(id,"test");throw new Exception("expected failure: "+label);}catch(ApiFailure e){Assert(e.StatusCode==status&&!e.Message.Contains("adm_sc_mock_only"),label);}}
 static async Task Run(){
  using(var mock=new Mock()){
   var client=new Sub2Client(mock.Root," adm_sc_mock_only ");
   var good=await client.UsageAsync(1,"manual ID");
   Assert(good.RestrictedScope&&good.QuotaAvailable&&good.Error==null,"scoped key actually queries an authorized usage endpoint");
   Assert(good.FiveHour.UsedPercent==0&&good.SevenDay.UsedPercent==68&&good.FiveHour.ResetsAt.HasValue,"real zero, weekly percent and reset time survive scoped parsing");
   Assert(mock.Lists==0,"manual ID works without requiring account-list permission");
   var denied=await client.UsageAsync(2,"denied");
   Assert(!denied.QuotaAvailable&&denied.FiveHour.UsedPercent==null&&denied.SevenDay.UsedPercent==null,"403 with readable account never fabricates zero quota");
   Assert(denied.Error==null&&denied.CapabilityHint.Contains("403")&&denied.CurrentConcurrency==1,"403 fallback keeps account information and precise permission hint");
   good=await client.UsageAsync(3,"healthy after denied");Assert(good.QuotaAvailable,"one account's 403 does not disable usage lookup for other accounts");
   var absent=await client.UsageAsync(4,"missing route");Assert(!absent.QuotaAvailable&&absent.CapabilityHint.Contains("404"),"404 reports endpoint or scope uncertainty, not a proven permission denial");
   Assert(mock.Lists==1,"fallback list is reused within the same refresh client");
   var empty=await client.UsageAsync(5,"no windows");Assert(!empty.QuotaAvailable&&empty.Error!=null,"HTTP 200 without quota is reported as missing data");
   await Fails(client,6,401,"401 is an authentication error, not a successful fallback");
   await Fails(client,7,429,"429 remains a rate-limit error");
   await Fails(client,8,503,"503 remains a service error");
   await Fails(client,9,null,"redirect is blocked");
   Assert(mock.Redirects==0&&mock.Lists==1,"authentication, rate limits, service failures and redirects never trigger fallback or forward key");
   var upstream=await client.UsageAsync(10,"upstream failure");Assert(upstream.Error!=null&&!upstream.Error.Contains("private-upstream-message"),"scoped usage preserves sanitized upstream error handling");
   var stale=await client.UsageAsync(11,"stale");Assert(stale.Stale,"scoped usage retains stale-sample detection");
   var hidden=await client.UsageAsync(12,"hidden");Assert(hidden.Error!=null&&hidden.FiveHour!=null&&hidden.SevenDay!=null&&!hidden.QuotaAvailable,"unreadable account keeps safe non-null unknown windows");
   var snapshot=await client.UsageAsync(13,"snapshot");Assert(snapshot.QuotaAvailable&&snapshot.FiveHour.UsedPercent==24&&snapshot.SevenDay.UsedPercent==6&&snapshot.CapabilityHint.Contains("快照"),"explicit quotas in authorized list are retained as a snapshot");
   var nextRound=new Sub2Client(mock.Root,"adm_sc_mock_only");await nextRound.UsageAsync(2,"denied");Assert(mock.Lists==2,"a new refresh retries permissions and refreshes fallback data");
   string state=Path.Combine(Path.GetTempPath(),"QuotaPetScoped-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=state;
   try{using(var controller=new PetController()){
    controller.SaveConfig(new PetConfig{BaseUrl=mock.Root,AccountIds=new[]{3,2},AccountNames=new[]{"healthy","denied"}},"adm_sc_mock_only");
    await controller.RefreshAsync(true);Assert(controller.Snapshot.Accounts.Count==2&&controller.Snapshot.Accounts[0].QuotaAvailable&&!controller.Snapshot.Accounts[1].QuotaAvailable,"controller integrates authorized quotas and readable accounts independently");
    mock.FailHealthy=true;await controller.RefreshAsync(true);Assert(controller.Snapshot.Accounts[0].Error!=null&&controller.Snapshot.Accounts[0].SevenDay.UsedPercent==68,"later service failure marks last-known quota instead of replacing it with zero");
   }}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(state))Directory.Delete(state,true);}
   Assert(mock.Safe&&mock.Unexpected==0,"all probes use GET, the correct header and only usage/account-list routes");
  }
 }
 static void Main(){try{var run=Run();if(!run.Wait(TimeSpan.FromSeconds(40)))throw new Exception("Test deadline exceeded");run.GetAwaiter().GetResult();Console.WriteLine("TOTAL: "+count+" passed");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
}
