using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuotaPet;

// 本地模拟站点（loopback HttpListener）验证 Token 统计契约；不访问外网、不写生产请求。
class TokenUsageTests {
 static int count;
 static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS: "+name);}
 static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("TOTAL TOKEN USAGE: "+count+" passed");return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}}
 static string Day(DateTime day){return day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
 static string DayRow(DateTime day,long total){
  long input=total/2;
  return "{\"date\":\""+Day(day)+"\",\"requests\":1,\"input_tokens\":"+input.ToString(CultureInfo.InvariantCulture)+",\"output_tokens\":"+(total-input).ToString(CultureInfo.InvariantCulture)+",\"cache_creation_tokens\":0,\"cache_read_tokens\":0,\"total_tokens\":"+total.ToString(CultureInfo.InvariantCulture)+"}";
 }
 static string HourRow(DateTime hour,long total){return "{\"date\":\""+hour.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture)+"\",\"total_tokens\":"+total.ToString(CultureInfo.InvariantCulture)+"}";}
 static string TrendJson(params string[] rows){return "{\"code\":0,\"message\":\"ok\",\"data\":{\"trend\":["+String.Join(",",rows)+"],\"granularity\":\"day\"}}";}
 // 解析层拿到的是 Sub2Client.Unwrap 后的 data 负载。
 static string Payload(params string[] rows){return "{\"trend\":["+String.Join(",",rows)+"],\"granularity\":\"day\"}";}
 static string Param(string query,string name){
  string value=query==null?"":query.TrimStart('?');
  foreach(string part in value.Split('&')){int at=part.IndexOf('=');if(at>0&&part.Substring(0,at)==name)return Uri.UnescapeDataString(part.Substring(at+1));}
  return null;
 }
 static Dictionary<string,object> Data(string json){return new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(json) as Dictionary<string,object>;}
 // 一个可控的假站点：记录每个请求，可按账号注入故障/非 JSON/缺 trend/挂起。
 sealed class FakeSite:IDisposable {
  readonly HttpListener listener=new HttpListener();
  readonly List<string> methods=new List<string>(),paths=new List<string>(),queries=new List<string>();
  public readonly string Root;
  public string Key="token-test-key";
  public volatile bool Safe=true;
  public volatile bool NotJson,NoTrend,Hang;
  public int? HangAccountId;
  public Func<int,string> Respond;
  public readonly HashSet<int> Fail=new HashSet<int>();
  public readonly ManualResetEventSlim Entered=new ManualResetEventSlim(false);
  public readonly ManualResetEventSlim Gate=new ManualResetEventSlim(false);
  public FakeSite(){
   var probe=new TcpListener(IPAddress.Loopback,0);probe.Start();int port=((IPEndPoint)probe.LocalEndpoint).Port;probe.Stop();
   Root="http://127.0.0.1:"+port.ToString(CultureInfo.InvariantCulture);
   listener.Prefixes.Add(Root+"/");listener.Start();
   Task.Run(async()=>{try{while(listener.IsListening){var ctx=await listener.GetContextAsync();var ignored=Task.Run(()=>Handle(ctx));}}catch(HttpListenerException){}catch(ObjectDisposedException){}catch(InvalidOperationException){}});
  }
  void Handle(HttpListenerContext ctx){
   lock(queries){methods.Add(ctx.Request.HttpMethod);paths.Add(ctx.Request.Url.AbsolutePath);queries.Add(ctx.Request.Url.Query);}
   if(ctx.Request.HttpMethod!="GET"||ctx.Request.Headers["x-api-key"]!=Key)Safe=false;
   int id=0;Int32.TryParse(Param(ctx.Request.Url.Query,"account_id"),out id);
   try{
    if(Hang||HangAccountId==id){Entered.Set();Gate.Wait(15000);}
    int status=200;string body;
    if(Fail.Contains(id)){status=503;body=null;}
    else if(NotJson)body="<html>not json</html>";
    else if(NoTrend)body="{\"code\":0,\"data\":{\"items\":[]}}";
    else body=Respond==null?null:Respond(id);
    byte[] data=Encoding.UTF8.GetBytes(body??"");
    ctx.Response.StatusCode=status;ctx.Response.ContentType="application/json";
    ctx.Response.OutputStream.Write(data,0,data.Length);ctx.Response.Close();
   }catch(ObjectDisposedException){}catch(HttpListenerException){}catch(IOException){}catch(AggregateException){}catch(WebException){}
  }
  public void Reset(){
   lock(queries){methods.Clear();paths.Clear();queries.Clear();}
   Safe=true;NotJson=false;NoTrend=false;Hang=false;HangAccountId=null;Entered.Reset();Gate.Reset();Fail.Clear();Respond=null;
  }
  public int Count{get{lock(queries)return queries.Count;}}
  public List<string> Queries{get{lock(queries)return new List<string>(queries);}}
  public List<string> Methods{get{lock(queries)return new List<string>(methods);}}
  public List<string> Paths{get{lock(queries)return new List<string>(paths);}}
  public void Dispose(){try{listener.Stop();listener.Close();}catch{}}
 }
 static async Task Run(){
  PureRangeTests();
  PureParserTests();
  PureAggregatorTests();
  string dir=Path.Combine(Path.GetTempPath(),"QuotaToken-"+Guid.NewGuid().ToString("N"));
  Store.TestDirectory=dir;Directory.CreateDirectory(dir);
  try{
   using(var site=new FakeSite()){
    var today=new DateTime(2026,11,5);
    Func<DateTimeOffset> clock=()=>new DateTimeOffset(2026,11,5,12,0,0,TimeSpan.Zero);
    // 1) 正常刷新：只查启用账号、GET-only、参数与 UTC 窗口正确、汇总=柱图之和、今日=今日桶。
    site.Reset();
    site.Respond=id=>TrendJson(RowRange(today,id==7?100:200,7));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7,8,9},AccountNames=new[]{"甲","乙","已停用"},AccountEnabled=new[]{true,true,false}},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     var tokens=ctl.Tokens;
     Check(site.Safe,"each token request is GET with the configured admin key only");
     Check(site.Count==2,"only the two enabled accounts are queried");
     foreach(var path in site.Paths)Check(path=="/api/v1/admin/dashboard/trend","token statistics only use the documented dashboard trend endpoint");
     var ids=new List<int>();foreach(var query in site.Queries){int id;Int32.TryParse(Param(query,"account_id"),out id);ids.Add(id);}
     Check(ids.Contains(7)&&ids.Contains(8)&&!ids.Contains(9),"disabled account id is never requested");
     string first=site.Queries[0];
     Check(Param(first,"granularity")=="day"&&Param(first,"start_date")=="2026-10-30"&&Param(first,"end_date")=="2026-11-05","7d window is today-6..today in UTC calendar days");
     Check(Param(first,"timezone")=="UTC","query asks the server for UTC day boundaries (valid Go location, not a Windows zone name)");
     Check(tokens.IsAvailable&&tokens.IsComplete&&!tokens.IsPartial&&!tokens.IsDemo,"complete refresh is marked available and complete");
     Check(tokens.Range=="7d"&&tokens.Granularity=="day"&&tokens.Timezone=="UTC","snapshot echoes range, bucket granularity and UTC basis");
     Check(tokens.RangeStart==new DateTime(2026,10,30)&&tokens.RangeEnd==new DateTime(2026,11,5),"snapshot exposes the exact queried window");
     Check(tokens.Points.Count==7,"7d returns seven daily buckets");
     long sum=0;foreach(var point in tokens.Points)sum+=point.Tokens;
     Check(tokens.TotalTokens.HasValue&&tokens.TotalTokens.Value==2100&&sum==2100,"total equals the sum of the drawn buckets");
     Check(tokens.TodayTokens.HasValue&&tokens.TodayTokens.Value==300,"today tokens come from the same series");
     Check(tokens.AccountsQueried==2&&tokens.AccountsSucceeded==2&&tokens.AccountsFailed==0,"account counters cover enabled accounts only");
     Check(tokens.CoverageStart==new DateTime(2026,10,30)&&tokens.CoverageEnd==new DateTime(2026,11,5),"coverage reports the bucket span");
     Check(!String.IsNullOrEmpty(tokens.Source)&&tokens.Source.Contains("/admin/dashboard/trend"),"snapshot records the API source");
     Check(tokens.UpdatedAt.HasValue&&String.IsNullOrEmpty(tokens.Error),"successful complete refresh carries no error text");
    }
    // 2) 非 JSON / 缺 trend：明确不可用且数字为 null，不当作 0。
    site.Reset();site.NotJson=true;
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     Check(!ctl.Tokens.IsAvailable&&ctl.Tokens.TotalTokens==null&&ctl.Tokens.TodayTokens==null&&ctl.Tokens.Points.Count==0,"non JSON response yields unavailable with null numbers");
     Check(ctl.Tokens.Error!=null&&ctl.Tokens.Error.Contains("JSON"),"non JSON response explains the failure");
    }
    site.Reset();site.NoTrend=true;
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     Check(!ctl.Tokens.IsAvailable&&ctl.Tokens.Error.Contains("trend"),"missing trend array is reported as unsupported instead of zero usage");
    }
    // 3) 部分账号失败：可用但明确标注部分，合计只含成功账号。
    site.Reset();site.Fail.Add(8);site.Respond=id=>TrendJson(RowRange(today,100,7));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7,8},AccountNames=new[]{"甲","乙"}},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     var tokens=ctl.Tokens;
     Check(tokens.IsAvailable&&tokens.IsPartial&&!tokens.IsComplete,"one failing account produces a partial snapshot, never a complete one");
     Check(tokens.TotalTokens.HasValue&&tokens.TotalTokens.Value==700,"partial total only counts the account that answered");
     Check(tokens.Error!=null&&tokens.Error.Contains("部分统计")&&tokens.Error.Contains("乙"),"partial snapshot carries a UI-visible explanation naming the failed account");
     Check(tokens.AccountsQueried==2&&tokens.AccountsSucceeded==1&&tokens.AccountsFailed==1,"partial snapshot reports the account split");
    }
    // 4) 全部失败：不可用、数字为 null（未知不是 0）。
    site.Reset();site.Fail.Add(7);site.Fail.Add(8);
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7,8}},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     var tokens=ctl.Tokens;
     Check(!tokens.IsAvailable&&tokens.TotalTokens==null&&tokens.TodayTokens==null&&tokens.Points.Count==0,"all accounts failing means unavailable, not zero tokens");
     Check(tokens.AccountsFailed==2&&!tokens.IsComplete,"failed accounts are counted and never treated as zero");
     Check(tokens.Error!=null&&tokens.Error.Contains("不可用"),"total failure message states unavailability");
    }
    // 5) 24h：固定锚定 UTC 当前整点（12:00），空数据/稀疏/陈旧桶都不漂移。
    site.Reset();
    site.Respond=id=>{
     var rows=new List<string>();
     for(int h=13;h<24;h++)rows.Add(HourRow(today.AddDays(-1).AddHours(h),1));
     for(int h=0;h<=12;h++)rows.Add(HourRow(today.AddHours(h),10));
     return TrendJson(rows.ToArray());
    };
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("24h");
     var tokens=ctl.Tokens;
     Check(Param(site.Queries[0],"granularity")=="hour"&&Param(site.Queries[0],"start_date")=="2026-11-04"&&Param(site.Queries[0],"end_date")=="2026-11-05","24h asks for hourly buckets spanning UTC yesterday..today");
     Check(tokens.Points.Count==24&&tokens.Granularity=="hour","24h renders exactly 24 hour buckets");
     long sum=0;foreach(var point in tokens.Points)sum+=point.Tokens;
     Check(tokens.AnchorHour.HasValue&&tokens.AnchorHour.Value==today.AddHours(12),"24h anchor is the current UTC hour derived from the clock, not from the data");
     Check(tokens.Points[23].Day==today.AddHours(12)&&tokens.Points[0].Day==today.AddDays(-1).AddHours(13),"24h buckets run hour by hour up to the anchor");
     Check(tokens.TotalTokens.HasValue&&tokens.TotalTokens.Value==141&&sum==141,"24h total equals the 24 drawn hourly buckets (13 hours today + 11 yesterday)");
     Check(tokens.TodayTokens.HasValue&&tokens.TodayTokens.Value==130,"24h today tokens count only UTC today inside the anchored window");
     Check(tokens.OutOfWindowBuckets==0&&tokens.IsComplete,"a well formed 24h response stays complete");
    }
    // 5b) 只有昨天旧小时的数据：窗口不得被拖回昨天，仍需当前位置的 24 个桶。
    site.Reset();
    site.Respond=id=>{
     var rows=new List<string>();
     for(int h=0;h<=5;h++)rows.Add(HourRow(today.AddDays(-1).AddHours(h),50));
     return TrendJson(rows.ToArray());
    };
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("24h");
     var tokens=ctl.Tokens;
     Check(tokens.Points.Count==24&&tokens.Points[23].Day==today.AddHours(12),"stale only data cannot move the 24h window backwards");
     Check(tokens.TotalTokens.HasValue&&tokens.TotalTokens.Value==0&&tokens.OutOfWindowBuckets==0,"pre window hours are trimmed by design and contribute no tokens");
     Check(tokens.IsAvailable&&tokens.IsComplete,"a successful query whose rows all precede the display window is reported as known zero");
    }
    // 5c) 空 trend：仍输出当前 24 个零桶。
    site.Reset();site.Respond=id=>TrendJson();
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("24h");
     var tokens=ctl.Tokens;
     Check(tokens.IsAvailable&&tokens.Points.Count==24&&tokens.TotalTokens.HasValue&&tokens.TotalTokens.Value==0&&tokens.TodayTokens.Value==0,"empty trend still yields 24 zero buckets instead of an empty chart");
     Check(tokens.Points[23].Day==today.AddHours(12)&&tokens.AnchorHour.Value==today.AddHours(12),"empty trend keeps the current UTC hour anchor");
    }
    // 5d) 未来桶（桶标签时区与 UTC 不一致）：显式标为部分统计，不静默丢弃。
    site.Reset();
    site.Respond=id=>TrendJson(HourRow(today.AddHours(12),5),HourRow(today.AddHours(20),500));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("24h");
     var tokens=ctl.Tokens;
     Check(tokens.TotalTokens.HasValue&&tokens.TotalTokens.Value==5&&tokens.OutOfWindowBuckets==1,"future buckets are excluded from the 24h total");
     Check(!tokens.IsComplete&&tokens.IsPartial&&tokens.Error!=null&&tokens.Error.Contains("窗口之外"),"out of window buckets downgrade the snapshot to partial with an explanation");
    }
    // 6) 全部：下限 2020-01-01 明示，且不宣称无限历史。
    site.Reset();
    var allRows=new List<string>{DayRow(new DateTime(2020,1,1),5),DayRow(today,7)};
    site.Respond=id=>TrendJson(allRows.ToArray());
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("all");
     var tokens=ctl.Tokens;
     Check(Param(site.Queries[0],"start_date")=="2020-01-01"&&Param(site.Queries[0],"end_date")=="2026-11-05","all queries from the explicit 2020-01-01 floor to today");
     Check(tokens.IsAvailable&&!tokens.IsComplete&&tokens.HistoryClipped,"all history is not claimed complete and records the clipping risk");
     Check(tokens.Error!=null&&tokens.Error.Contains("2020-01-01")&&tokens.Error.Contains("无法确认"),"all snapshot states the floor and the unverifiable older history");
     Check(tokens.RangeStart==new DateTime(2020,1,1)&&tokens.CoverageStart==new DateTime(2020,1,1),"all snapshot exposes range and coverage start");
     Check(tokens.Points.Count==(int)(today-new DateTime(2020,1,1)).TotalDays+1,"all fills daily buckets up to today without fabricating pre-floor days");
    }
    // 7) 单飞防重入：并发刷新只发一轮请求，第二个调用不改变范围。
    site.Reset();site.Hang=true;site.Respond=id=>TrendJson(RowRange(today,100,7));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.TokenTimeoutSeconds=20;
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     var first=ctl.RefreshTokensAsync("7d");
     Check(site.Entered.Wait(5000),"first token request reached the fake site");
     var second=ctl.RefreshTokensAsync("30d");
     Check(second.Wait(2000),"re-entrant refresh returns immediately instead of queueing");
     Check(site.Count==1,"re-entrant refresh issues no extra site request");
     site.Hang=false;site.Gate.Set();
     Check(first.Wait(20000),"held token refresh completes after release");
     Check(ctl.Tokens.Range=="7d"&&ctl.Tokens.TotalTokens.HasValue,"the completed refresh wins over the dropped re-entrant call");
    }
    // 8) 失败退避：连续失败不重复请求，冷却后允许重试。
    site.Reset();site.Fail.Add(7);
    DateTimeOffset now=new DateTimeOffset(2026,11,5,12,0,0,TimeSpan.Zero);
    using(var ctl=new PetController()){
     ctl.TokenClock=()=>now;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     Check(!ctl.Tokens.IsAvailable&&site.Count==1,"first failing refresh marks unavailable once");
     await ctl.RefreshTokensAsync("7d");
     Check(site.Count==1,"immediate retry is suppressed by the failure backoff");
     now=now.AddSeconds(60);
     await ctl.RefreshTokensAsync("7d");
     Check(site.Count==2,"backoff expires and a retry is allowed");
    }
    // 9) 配置 revision：切站期间的旧响应不得覆盖新状态。
    site.Reset();site.Hang=true;site.Respond=id=>TrendJson(RowRange(today,100,7));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.TokenTimeoutSeconds=20;
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     var pending=ctl.RefreshTokensAsync("7d");
     Check(site.Entered.Wait(5000),"in-flight token request reached the site before the config switch");
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{8}},"token-test-key");
     site.Hang=false;site.Gate.Set();
     Check(pending.Wait(20000),"in-flight token refresh finishes after release");
     Check(!ctl.Tokens.IsAvailable&&ctl.Tokens.Error!=null&&ctl.Tokens.Error.Contains("配置已保存"),"stale token response cannot overwrite the post-switch snapshot");
    }
    // 9b) 旧请求以“失败”收尾时同样不得覆盖新配置（异常路径必须用最初捕获的 revision）。
    site.Reset();site.Hang=true;site.Respond=id=>TrendJson(RowRange(today,100,7));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.TokenTimeoutSeconds=20;
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     var pending=ctl.RefreshTokensAsync("7d");
     Check(site.Entered.Wait(5000),"held token request reached the site before the failing switch");
     site.Fail.Add(7);   // 旧请求将以 503 失败收尾
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{8}},"token-test-key");
     site.Hang=false;site.Gate.Set();
     Check(pending.Wait(20000),"failing in-flight token refresh finishes after release");
     Check(!ctl.Tokens.IsAvailable&&ctl.Tokens.Error!=null&&ctl.Tokens.Error.Contains("配置已保存"),"a stale failing response cannot overwrite the post-switch snapshot");
    }
    // 10) 账号上限：超出安全上限直接明确不可用且不发请求。
    site.Reset();site.Respond=id=>TrendJson(RowRange(today,1,1));
    var many=new List<int>();for(int i=1;i<=TokenRanges.MaxAccounts+1;i++)many.Add(i);
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=many.ToArray()},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     Check(!ctl.Tokens.IsAvailable&&ctl.Tokens.Error!=null&&ctl.Tokens.Error.Contains("账号过多")&&site.Count==0,"too many monitored accounts stops with an explicit message and no requests");
    }
    // 11) 整轮总时限：超时后按失败收尾，明确部分/不可用，不无限挂起。
    site.Reset();site.Hang=true;
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.TokenTimeoutSeconds=1;
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7,8,9}},"token-test-key");
     var started=DateTime.UtcNow;
     var work=ctl.RefreshTokensAsync("7d");
     Check(work.Wait(15000),"whole-refresh deadline returns instead of hanging on an unresponsive account");
     Check((DateTime.UtcNow-started).TotalSeconds<10,"refresh stops near the one second total budget");
     var tokens=ctl.Tokens;
     Check(!tokens.IsComplete&&tokens.AccountsFailed>=1,"accounts not answered within the total budget count as failed, not zero");
    }
    // A later account timeout must retain the successful first account as partial data.
    site.Reset();site.HangAccountId=8;site.Respond=id=>TrendJson(DayRow(today,123));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.TokenTimeoutSeconds=1;
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7,8,9}},"token-test-key");
     await ctl.RefreshTokensAsync("7d");
     var tokens=ctl.Tokens;
     Check(tokens.IsAvailable&&tokens.IsPartial&&!tokens.IsComplete,"later timeout preserves successful accounts as explicit partial statistics");
     Check(tokens.TotalTokens==123&&tokens.AccountsSucceeded==1&&tokens.AccountsFailed==2,"later timeout retains exact successful sum and counts pending accounts as failed");
     Check(tokens.Error!=null&&tokens.Error.Contains("部分统计"),"partial timeout is visible and is not displayed as complete data");
    }
    site.Gate.Set();
    // 12) 未配置 Key：不联网，明确提示。
    site.Reset();site.Respond=id=>TrendJson(RowRange(today,100,7));
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;
     ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"");
     await ctl.RefreshTokensAsync("7d");
     Check(site.Count==0,"missing admin key never touches the network");
     Check(!ctl.Tokens.IsAvailable&&ctl.Tokens.Error!=null&&ctl.Tokens.Error.Contains("Key"),"missing admin key is explained to the UI");
    }
    // 13) 非法范围：不发请求，明确不可用。
    site.Reset();
    using(var ctl=new PetController()){
     ctl.TokenClock=clock;ctl.SaveConfig(new PetConfig{BaseUrl=site.Root,AccountIds=new[]{7}},"token-test-key");
     await ctl.RefreshTokensAsync("90d");
     Check(site.Count==0&&!ctl.Tokens.IsAvailable&&ctl.Tokens.Error!=null&&ctl.Tokens.Error.Contains("时间范围"),"unsupported range fails closed without a request");
    }
   }
  }finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(dir))Directory.Delete(dir,true);}
  DemoAndContractTests();
 }
 static string[] RowRange(DateTime lastDay,long perDay,int days){
  var rows=new string[days];
  for(int i=0;i<days;i++)rows[i]=DayRow(lastDay.AddDays(i-(days-1)),perDay);
  return rows;
 }
 static void PureRangeTests(){
  Check(TokenRanges.Normalize("ALL")=="all"&&TokenRanges.Normalize(" 7D ")=="7d"&&TokenRanges.Normalize("24h")=="24h","range names normalize case and whitespace");
  Check(TokenRanges.Normalize("90d")==null&&TokenRanges.Normalize("today")==null&&TokenRanges.Normalize(null)==null&&TokenRanges.Normalize("")==null,"unknown ranges are rejected instead of guessed");
  var today=new DateTime(2026,11,5);
  var week=TokenRanges.Plan("7d",today);
  Check(week.StartDate==new DateTime(2026,10,30)&&week.EndDate==today&&week.Granularity=="day"&&!week.Hourly&&!week.FillFromEarliest,"7d plan covers seven UTC days including today");
  var month=TokenRanges.Plan("30d",today);
  Check(month.StartDate==new DateTime(2026,10,7)&&month.EndDate==today,"30d plan covers thirty UTC days including today");
  var day=TokenRanges.Plan("24h",new DateTime(2026,11,5,12,34,56));
  Check(day.Hourly&&day.Granularity=="hour"&&day.StartDate==new DateTime(2026,11,4)&&day.EndDate==today,"24h plan uses hourly buckets over UTC yesterday..today");
  Check(day.NowHour==new DateTime(2026,11,5,12,0,0)&&day.Today==today,"24h plan anchors to the current UTC hour, not midnight or a data driven time");
  var dailyAnchor=TokenRanges.Plan("7d",new DateTime(2026,11,5,12,34,56));
  Check(dailyAnchor.Today==today&&dailyAnchor.NowHour==DateTime.MinValue&&!dailyAnchor.Hourly,"daily ranges keep a UTC calendar day and no hour anchor");
  var all=TokenRanges.Plan("all",today);
  Check(all.StartDate==TokenRanges.AllFloor&&all.EndDate==today&&all.FillFromEarliest,"all plan starts at the documented floor");
  Check(String.IsNullOrEmpty(TokenUsageApi.TrendQuery(day,7,null))==false&&TokenUsageApi.TrendQuery(day,7,null).Contains("granularity=hour")&&TokenUsageApi.TrendQuery(day,7,null).Contains("account_id=7")&&TokenUsageApi.TrendQuery(day,7,null).Contains("timezone=UTC"),"trend query contains only documented filters and the UTC basis");
 }
 static void PureParserTests(){
  int unreadable,mismatch;string error;
  var data=Data(Payload("{\"date\":\"2026-11-05\",\"total_tokens\":120}"));
  var points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==1&&points[0].Tokens==120&&points[0].Day==new DateTime(2026,11,5)&&error==null&&unreadable==0&&mismatch==0,"a row with total_tokens is read as that day's total");
  data=Data(Payload("{\"date\":\"2026-11-05\",\"input_tokens\":10,\"output_tokens\":20,\"cache_creation_tokens\":30,\"cache_read_tokens\":40}"));
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==1&&points[0].Tokens==100&&mismatch==0,"missing total_tokens falls back to the four components");
  data=Data(Payload("{\"date\":\"2026-11-05\",\"input_tokens\":10,\"output_tokens\":20,\"cache_creation_tokens\":30,\"cache_read_tokens\":40,\"total_tokens\":101}"));
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==1&&points[0].Tokens==101&&mismatch==1,"inconsistent row keeps the server total and is counted as a mismatch");
  data=Data(Payload("{\"date\":\"2026-11-05\",\"requests\":3}"));
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==0&&unreadable==1&&error!=null,"a row without any token field is excluded, never counted as zero");
  data=Data(Payload("{\"date\":\"nonsense\",\"total_tokens\":5}"));
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==0&&unreadable==1&&error!=null,"an unparsable date is excluded instead of being guessed");
  data=Data(Payload("{\"date\":\"2026-11-05\",\"total_tokens\":-5}"));
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==0&&unreadable==1,"negative token counts are rejected");
  data=Data(Payload(HourRow(new DateTime(2026,11,5,14,0,0),7)));
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==1&&points[0].Day==new DateTime(2026,11,5,14,0,0),"hourly labels are parsed as hour buckets");
  data=Data("{}");
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==0&&error!=null,"missing trend array is an error, not empty usage");
  data=Data("{\"trend\":[]}");
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==0&&error==null&&unreadable==0,"an empty trend array is a known zero, not an error");
  data=Data(Payload(DayRow(new DateTime(2026,11,4),10),DayRow(new DateTime(2026,11,5),20)));
  points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
  Check(points.Count==2&&points[0].Day<points[1].Day,"rows keep ascending day order");
 }
 static void PureAggregatorTests(){
  var today=new DateTime(2026,11,5);
  var window=TokenRanges.Plan("7d",today);
  var a=new TokenAccountResult{AccountId=7,Name="甲"};a.Points.Add(new TokenUsagePoint{Day=new DateTime(2026,11,4),Tokens=100});a.Points.Add(new TokenUsagePoint{Day=today,Tokens=50});
  var b=new TokenAccountResult{AccountId=8,Name="乙"};b.Points.Add(new TokenUsagePoint{Day=new DateTime(2026,11,4),Tokens=30});b.Points.Add(new TokenUsagePoint{Day=today,Tokens=20});
  var merged=TokenUsageAggregator.Combine(new List<TokenAccountResult>{a,b},window,DateTimeOffset.UtcNow,2);
  Check(merged.Points.Count==7&&merged.Points[6].Day==today,"daily windows are zero filled so the chart has one bar per day");
  long sum=0;foreach(var point in merged.Points)sum+=point.Tokens;
  Check(merged.TotalTokens.HasValue&&merged.TotalTokens.Value==200&&sum==200,"same day across accounts is merged and the total equals the bars");
  Check(merged.TodayTokens.HasValue&&merged.TodayTokens.Value==70,"today tokens merge every account's today bucket");
  Check(merged.IsComplete&&!merged.IsPartial,"two healthy accounts produce a complete snapshot");
  Check(merged.Points[0].Tokens==0&&merged.Points[0].Day==new DateTime(2026,10,30),"days without rows inside the window are known zeros");
  var failed=new TokenAccountResult{AccountId=9,Name="丙",Error="查询失败"};
  var partial=TokenUsageAggregator.Combine(new List<TokenAccountResult>{a,failed},window,DateTimeOffset.UtcNow,2);
  Check(partial.IsAvailable&&partial.IsPartial&&!partial.IsComplete&&partial.AccountsFailed==1,"a failed account makes the snapshot partial, never complete");
  Check(partial.TotalTokens.HasValue&&partial.TotalTokens.Value==150&&partial.Error.Contains("部分统计"),"partial total excludes the failed account and says so");
  var dead=TokenUsageAggregator.Combine(new List<TokenAccountResult>{failed},window,DateTimeOffset.UtcNow,2);
  Check(!dead.IsAvailable&&dead.TotalTokens==null&&dead.TodayTokens==null&&dead.Points.Count==0,"no successful account yields nulls, not zeros");
  var dirty=new TokenAccountResult{AccountId=7,Name="甲",UnreadableRows=2};dirty.Points.Add(new TokenUsagePoint{Day=today,Tokens=10});
  var unreadable=TokenUsageAggregator.Combine(new List<TokenAccountResult>{dirty},window,DateTimeOffset.UtcNow,1);
  Check(unreadable.IsAvailable&&!unreadable.IsComplete&&unreadable.IsPartial&&unreadable.UnreadableRows==2,"unreadable rows downgrade completeness instead of becoming zero");
  Check(unreadable.Error.Contains("无法解析"),"unreadable rows are explained to the UI");
  var hourly=TokenRanges.Plan("24h",new DateTime(2026,11,5,12,0,0));
  var hourlyAccount=new TokenAccountResult{AccountId=7,Name="甲"};
  for(int h=0;h<24;h++)hourlyAccount.Points.Add(new TokenUsagePoint{Day=today.AddDays(-1).AddHours(h),Tokens=1});
  for(int h=0;h<=12;h++)hourlyAccount.Points.Add(new TokenUsagePoint{Day=today.AddHours(h),Tokens=1});
  var hourlySnapshot=TokenUsageAggregator.Combine(new List<TokenAccountResult>{hourlyAccount},hourly,DateTimeOffset.UtcNow,1);
  Check(hourlySnapshot.Points.Count==24&&hourlySnapshot.TotalTokens==24,"24h always renders exactly the 24 hour buckets ending at the current UTC hour");
  Check(hourlySnapshot.Points[23].Day==today.AddHours(12)&&hourlySnapshot.Points[0].Day==today.AddDays(-1).AddHours(13),"24h window is anchored to the current UTC hour, not to the last bucket with data");
  Check(hourlySnapshot.TodayTokens==13,"24h today tokens count only the UTC day buckets inside the anchored window");
  Check(hourlySnapshot.OutOfWindowBuckets==0&&hourlySnapshot.IsComplete,"buckets simply older than the display window are trimmed by design, not flagged");
  var sparse=new TokenAccountResult{AccountId=7,Name="甲"};
  sparse.Points.Add(new TokenUsagePoint{Day=today.AddDays(-1).AddHours(1),Tokens=999});
  sparse.Points.Add(new TokenUsagePoint{Day=today.AddDays(-1).AddHours(20),Tokens=7});
  sparse.Points.Add(new TokenUsagePoint{Day=today.AddHours(3),Tokens=100});
  var sparseSnapshot=TokenUsageAggregator.Combine(new List<TokenAccountResult>{sparse},hourly,DateTimeOffset.UtcNow,1);
  Check(sparseSnapshot.Points.Count==24&&sparseSnapshot.TotalTokens==107&&sparseSnapshot.TodayTokens==100,"sparse hours keep the fixed window and sum only what falls inside it");
  Check(sparseSnapshot.Points[23].Day==today.AddHours(12)&&sparseSnapshot.OutOfWindowBuckets==0,"stale pre window hours cannot drag the 24h window backwards");
  var emptyHourly=TokenUsageAggregator.Combine(new List<TokenAccountResult>{new TokenAccountResult{AccountId=7,Name="甲"}},hourly,DateTimeOffset.UtcNow,1);
  Check(emptyHourly.IsAvailable&&emptyHourly.Points.Count==24&&emptyHourly.TotalTokens==0&&emptyHourly.TodayTokens==0,"an empty trend still renders 24 zero buckets for the anchored window");
  Check(emptyHourly.IsComplete&&!emptyHourly.IsPartial,"a successful query with no rows is a known zero, not an incomplete result");
  var future=new TokenAccountResult{AccountId=7,Name="甲"};
  future.Points.Add(new TokenUsagePoint{Day=today.AddHours(20),Tokens=500});
  future.Points.Add(new TokenUsagePoint{Day=today.AddHours(12),Tokens=5});
  var futureSnapshot=TokenUsageAggregator.Combine(new List<TokenAccountResult>{future},hourly,DateTimeOffset.UtcNow,1);
  Check(futureSnapshot.TotalTokens==5&&futureSnapshot.OutOfWindowBuckets==1,"future buckets are excluded from the total");
  Check(!futureSnapshot.IsComplete&&futureSnapshot.IsPartial&&futureSnapshot.Error.Contains("窗口之外"),"out of window buckets are surfaced as partial instead of silently dropped");
  var stale=new TokenAccountResult{AccountId=7,Name="甲"};stale.Points.Add(new TokenUsagePoint{Day=today.AddDays(3),Tokens=999});
  var clamped=TokenUsageAggregator.Combine(new List<TokenAccountResult>{stale},window,DateTimeOffset.UtcNow,1);
  Check(clamped.TotalTokens==0&&clamped.Points.Count==7,"out of window days are excluded so totals always match the chart");
  Check(clamped.OutOfWindowBuckets==1&&clamped.IsPartial&&!clamped.IsComplete&&clamped.Error.Contains("窗口之外"),"an out of window day is reported as partial, never silent");
  var mismatchAccount=new TokenAccountResult{AccountId=7,Name="甲",MismatchRows=1};
  mismatchAccount.Points.Add(new TokenUsagePoint{Day=today,Tokens=10});
  var mismatchSnapshot=TokenUsageAggregator.Combine(new List<TokenAccountResult>{mismatchAccount},window,DateTimeOffset.UtcNow,1);
  Check(!mismatchSnapshot.IsComplete&&mismatchSnapshot.IsPartial&&mismatchSnapshot.Error.Contains("不一致"),"inconsistent rows make the snapshot partial with an explicit warning");
  Check(mismatchSnapshot.TotalTokens==10,"inconsistent rows still use the server total instead of inventing a number");
  var early=new TokenAccountResult{AccountId=7,Name="甲"};early.Points.Add(new TokenUsagePoint{Day=TokenRanges.AllFloor,Tokens=9});
  var allWindow=TokenRanges.Plan("all",today);
  var clipped=TokenUsageAggregator.Combine(new List<TokenAccountResult>{early},allWindow,DateTimeOffset.UtcNow,1);
  Check(clipped.IsAvailable&&clipped.HistoryClipped&&!clipped.IsComplete,"earliest bucket on the floor marks a possibly truncated history");
  Check(clipped.Error.Contains("2020-01-01"),"clipped history explains the floor");
 }
 static void DemoAndContractTests(){
  using(var demo=new PetController(true)){
   Check(demo.Tokens!=null&&demo.Tokens.IsDemo&&demo.Tokens.IsAvailable,"isolated demo starts with fictional token data");
   Check(demo.Tokens.Range=="7d"&&demo.Tokens.Points.Count==7,"demo snapshot uses the default 7d range");
   Check(demo.Tokens.Error!=null&&demo.Tokens.Error.Contains("演示")&&demo.Tokens.Error.Contains("虚构"),"demo data is labelled as fictional");
   Check(!demo.Tokens.IsComplete&&demo.Tokens.Source.Contains("演示"),"demo data never claims real completeness");
   long sum=0;foreach(var point in demo.Tokens.Points)sum+=point.Tokens;
   Check(demo.Tokens.TotalTokens.HasValue&&demo.Tokens.TotalTokens.Value==sum,"demo total matches its own bars");
   demo.RefreshTokensAsync("30d").GetAwaiter().GetResult();
   Check(demo.Tokens.Range=="30d"&&demo.Tokens.Points.Count==30,"demo range switch regenerates fictional data without a site");
   demo.RefreshTokensAsync("24h").GetAwaiter().GetResult();
   Check(demo.Tokens.Granularity=="hour"&&demo.Tokens.Points.Count==24,"demo 24h uses 24 hourly bars");
   Check(demo.Tokens.AnchorHour.HasValue&&demo.Tokens.Points[23].Day==demo.Tokens.AnchorHour.Value,"demo 24h is anchored to the current UTC hour");
   Check((DateTime.UtcNow-demo.Tokens.AnchorHour.Value).TotalMinutes>=0&&(DateTime.UtcNow-demo.Tokens.AnchorHour.Value).TotalMinutes<61,"demo 24h anchor is the live UTC hour, not a fabricated later hour");
   demo.ClearCredentials();
   Check(demo.Tokens.IsDemo&&demo.Tokens.IsAvailable&&demo.Tokens.Range=="7d","demo credentials reset keeps fictional 7d data inside the demo process");
  }
  var unavailable=TokenUsageSnapshot.Unavailable("7d","未知原因");
  Check(!unavailable.IsAvailable&&unavailable.TotalTokens==null&&unavailable.TodayTokens==null&&unavailable.Points!=null&&unavailable.Points.Count==0,"unavailable snapshots carry null numbers and an empty point list");
  Check(unavailable.Timezone=="UTC"&&unavailable.Source.Contains("/admin/dashboard/trend"),"unavailable snapshots still state source and UTC basis");
 }
}
