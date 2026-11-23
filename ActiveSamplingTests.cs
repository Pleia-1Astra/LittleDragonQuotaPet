using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using QuotaPet;
class ActiveSamplingTests {
 static int count;static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);count++;}
 sealed class Mock:IDisposable {
  public string Root;public int Active,Passive,Unexpected;public bool Safe=true,Recovered;public readonly Dictionary<int,int> PerAccount=new Dictionary<int,int>();readonly HttpListener listener=new HttpListener();readonly Task worker;
  public Mock(){var pick=new TcpListener(IPAddress.Loopback,0);pick.Start();int port=((IPEndPoint)pick.LocalEndpoint).Port;pick.Stop();Root="http://127.0.0.1:"+port;listener.Prefixes.Add(Root+"/");listener.Start();worker=Task.Run(async()=>{
   try{while(listener.IsListening){var c=await listener.GetContextAsync();var pieces=c.Request.Url.AbsolutePath.Split('/');int id=pieces.Length==7?Int32.Parse(pieces[5]):0;bool active=c.Request.QueryString["source"]=="active"&&c.Request.QueryString["force"]=="true";
    Safe&=c.Request.HttpMethod=="GET"&&!String.IsNullOrEmpty(c.Request.Headers["x-api-key"]);if(!c.Request.Url.AbsolutePath.EndsWith("/usage")||id<1){Unexpected++;c.Response.StatusCode=404;}
    if(active){Active++;if(!PerAccount.ContainsKey(id))PerAccount[id]=0;PerAccount[id]++;await Task.Delay(30);}else Passive++;
    string updated=DateTimeOffset.UtcNow.ToString("o"),extra="";int five=active?9:35;
    if(id==2&&active&&!Recovered)c.Response.StatusCode=429;
    if(id==3&&active)c.Response.StatusCode=401;
    if(id==4&&active)extra=",\"error\":\"private-detail\"";
    if(id==5)updated=DateTimeOffset.UtcNow.AddHours(-1).ToString("o");
    string body="{\"source\":\""+(active?"active":"passive")+"\",\"updated_at\":\""+updated+"\",\"five_hour\":{\"utilization\":"+five+"},\"seven_day\":{\"utilization\":50}"+extra+"}";
    var bytes=Encoding.UTF8.GetBytes(body);c.Response.ContentType="application/json";await c.Response.OutputStream.WriteAsync(bytes,0,bytes.Length);c.Response.Close();
   }}catch(HttpListenerException){if(listener.IsListening)throw;}catch(ObjectDisposedException){if(listener.IsListening)throw;}
  });}
  public void Dispose(){listener.Stop();listener.Close();worker.GetAwaiter().GetResult();}
 }
 static async Task Run(){
  Check(new PetConfig().ActiveQuotaSampling,"active upstream sampling is enabled by default");
  var old=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<PetConfig>("{\"AccountIds\":[1]}");Check(old.ActiveQuotaSampling,"older saved settings automatically enable active sampling");
  using(var mock=new Mock()){
   var clock=DateTimeOffset.UtcNow;var sampler=new ActiveQuotaSampler{Clock=()=>clock};var client=new Sub2Client(mock.Root,"test-key");
   var parallel=await Task.WhenAll(sampler.QueryAsync(client,1,"A"),sampler.QueryAsync(client,1,"B"));
   Check(mock.Active==1&&mock.Passive==0,"simultaneous refresh and boundary probes share one active upstream request");
   Check(parallel[0].FiveHour.UsedPercent==9&&parallel[1].FiveHour.UsedPercent==9&&!parallel[0].SamplingWarning,"active response supplies the actual fresh utilization");
   Check(parallel[0].Name=="A"&&parallel[1].Name=="B"&&!Object.ReferenceEquals(parallel[0],parallel[1])&&!Object.ReferenceEquals(parallel[0].FiveHour,parallel[1].FiveHour),"single-flight results are copied to avoid cross-consumer account mutation");
   var cached=await sampler.QueryAsync(client,1,"A");Check(mock.Active==1&&mock.Passive==1&&cached.FiveHour.UsedPercent==35,"within the sixty-second gap only a passive read is allowed");
   clock=clock.AddSeconds(61);await sampler.QueryAsync(client,1,"A");Check(mock.Active==2,"next scheduled interval actively refreshes upstream again");
   var limited=await sampler.QueryAsync(client,2,"limited");Check(limited.SamplingWarning&&limited.FiveHour.UsedPercent==35&&limited.CapabilityHint.Contains("主动采样"),"rate-limited active sampling falls back to server cache with a diagnostic warning");
   int prior=mock.Active;await sampler.QueryAsync(client,2,"limited");Check(mock.Active==prior,"manual retries cannot bypass per-account cooldown");
   clock=clock.AddSeconds(61);await sampler.QueryAsync(client,2,"limited");Check(mock.PerAccount[2]==2,"failed upstream sampling is retried after the first backoff");
   clock=clock.AddSeconds(61);prior=mock.Active;await sampler.QueryAsync(client,2,"limited");Check(mock.Active==prior,"consecutive failure increases the retry gap rather than hammering upstream");
   clock=clock.AddSeconds(61);mock.Recovered=true;var recovered=await sampler.QueryAsync(client,2,"limited");Check(!recovered.SamplingWarning&&recovered.FiveHour.UsedPercent==9,"successful later sampling clears failure hints");
   int passive=mock.Passive;try{await sampler.QueryAsync(client,3,"auth");throw new Exception("expected 401");}catch(ApiFailure ex){Check(ex.StatusCode==401&&mock.Passive==passive,"authentication failure is not hidden by an automatic fallback request");}
   var failed=await sampler.QueryAsync(client,4,"upstream error");Check(failed.Error==null&&failed.SamplingWarning&&failed.FiveHour.UsedPercent==35&&!failed.CapabilityHint.Contains("private-detail"),"HTTP-200 upstream errors fall back without leaking upstream details");
   var stale=await sampler.QueryAsync(client,5,"stale");Check(stale.Stale&&stale.SamplingWarning,"force refresh that still returns an old timestamp is never relabeled as fresh");
   prior=mock.Active;await sampler.QueryAsync(new Sub2Client(mock.Root,"different-key"),1,"changed credential");Check(mock.Active==prior+1,"sampling scope separates credentials rather than reusing another account's authorization");
   Check(mock.Safe&&mock.Unexpected==0,"all requests are read-only account usage GETs, never model chat, reset, or account modifications");
   string temp=Path.Combine(Path.GetTempPath(),"ActiveSampling-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temp;
   try{using(var ctl=new PetController()){
    ctl.SaveConfig(new PetConfig{BaseUrl=mock.Root,AccountIds=new[]{1},ActiveQuotaSampling=false},"test-key");prior=mock.Active;await ctl.RefreshAsync(true);Check(mock.Active==prior&&ctl.Snapshot.Accounts[0].FiveHour.UsedPercent==35,"turning active sampling off uses the passive path");
    ctl.SaveConfig(new PetConfig{BaseUrl=mock.Root,AccountIds=new[]{1},ActiveQuotaSampling=true},"test-key");await ctl.RefreshAsync(true);Check(mock.Active==prior+1&&ctl.Snapshot.Accounts[0].FiveHour.UsedPercent==9,"manual controller refresh uses the active source when enabled");
   }}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(temp))Directory.Delete(temp,true);}
  }
 }
 static void Main(){try{var task=Run();if(!task.Wait(TimeSpan.FromSeconds(40)))throw new Exception("test deadline exceeded");task.GetAwaiter().GetResult();Console.WriteLine("TOTAL ACTIVE SAMPLING: "+count+" passed");}catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}}
}
