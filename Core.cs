using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuotaPet {
 // Only this named HKCU Run entry is touched, and only by the explicit settings action.
 public interface IStartupStore { string Read(); void Write(string command); void Delete(); }
 public sealed class RegistryStartupStore:IStartupStore {
  const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
  const string ValueName="LittleDragonQuotaPet";
  public string Read(){using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunPath,false)){return key==null?null:key.GetValue(ValueName,null,Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string;}}
  public void Write(string command){using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunPath)){key.SetValue(ValueName,command,Microsoft.Win32.RegistryValueKind.String);}}
  public void Delete(){using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunPath,true)){if(key!=null)key.DeleteValue(ValueName,false);}}
 }
 public sealed class StartupManager {
  readonly IStartupStore store;
  public string Command {get;private set;}
  public string Executable {get;private set;}
  public StartupManager(IStartupStore store,string executable){
   if(store==null)throw new ArgumentNullException("store");
   if(String.IsNullOrWhiteSpace(executable)||executable.IndexOfAny(new[]{'\"','\r','\n'})>=0||!Path.IsPathRooted(executable)||!String.Equals(Path.GetExtension(executable),".exe",StringComparison.OrdinalIgnoreCase))throw new ApiFailure("自启动程序路径无效。");
   this.store=store;Executable=Path.GetFullPath(executable);Command="\""+Executable+"\" --startup";
  }
  public string Read(){try{return store.Read();}catch{throw new ApiFailure("无法读取当前用户的自启动设置，请检查系统权限或安全软件。");}}
  public bool Matches(string command){return String.Equals(command,Command,StringComparison.OrdinalIgnoreCase);}
  public void SetEnabled(bool enabled){
   if(enabled&&!File.Exists(Executable))throw new ApiFailure("当前 EXE 不存在，请先解压到固定目录再开启自启动。");
   try{if(enabled)store.Write(Command);else store.Delete();if(enabled?!Matches(store.Read()):store.Read()!=null)throw new Exception();}
   catch{throw new ApiFailure("自启动设置未能确认生效，请检查系统权限或安全软件后重试。");}
  }
 }
 public class PetConfig {
  public string BaseUrl {get;set;} public int[] AccountIds {get;set;} public string[] AccountNames {get;set;} public bool[] AccountEnabled {get;set;}
  public int PanelAutoCloseSeconds {get;set;}
  public bool UsageNotifications {get;set;}
  public bool RandomActions {get;set;}
  public bool ActiveQuotaSampling {get;set;}
  public int RefreshSeconds {get;set;} public double PetSize {get;set;} public bool AlwaysOnTop {get;set;} public bool Muted {get;set;}
  public PetConfig(){ BaseUrl="http://82.158.91.85:8080"; AccountIds=new int[0]; AccountNames=new string[0]; AccountEnabled=new bool[0]; RefreshSeconds=120; PanelAutoCloseSeconds=15; UsageNotifications=true; RandomActions=true; ActiveQuotaSampling=true; PetSize=210; AlwaysOnTop=true; }
  // 缺少或过短的启用数组一律视为启用，保证旧版双账号配置（无 AccountEnabled）行为不变。
  public static bool IsEnabled(bool[] flags,int index){return flags==null||index<0||index>=flags.Length||flags[index];}
  public static string DefaultName(int id){return "账号 "+id.ToString(CultureInfo.InvariantCulture);}
  public static string NameAt(string[] names,int index,int id){return names!=null&&index>=0&&index<names.Length&&!String.IsNullOrWhiteSpace(names[index])?names[index].Trim():DefaultName(id);}
  // 保存前校验并补齐派生数组：至少1个ID、全部正、无重复；名字与启用数组补齐到等长。
  public static void NormalizeAccounts(PetConfig config){
   if(config==null)throw new ApiFailure("设置无效。");
   int[] ids=config.AccountIds;
   if(ids==null||ids.Length==0)throw new ApiFailure("请至少填写一个账号 ID。");
   var seen=new HashSet<int>();
   for(int i=0;i<ids.Length;i++){
    if(ids[i]<=0)throw new ApiFailure("账号 ID 必须是正整数（第 "+(i+1).ToString(CultureInfo.InvariantCulture)+" 个）。");
    if(!seen.Add(ids[i]))throw new ApiFailure("账号 ID "+ids[i].ToString(CultureInfo.InvariantCulture)+" 重复，请删除重复项。");
   }
   var names=new string[ids.Length];var enabled=new bool[ids.Length];
   for(int i=0;i<ids.Length;i++){names[i]=NameAt(config.AccountNames,i,ids[i]);enabled[i]=IsEnabled(config.AccountEnabled,i);}
   config.AccountNames=names;config.AccountEnabled=enabled;
  }
  public static List<AccountChoice> ResolveAccounts(PetConfig config){
   var list=new List<AccountChoice>();if(config==null||config.AccountIds==null)return list;
   var seen=new HashSet<int>();
   for(int i=0;i<config.AccountIds.Length;i++){
    int id=config.AccountIds[i];if(id<=0||!seen.Add(id))continue;if(!IsEnabled(config.AccountEnabled,i))continue;
    list.Add(new AccountChoice{Id=id,Name=NameAt(config.AccountNames,i,id)});
   }
   return list;
  }
 }
 public class AccountChoice { public int Id {get;set;} public string Name {get;set;} public int? CurrentConcurrency {get;set;} public int? Concurrency {get;set;} public QuotaWindow FiveHour {get;set;} public QuotaWindow SevenDay {get;set;} }
 public class QuotaWindow { public double? UsedPercent {get;set;} public DateTimeOffset? ResetsAt {get;set;} public DateTimeOffset? UpdatedAt {get;set;} }
 public class AccountQuota { public int? CurrentConcurrency {get;set;} public int? Concurrency {get;set;} public DateTimeOffset? ActivityUpdatedAt {get;set;} public int Id {get;set;} public string Name {get;set;} public QuotaWindow FiveHour {get;set;} public QuotaWindow SevenDay {get;set;} public string Error {get;set;} public bool Stale {get;set;} public bool QuotaAvailable {get;set;} public bool RestrictedScope {get;set;} public string CapabilityHint {get;set;} public bool SamplingWarning {get;set;} }
 public static class QuotaPresentation {
  // Successful server snapshots remain useful even when the upstream account was idle.
  // Display freshness is independent from strict boundary samples used for usage deltas.
  public static double? Remaining(AccountQuota account,QuotaWindow window){if(account==null||!String.IsNullOrEmpty(account.Error)||window==null||!window.UsedPercent.HasValue)return null;double used=window.UsedPercent.Value;return Double.IsNaN(used)||Double.IsInfinity(used)||used<0?(double?)null:Math.Max(0,100-used);}
  public static bool IsReference(AccountQuota account,DateTimeOffset now){if(account==null)return false;if(account.Stale)return true;foreach(var window in new[]{account.FiveHour,account.SevenDay})if(Remaining(account,window).HasValue&&((window.UpdatedAt.HasValue&&now-window.UpdatedAt.Value>TimeSpan.FromMinutes(20))||(window.UsedPercent.Value>0&&window.ResetsAt.HasValue&&window.ResetsAt.Value<=now)))return true;return false;}
  public static string WindowHint(string label,QuotaWindow window){return label+"采样时间："+(window!=null&&window.UpdatedAt.HasValue?window.UpdatedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"):"服务端未提供");}
  public static string Hint(AccountQuota account,DateTimeOffset now){if(account==null)return "尚未查询账号。";if(!String.IsNullOrEmpty(account.Error))return account.Error;string hint=IsReference(account,now)?"服务端旧采样，仅供参考，不代表实时剩余额度。":"额度按服务端最后一次采样显示，不代表实时消耗。";hint+="\n"+WindowHint("5h ",account.FiveHour)+"\n"+WindowHint("周 ",account.SevenDay);if(!Remaining(account,account.FiveHour).HasValue)hint+="\n服务端未提供有效 5h 额度。";if(!Remaining(account,account.SevenDay).HasValue)hint+="\n服务端未提供有效周额度，不从 5h 推算。";return hint;}
 }
 public class PetSnapshot { public List<AccountQuota> Accounts {get;set;} public DateTime? LastSuccess {get;set;} public string Error {get;set;} public bool Busy {get;set;} public bool IsDemo {get;set;} public PetSnapshot(){Accounts=new List<AccountQuota>();} }
 public class AlertEventArgs:EventArgs {public string Text {get;set;} }
 public sealed class PetPosition {
  public int Version {get;set;}
  public string Screen {get;set;}
  public double X {get;set;} public double Y {get;set;}
  public bool IsValid {get{return Version==1&&!String.IsNullOrEmpty(Screen)&&Screen.Length<=256&&!Double.IsNaN(X)&&!Double.IsInfinity(X)&&!Double.IsNaN(Y)&&!Double.IsInfinity(Y)&&X>=0&&X<=1&&Y>=0&&Y<=1;}}
 }
 public static class Store {
  static readonly object credentialGate=new object();
  internal static string TestDirectory=null;
  public static string DirectoryPath {get{return TestDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LittleDragonQuotaPet");}}
  static string ConfigPath {get{return Path.Combine(DirectoryPath,"settings.json");}} static string KeyPath {get{return Path.Combine(DirectoryPath,"credential.bin");}}
  public static string LoadError;
  public static PetConfig Load(){try{if(File.Exists(ConfigPath)){var c=new JavaScriptSerializer().Deserialize<PetConfig>(File.ReadAllText(ConfigPath,Encoding.UTF8));if(c==null)throw new Exception();return c;}}catch{LoadError="本地设置损坏，请打开设置重新保存；未连接站点。";}return new PetConfig();}
  public static PetPosition LoadPosition(){
   try{string path=Path.Combine(DirectoryPath,"position.json");if(!File.Exists(path)||new FileInfo(path).Length>4096)return null;var p=new JavaScriptSerializer().Deserialize<PetPosition>(File.ReadAllText(path,Encoding.UTF8));return p!=null&&p.IsValid?p:null;}catch{return null;}
  }
  public static bool SavePosition(PetPosition position){
   if(position==null||!position.IsValid)return false;
   try{AtomicWrite(Path.Combine(DirectoryPath,"position.json"),Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(position)));return true;}catch{return false;}
  }
  public static HashSet<string> LoadAlerts(){try{string p=Path.Combine(DirectoryPath,"alerts.json");if(File.Exists(p))return new HashSet<string>(new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(p)));}catch{}return new HashSet<string>();}
  static void AtomicWrite(string path,byte[] data){Directory.CreateDirectory(DirectoryPath);string temp=path+".tmp";File.WriteAllBytes(temp,data);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
  public static void SaveAlerts(HashSet<string> alerts){try{AtomicWrite(Path.Combine(DirectoryPath,"alerts.json"),Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(alerts.ToArray())));}catch{}}
  public static string Key(){lock(credentialGate){try{if(!File.Exists(KeyPath))return "";if(!String.IsNullOrEmpty(LoadError))throw new Exception();string clear=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyPath),null,DataProtectionScope.CurrentUser));var data=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(clear);var c=Load();if(!String.IsNullOrEmpty(LoadError)||data["site"]!=Sub2Client.NormalizeBase(c.BaseUrl))throw new Exception();return data["key"];}catch{throw new ApiFailure("已保存凭据无法读取或与站点不匹配，请重新输入 Key；未发送请求。");}}}
  public static void ClearKey(){lock(credentialGate){if(File.Exists(KeyPath))File.Delete(KeyPath);}}
  static void WriteCredential(string site,string key){var clear=new JavaScriptSerializer().Serialize(new Dictionary<string,string>{{"site",site},{"key",key}});AtomicWrite(KeyPath,ProtectedData.Protect(Encoding.UTF8.GetBytes(clear),null,DataProtectionScope.CurrentUser));}
  public static void Save(PetConfig config,string key){lock(credentialGate){Directory.CreateDirectory(DirectoryPath);if(key==null)key=Key();if(String.IsNullOrWhiteSpace(key))ClearKey();else WriteCredential(Sub2Client.NormalizeBase(config.BaseUrl),key);AtomicWrite(ConfigPath,Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(config)));LoadError=null;}}
  public static bool TryUpdateSession(string site,string sessionId,string encoded){lock(credentialGate){try{var config=Load();if(!String.IsNullOrEmpty(LoadError)||Sub2Client.NormalizeBase(config.BaseUrl)!=site)return false;string existing=Key();if(!AdminSessionCredential.IsSession(existing)||AdminSessionCredential.Decode(existing).SessionId!=sessionId)return false;WriteCredential(site,encoded);return true;}catch{return false;}}}
 }
 public class ApiFailure:Exception {public int? StatusCode {get;private set;} public ApiFailure(string message,int? statusCode=null):base(message){StatusCode=statusCode;} }
 public class Sub2Client {
  readonly string root,key;
  Dictionary<int,AccountChoice> scopedAccounts;
  public Sub2Client(string baseUrl,string apiKey){root=NormalizeBase(baseUrl);key=(apiKey??"").Trim(); if(String.IsNullOrWhiteSpace(key))throw new ApiFailure("请先填写管理员 API Key。"); if(key.Contains("\r")||key.Contains("\n"))throw new ApiFailure("密钥格式无效。");}
  internal string SamplingScope {get{string identity=AdminSessionCredential.IsSession(key)?AdminSessionCredential.Decode(key).SessionId:key;using(var hash=SHA256.Create())return root+":"+Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(identity)));}}
  public static bool IsScopedAdminKey(string apiKey){return !String.IsNullOrWhiteSpace(apiKey)&&apiKey.Trim().StartsWith("adm_sc_",StringComparison.Ordinal);}
  public static string NormalizeBase(string input){Uri u;if(!Uri.TryCreate((input??"").Trim().TrimEnd('/'),UriKind.Absolute,out u)||(u.Scheme!="http"&&u.Scheme!="https")||!String.IsNullOrEmpty(u.UserInfo)||!String.IsNullOrEmpty(u.Query)||!String.IsNullOrEmpty(u.Fragment))throw new ApiFailure("请输入无用户名、查询参数或片段的 HTTP/HTTPS 站点地址。"); string p=u.AbsolutePath.TrimEnd('/');if(p!=""&&p!="/api/v1")throw new ApiFailure("请填写站点根地址，或以 /api/v1 结尾的 API 地址。");return u.GetLeftPart(UriPartial.Authority)+"/api/v1";}
  public async Task<Dictionary<string,object>> GetAsync(string path,CancellationToken cancellation=default(CancellationToken)){
   string bearer=AdminSessionCredential.IsSession(key)?await AdminSessionAuth.AccessAsync(root,key).ConfigureAwait(false):null;
   var request=(HttpWebRequest)WebRequest.Create(root+path); request.Method="GET"; request.AllowAutoRedirect=false;if(bearer!=null)request.Headers["Authorization"]="Bearer "+bearer;else request.Headers["x-api-key"]=key;request.Accept="application/json";request.Timeout=20000;request.ReadWriteTimeout=20000;request.Proxy=null;
   using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation)){
    timeout.CancelAfter(20000);
    using(timeout.Token.Register(()=>request.Abort())){
    try {using(var response=(HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false)){
     if((int)response.StatusCode>=300)throw new ApiFailure("服务器返回重定向；为防止泄露密钥已停止，请核对站点地址。");
     if(response.ContentLength>2097152)throw new ApiFailure("接口响应过大，已停止读取。");
     using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
      var buffer=new char[4096];var text=new StringBuilder(); int count;while((count=await reader.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))>0){text.Append(buffer,0,count);if(text.Length>2097152)throw new ApiFailure("接口响应过大。");}
      return Unwrap(text.ToString());
     }
    }} catch(WebException ex){var r=ex.Response as HttpWebResponse; if(r!=null){int code=(int)r.StatusCode;r.Dispose();if(code==401||code==403)throw new ApiFailure(bearer!=null?"管理员登录会话已失效或无权访问（"+code+"），请在设置中重新登录。":"认证失败或权限不足（"+code+"），请检查管理员 Key。",code);if(code==404)throw new ApiFailure("未找到接口或账号（404），请核对版本与账号 ID。",code);if(code==429)throw new ApiFailure("查询过于频繁（429），稍后自动重试。",code);throw new ApiFailure("接口暂时不可用（HTTP "+code+"）。",code);}throw new ApiFailure("连接失败或超时；保留上次数据，请检查网络和站点地址。");}
   }
  }
  }
  [ThreadStatic] static JavaScriptSerializer _unwrapSerializer;
  public static Dictionary<string,object> Unwrap(string json){Dictionary<string,object> obj;try{var s=_unwrapSerializer;if(s==null){s=new JavaScriptSerializer{MaxJsonLength=2097152};_unwrapSerializer=s;}obj=s.DeserializeObject(json) as Dictionary<string,object>;}catch{throw new ApiFailure("返回内容不是有效 JSON，请核对 API 地址。");} if(obj==null)throw new ApiFailure("接口响应结构不正确。");object code;if(obj.TryGetValue("code",out code)){if(!(code is int)||((int)code)!=0)throw new ApiFailure("接口返回业务错误，请检查配置。");var payload=Map(obj,"data");if(payload==null)throw new ApiFailure("接口响应结构不正确（缺少 data 对象）。");return payload;}return obj;}
  public static Dictionary<string,object> Map(Dictionary<string,object> obj,string field){object value;if(obj!=null&&obj.TryGetValue(field,out value))return value as Dictionary<string,object>;return null;}
  public static string Text(Dictionary<string,object> obj,string field){object value;return obj!=null&&obj.TryGetValue(field,out value)&&value!=null?Convert.ToString(value,CultureInfo.InvariantCulture):null;}
  // 账号候选列表分页读取：优先依据服务端 total，其次依据空页/短页终止；
  // 页数与候选数都有上限，达到上限明确报错而不是静默截断；按 ID 去重，服务端忽略 page 也不会无限循环。
  public const int ListPageSize=100; public const int ListMaxPages=25; public const int ListMaxAccounts=2500;
  public async Task<List<AccountChoice>> ListAsync(CancellationToken cancellation=default(CancellationToken)){
   var choices=new List<AccountChoice>();var seen=new HashSet<int>();int page=1;int reported=0;bool hasTotal=false;bool capped=false;
   while(true){
    cancellation.ThrowIfCancellationRequested();
    var obj=await GetAsync("/admin/accounts?page="+page.ToString(CultureInfo.InvariantCulture)+"&page_size="+ListPageSize.ToString(CultureInfo.InvariantCulture)+"&lite=true",cancellation).ConfigureAwait(false);
    int raw=0;int before=choices.Count;object rawItems;
    if(obj==null||!obj.TryGetValue("items",out rawItems)||!(rawItems is IEnumerable)||rawItems is string)throw new ApiFailure("账号列表响应缺少有效 items 数组，可手动填写账号 ID。");
    foreach(var item in (IEnumerable)rawItems){raw++;var row=item as Dictionary<string,object>;int id;if(row!=null&&Int32.TryParse(Text(row,"id"),out id)&&id>0&&seen.Add(id)){var parsed=ParseAccountQuotaFields(row);choices.Add(new AccountChoice{Id=id,Name=Text(row,"name")??PetConfig.DefaultName(id),CurrentConcurrency=NonNegativeInt(row,"current_concurrency"),Concurrency=NonNegativeInt(row,"concurrency"),FiveHour=parsed.Item1,SevenDay=parsed.Item2});} }
    if(!hasTotal){int total;if(Int32.TryParse(Text(obj,"total"),out total)&&total>=0){reported=total;hasTotal=true;}}
    if(hasTotal && choices.Count>=reported)break;
    if(raw==0){if(hasTotal&&choices.Count<reported)throw new ApiFailure("账号列表分页提前结束，未获得完整列表；请重试或手动填写 ID。");break;}
    if(page>1 && choices.Count==before)throw new ApiFailure("站点返回了重复分页，无法完整读取账号；请手动填写 ID。");
    if(!hasTotal && raw<ListPageSize)break;
    if(page>=ListMaxPages||choices.Count>=ListMaxAccounts){capped=true;break;}
    page++;
   }
   if(choices.Count==0)throw new ApiFailure("未读取到账号列表，可手动填写后台账号 ID。");
   if(capped)throw new ApiFailure("账号列表超过安全分页上限（"+ListMaxPages.ToString(CultureInfo.InvariantCulture)+" 页 / "+ListMaxAccounts.ToString(CultureInfo.InvariantCulture)+" 个账号），请手动填写账号 ID。");
   return choices;
  }
  public static int? NonNegativeInt(Dictionary<string,object> obj,string field){int value;return Int32.TryParse(Text(obj,field),NumberStyles.Integer,CultureInfo.InvariantCulture,out value)&&value>=0?(int?)value:null;}
  static Tuple<QuotaWindow,QuotaWindow> ParseAccountQuotaFields(Dictionary<string,object> row){
   var five=FirstQuota(row,new[]{"five_hour","fiveHour","usage_5h","quota_5h","rate_limit_5h","usage5h","quota5h"});
   var seven=FirstQuota(row,new[]{"seven_day","sevenDay","usage_7d","quota_7d","rate_limit_7d","usage7d","quota7d"});
   foreach(string nested in new[]{"quota","usage","usage_snapshot","quota_snapshot"}){var map=Map(row,nested);if(map!=null){if(five==null)five=FirstQuota(map,new[]{"five_hour","fiveHour","5h","usage_5h","quota_5h"});if(seven==null)seven=FirstQuota(map,new[]{"seven_day","sevenDay","7d","usage_7d","quota_7d"});}}
   return Tuple.Create(five,seven);
  }
  static QuotaWindow FirstQuota(Dictionary<string,object> row,string[] names){foreach(string name in names){var map=Map(row,name);if(map!=null){var parsed=ParseWindow(map);if(parsed.UsedPercent.HasValue||parsed.ResetsAt.HasValue)return parsed;}object value;if(row!=null&&row.TryGetValue(name,out value)&&value!=null){double used;if(Double.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out used)&&used>=0)return new QuotaWindow{UsedPercent=used};}}return null;}
  public static AccountQuota FromScopedChoice(int id,string name,AccountChoice row){return new AccountQuota{Id=id,Name=String.IsNullOrWhiteSpace(row.Name)?name:row.Name,CurrentConcurrency=row.CurrentConcurrency,Concurrency=row.Concurrency,FiveHour=row.FiveHour??new QuotaWindow(),SevenDay=row.SevenDay??new QuotaWindow(),RestrictedScope=true,QuotaAvailable=(row.FiveHour!=null&&row.FiveHour.UsedPercent.HasValue)||(row.SevenDay!=null&&row.SevenDay.UsedPercent.HasValue),CapabilityHint="受限 Key 已读取账号列表。"};}

  public async Task<AccountQuota> UsageAsync(int id,string name,bool active=false){
   // Key 前缀只用于识别类型；服务端可能已开放额度读取，或给此 Key 授予了完整权限。
   // 每个账号都实际查询，不能把一个账号的 403 推断为其他账号也未授权。
   bool restricted=IsScopedAdminKey(key);ApiFailure unavailable=null;
   try{
    var obj=await GetAsync("/admin/accounts/"+id+"/usage"+(active?"?source=active&force=true":"")).ConfigureAwait(false);
    var result=ParseUsage(id,name,obj);result.RestrictedScope=restricted;return result;
   }catch(ApiFailure failure){
    if(!restricted||(failure.StatusCode!=403&&failure.StatusCode!=404))throw;
    unavailable=failure;
   }
   // 只在明确拒绝或缺少路由时退回脱敏列表；认证、限流和网络错误照常报告。
   // .NET Framework 自带的 C# 5 编译器不支持在 catch 内 await。
   if(scopedAccounts==null)scopedAccounts=(await ListAsync().ConfigureAwait(false)).ToDictionary(a=>a.Id);
   AccountChoice row;
   if(!scopedAccounts.TryGetValue(id,out row))return new AccountQuota{Id=id,Name=name,FiveHour=new QuotaWindow(),SevenDay=new QuotaWindow(),RestrictedScope=true,Error="额度接口不可用，且账号不在当前 Key 可读取的账号列表中。",CapabilityHint="请核对账号 ID 与受限 Key 的账号授权范围。"};
   var scoped=FromScopedChoice(id,name,row);
   scoped.CapabilityHint=scoped.QuotaAvailable?"额度来自服务端账号列表快照。":unavailable.StatusCode==403?"额度接口返回 403：请由站点管理员开放该账号的额度读取权限。账号读取权限本身不保证能查询 5h/7d 额度。":"额度接口返回 404：服务端可能尚未支持受限 Key 查询额度，或账号不在授权范围内；请由站点管理员核对。";
   scoped.SamplingWarning=active;
   return scoped;
  }
  public static AccountQuota ParseRestrictedAccount(int id,string name,Dictionary<string,object> obj){
   var result=new AccountQuota{Id=id,Name=name,FiveHour=ParseWindow(Map(obj,"five_hour")),SevenDay=ParseWindow(Map(obj,"seven_day")),RestrictedScope=true};
   Dictionary<string,object> quota=Map(obj,"quota");if(quota!=null){if(result.FiveHour.UsedPercent==null)result.FiveHour=ParseWindow(Map(quota,"five_hour"));if(result.SevenDay.UsedPercent==null)result.SevenDay=ParseWindow(Map(quota,"seven_day"));}
   Dictionary<string,object> usage=Map(obj,"usage");if(usage!=null){if(result.FiveHour.UsedPercent==null)result.FiveHour=ParseWindow(Map(usage,"five_hour"));if(result.SevenDay.UsedPercent==null)result.SevenDay=ParseWindow(Map(usage,"seven_day"));}
   result.CurrentConcurrency=NonNegativeInt(obj,"current_concurrency");result.Concurrency=NonNegativeInt(obj,"concurrency");
   DateTimeOffset updated;if(DateTimeOffset.TryParse(Text(obj,"updated_at"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out updated)){result.FiveHour.UpdatedAt=updated;result.SevenDay.UpdatedAt=updated;}
   result.QuotaAvailable=result.FiveHour.UsedPercent.HasValue||result.SevenDay.UsedPercent.HasValue;
   result.CapabilityHint=result.QuotaAvailable?null:"账号接口未返回 5h/7d 额度字段，需实际查询额度接口才能判断是否可用。";
   return result;
  }
  public static AccountQuota ParseUsage(int id,string name,Dictionary<string,object> obj){var result=new AccountQuota{Id=id,Name=name,FiveHour=ParseWindow(Map(obj,"five_hour")),SevenDay=ParseWindow(Map(obj,"seven_day"))};DateTimeOffset updated;if(DateTimeOffset.TryParse(Text(obj,"updated_at"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out updated)){result.FiveHour.UpdatedAt=updated;result.SevenDay.UpdatedAt=updated;} result.QuotaAvailable=result.FiveHour.UsedPercent.HasValue||result.SevenDay.UsedPercent.HasValue; if(!String.IsNullOrEmpty(Text(obj,"error"))||!String.IsNullOrEmpty(Text(obj,"error_code"))||Text(obj,"is_forbidden")=="True"||Text(obj,"needs_reauth")=="True"||Text(obj,"is_banned")=="True"||Text(obj,"needs_verify")=="True")result.Error="服务器报告查询异常或账号需要处理，额度可能是缓存值。";else if(!result.QuotaAvailable)result.Error="接口暂未提供周期额度（不等于额度为零）。";else if(result.FiveHour.UpdatedAt.HasValue&&DateTimeOffset.UtcNow-result.FiveHour.UpdatedAt.Value>TimeSpan.FromMinutes(20))result.Stale=true;return result;}
  public static QuotaWindow ParseWindow(Dictionary<string,object> obj){var w=new QuotaWindow();double used;if(Double.TryParse(Text(obj,"utilization"),NumberStyles.Float,CultureInfo.InvariantCulture,out used)&&!Double.IsNaN(used)&&!Double.IsInfinity(used)&&used>=0)w.UsedPercent=used;DateTimeOffset reset;if(DateTimeOffset.TryParse(Text(obj,"resets_at"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out reset))w.ResetsAt=reset;return w;}
 }
 public sealed class ActiveQuotaSampler {
  sealed class Entry {public Task<AccountQuota> Pending;public DateTimeOffset Next;public int Failures;public string Warning;}
  readonly object sync=new object();readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>();
  internal Func<DateTimeOffset> Clock=()=>DateTimeOffset.UtcNow;
  public const int MinimumIntervalSeconds=60;
  public Task<AccountQuota> QueryAsync(Sub2Client client,int id,string name){
   Task<AccountQuota> pending;string warning;string scope=client.SamplingScope+":"+id.ToString(CultureInfo.InvariantCulture);
   lock(sync){Entry entry;if(!entries.TryGetValue(scope,out entry)){if(entries.Count>=2500){foreach(var old in entries.Where(p=>p.Value.Pending==null).Select(p=>p.Key).Take(250).ToArray())entries.Remove(old);}entry=new Entry();entries[scope]=entry;}
    pending=entry.Pending;warning=entry.Warning;
    if(pending==null&&Clock()>=entry.Next){pending=Task.Run(()=>SampleAsync(client,id,name,entry));entry.Pending=pending;}
   }
   return pending!=null?CopyAsync(pending,id,name):PassiveAsync(client,id,name,warning);
  }
  async Task<AccountQuota> SampleAsync(Sub2Client client,int id,string name,Entry entry){
   bool success=false;string warning=null;
   try{
    AccountQuota sampled=null;
    try{sampled=await client.UsageAsync(id,name,true).ConfigureAwait(false);}
    catch(ApiFailure ex){if(ex.StatusCode==401)throw;warning="主动采样未完成，暂用服务端缓存。"+ex.Message;}
    if(sampled!=null&&sampled.QuotaAvailable&&String.IsNullOrEmpty(sampled.Error)&&!sampled.Stale&&!sampled.SamplingWarning){success=true;return sampled;}
    if(warning==null)warning="主动采样未取得新额度，暂用服务端缓存。";
    var fallback=await client.UsageAsync(id,name).ConfigureAwait(false);fallback.SamplingWarning=true;fallback.CapabilityHint=warning;return fallback;
   }finally{lock(sync){entry.Failures=success?0:Math.Min(5,entry.Failures+1);entry.Next=Clock().AddSeconds(success?MinimumIntervalSeconds:Math.Min(1800,MinimumIntervalSeconds*(1<<Math.Max(0,entry.Failures-1))));entry.Warning=success?null:warning??"主动采样未完成，请稍后再试。";entry.Pending=null;}}
  }
  static async Task<AccountQuota> PassiveAsync(Sub2Client client,int id,string name,string warning){var result=await client.UsageAsync(id,name).ConfigureAwait(false);if(!String.IsNullOrEmpty(warning)){result.SamplingWarning=true;result.CapabilityHint=warning;}return result;}
  static QuotaWindow CopyWindow(QuotaWindow window){return window==null?null:new QuotaWindow{UsedPercent=window.UsedPercent,ResetsAt=window.ResetsAt,UpdatedAt=window.UpdatedAt};}
  static async Task<AccountQuota> CopyAsync(Task<AccountQuota> pending,int id,string name){var a=await pending.ConfigureAwait(false);return new AccountQuota{Id=id,Name=name,FiveHour=CopyWindow(a.FiveHour),SevenDay=CopyWindow(a.SevenDay),Error=a.Error,Stale=a.Stale,QuotaAvailable=a.QuotaAvailable,RestrictedScope=a.RestrictedScope,CapabilityHint=a.CapabilityHint,SamplingWarning=a.SamplingWarning,CurrentConcurrency=a.CurrentConcurrency,Concurrency=a.Concurrency,ActivityUpdatedAt=a.ActivityUpdatedAt};}
 }
 public class PetController:IDisposable {
  public PetConfig Config {get;private set;} public PetSnapshot Snapshot {get;private set;} public bool IsDemo {get{return Snapshot.IsDemo;}} public bool IsIsolated {get{return demoOnly;}} public bool IsRefreshing {get{return gate.CurrentCount==0;}}
  public event EventHandler Changed; public event EventHandler<AlertEventArgs> AlertRaised;
  public event EventHandler<UsageNotice> UsageNoticeRaised;
  readonly UsageSessionTracker usageTracker=new UsageSessionTracker();
  readonly ActiveQuotaSampler quotaSampler=new ActiveQuotaSampler();
  Task<AccountQuota> QueryQuotaAsync(Sub2Client client,PetConfig cfg,int id,string name){return cfg.ActiveQuotaSampling?quotaSampler.QueryAsync(client,id,name):client.UsageAsync(id,name);}
  readonly SemaphoreSlim usageProbeGate=new SemaphoreSlim(4,4);
  System.Threading.Timer activityMonitor;
  int activityFailures;
  public bool ActivityMonitorRunning {get{return !disposed&&activityMonitor!=null&&Config.UsageNotifications;}}
  public int NoticeRevision {get{return revision;}}
  public bool IsCurrentNotice(UsageNotice notice){return notice!=null&&!disposed&&notice.Revision==revision;}
  readonly SemaphoreSlim activityGate=new SemaphoreSlim(1,1);
  readonly SemaphoreSlim gate=new SemaphoreSlim(1,1); System.Threading.Timer timer;int failures;bool disposed;int revision; readonly bool demoOnly; readonly object stateLock=new object();
  readonly HashSet<string> alerts=new HashSet<string>();
  public TokenUsageSnapshot Tokens {get;private set;}
  readonly SemaphoreSlim tokenGate=new SemaphoreSlim(1,1);
  int tokenFailures;DateTimeOffset tokenRetryNotBefore=DateTimeOffset.MinValue;
  internal Func<DateTimeOffset> TokenClock=()=>DateTimeOffset.UtcNow;
  internal int TokenTimeoutSeconds=0;   // 测试可注入；0 表示按账号数推算整轮总时限
  public PetController():this(false){}
  public PetController(bool demoOnly){this.demoOnly=demoOnly;Config=demoOnly?new PetConfig():Store.Load();if(!demoOnly)alerts=Store.LoadAlerts();if(Config.PanelAutoCloseSeconds!=0&&(Config.PanelAutoCloseSeconds<5||Config.PanelAutoCloseSeconds>3600))Config.PanelAutoCloseSeconds=15;Config.RefreshSeconds=Math.Max(60,Math.Min(3600,Config.RefreshSeconds));if(Double.IsNaN(Config.PetSize)||Double.IsInfinity(Config.PetSize))Config.PetSize=210;Config.PetSize=Math.Max(100,Math.Min(400,Config.PetSize));Snapshot=Demo();if(!demoOnly&&!String.IsNullOrEmpty(Store.LoadError))Snapshot=new PetSnapshot{Error=Store.LoadError};Tokens=demoOnly?TokenUsageSnapshot.Demo("7d",DateTime.UtcNow):TokenUsageSnapshot.Unavailable("7d","尚未查询 Token 统计。");}
  // 与额度轮询独立：只读 lite 列表，不触发上游额度探测；失败不沿用旧的“使用中”。
  public async Task RefreshActivityAsync(){
   if(disposed||demoOnly||!await activityGate.WaitAsync(0))return;
   int version=revision;
   try{
    PetConfig cfg;string key;lock(stateLock){version=revision;cfg=Config;key=ReadKey();}
    if(String.IsNullOrWhiteSpace(key)||PetConfig.ResolveAccounts(cfg).Count==0)return;
    Dictionary<int,AccountChoice> rows=null;
    var sampledAt=DateTimeOffset.UtcNow;
    try{using(var deadline=new CancellationTokenSource(15000))rows=(await new Sub2Client(cfg.BaseUrl,key).ListAsync(deadline.Token).ConfigureAwait(false)).ToDictionary(a=>a.Id);}catch{ /* 未知不等于空闲 */ }
    if(DateTimeOffset.UtcNow-sampledAt>TimeSpan.FromSeconds(20))rows=null;
    var transitions=new List<UsageSession>();
    bool activityChanged=false;
    lock(stateLock){
     if(disposed||version!=revision)return;
     activityFailures=rows==null?Math.Min(4,activityFailures+1):0;
     foreach(var a in Snapshot.Accounts){
      AccountChoice row=null;if(rows!=null)rows.TryGetValue(a.Id,out row);
      int? nextCur=row==null?null:row.CurrentConcurrency;
      int? nextMax=row==null?null:row.Concurrency;
      DateTimeOffset? nextAt=row!=null&&row.CurrentConcurrency.HasValue?(DateTimeOffset?)sampledAt:null;
      if(a.CurrentConcurrency!=nextCur||a.Concurrency!=nextMax||(a.ActivityUpdatedAt.HasValue!=nextAt.HasValue))activityChanged=true;
      a.CurrentConcurrency=nextCur;a.Concurrency=nextMax;a.ActivityUpdatedAt=nextAt;
     }
     if(cfg.UsageNotifications){foreach(var target in PetConfig.ResolveAccounts(cfg)){AccountChoice row=null;if(rows!=null)rows.TryGetValue(target.Id,out row);transitions.AddRange(usageTracker.Observe(target.Id,target.Name,row==null?null:row.CurrentConcurrency,sampledAt));}}
     else usageTracker.Clear();
    }
    if(activityChanged||transitions.Count>0)Notify();
    foreach(var transition in transitions)BeginUsageBoundary(transition,transition.Started,cfg,key,version);
   }catch{lock(stateLock){if(version==revision){activityFailures=Math.Min(4,activityFailures+1);foreach(var a in Snapshot.Accounts){a.CurrentConcurrency=null;a.ActivityUpdatedAt=null;}foreach(var target in PetConfig.ResolveAccounts(Config))usageTracker.Observe(target.Id,target.Name,null,DateTimeOffset.UtcNow);}}Notify();}
   finally{activityGate.Release();}
  }
  void BeginUsageBoundary(UsageSession session,bool started,PetConfig cfg,string key,int version){
   var pending=CaptureUsageBoundaryAsync(session,started,cfg,key,version);
   pending.ContinueWith(t=>{var observed=t.Exception;},TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously);
  }
  void EmitUsageNotice(UsageNotice notice,int version){
   lock(stateLock){if(disposed||version!=revision||!Config.UsageNotifications||Config.Muted)return;notice.Revision=version;var handler=UsageNoticeRaised;if(handler!=null)foreach(EventHandler<UsageNotice> subscriber in handler.GetInvocationList())try{subscriber(this,notice);}catch{}}
  }
  async Task CaptureUsageBoundaryAsync(UsageSession session,bool started,PetConfig cfg,string key,int version){
   AccountQuota sample=null;
   if(await usageProbeGate.WaitAsync(0).ConfigureAwait(false))try{
    lock(stateLock){if(disposed||version!=revision)return;}
    sample=await QueryQuotaAsync(new Sub2Client(cfg.BaseUrl,key),cfg,session.Id,session.Name).ConfigureAwait(false);
    var boundary=started?session.Began:session.Ended;
    if(DateTimeOffset.UtcNow-boundary>TimeSpan.FromSeconds(20))sample=null;
   }catch{sample=null;}finally{usageProbeGate.Release();}
   lock(stateLock){
    if(disposed||version!=revision)return;
    if(started){
     // A delayed start response must not announce an account that has already ended.
     if(session.Ended!=default(DateTimeOffset))return;
     if(!session.InitialActive)session.Baseline=sample;
    }
    EmitUsageNotice(new UsageNotice{AccountId=session.Id,Name=session.Name,Started=started,AlreadyActive=started&&session.InitialActive,CurrentSample=sample,SampleBoundary=started?session.Began:session.Ended,CurrentQuota=UsageSessionTracker.Current(sample,started?session.Began:session.Ended),Detail=started?null:UsageSessionTracker.Summary(session,sample)},version);
   }
  }
  public void Start(){
   if(timer!=null||disposed)return;
   timer=new System.Threading.Timer(async o=>{try{await RefreshAsync(false);}catch{}},null,1000,Timeout.Infinite);
   if(!demoOnly)activityMonitor=new System.Threading.Timer(async o=>{
    try{if(Config.UsageNotifications)await RefreshActivityAsync().ConfigureAwait(false);}catch{}
    finally{if(!disposed&&activityMonitor!=null)try{activityMonitor.Change(Config.UsageNotifications?Math.Min(60000,5000*(1<<activityFailures)):Timeout.Infinite,Timeout.Infinite);}catch(ObjectDisposedException){}}
   },null,Config.UsageNotifications?1500:Timeout.Infinite,Timeout.Infinite);
  }
  public string ReadKey(){return demoOnly?"":Store.Key();}
  public static PetSnapshot Demo(){var now=DateTimeOffset.Now;return new PetSnapshot{IsDemo=true,Error="演示数据 · 未连接站点，请在设置中配置账号。",Accounts=new List<AccountQuota>{
    new AccountQuota{Id=1,Name="演示账号 A",FiveHour=new QuotaWindow{UsedPercent=82,ResetsAt=now.AddHours(2)},SevenDay=new QuotaWindow{UsedPercent=28,ResetsAt=now.AddDays(3)}},
    new AccountQuota{Id=2,Name="演示账号 B",FiveHour=new QuotaWindow{UsedPercent=13,ResetsAt=now.AddHours(4)},SevenDay=new QuotaWindow{UsedPercent=3,ResetsAt=now.AddDays(6)}},
    new AccountQuota{Id=3,Name="演示账号 C",CurrentConcurrency=1,Concurrency=10,ActivityUpdatedAt=DateTimeOffset.UtcNow,FiveHour=new QuotaWindow{UsedPercent=47,ResetsAt=now.AddHours(1)},SevenDay=new QuotaWindow{UsedPercent=61,ResetsAt=now.AddDays(2)}},
    new AccountQuota{Id=4,Name="演示账号 D",FiveHour=new QuotaWindow{UsedPercent=95,ResetsAt=now.AddMinutes(40)},SevenDay=new QuotaWindow{UsedPercent=74,ResetsAt=now.AddDays(5)}}}};}
  void Notify(){var h=Changed;if(h!=null)foreach(EventHandler subscriber in h.GetInvocationList())try{subscriber(this,EventArgs.Empty);}catch{}}
  public void UpdatePreferences(bool topmost,bool muted){lock(stateLock){Config.AlwaysOnTop=topmost;Config.Muted=muted;if(!demoOnly){Store.Save(Config,null);}}Notify();}
  public void ClearCredentials(){lock(stateLock){if(!demoOnly)Store.ClearKey();Interlocked.Increment(ref revision);usageTracker.Clear();Snapshot=Demo();Snapshot.Busy=IsRefreshing;tokenFailures=0;tokenRetryNotBefore=DateTimeOffset.MinValue;Tokens=demoOnly?TokenUsageSnapshot.Demo("7d",DateTime.UtcNow):TokenUsageSnapshot.Unavailable(Tokens==null?"7d":Tokens.Range,"凭据已清除，未查询 Token 统计。");}Notify();}
  public void SaveConfig(PetConfig config,string key){if(demoOnly)throw new ApiFailure("这是隔离演示启动，请正常双击 EXE 后再配置真实账号。");if(config==null)throw new ApiFailure("设置无效。");Sub2Client.NormalizeBase(config.BaseUrl);if(Double.IsNaN(config.PetSize)||Double.IsInfinity(config.PetSize))throw new ApiFailure("角色大小无效。");PetConfig.NormalizeAccounts(config);if(config.PanelAutoCloseSeconds!=0&&(config.PanelAutoCloseSeconds<5||config.PanelAutoCloseSeconds>3600))throw new ApiFailure("面板自动收起须为 0 或 5 ~ 3600 秒。");config.RefreshSeconds=Math.Max(60,Math.Min(3600,config.RefreshSeconds));config.PetSize=Math.Max(100,Math.Min(400,config.PetSize));lock(stateLock){Store.Save(config,key==null?null:key.Trim());Config=config;Interlocked.Increment(ref revision);usageTracker.Clear();failures=0;activityFailures=0;tokenFailures=0;tokenRetryNotBefore=DateTimeOffset.MinValue;Tokens=TokenUsageSnapshot.Unavailable(Tokens==null?"7d":Tokens.Range,"配置已保存，等待首次 Token 统计。");Snapshot=String.IsNullOrWhiteSpace(key??ReadKey())?Demo():new PetSnapshot{Error="配置已保存，等待首次查询。"};Snapshot.Busy=IsRefreshing;}Notify();if(timer!=null)timer.Change(100,Timeout.Infinite);if(activityMonitor!=null)activityMonitor.Change(Config.UsageNotifications?1000:Timeout.Infinite,Timeout.Infinite);}
  public Task<List<AccountChoice>> ListAccountsAsync(string baseUrl,string key){if(demoOnly)throw new ApiFailure("隔离演示启动不允许联网，请正常双击 EXE 后配置。");return new Sub2Client(baseUrl,key).ListAsync();}
  // 账号之间短暂间隔，降低对站点的突发压力；顺序请求（并发1）。
  public const int RequestGapMilliseconds=150;
  public async Task RefreshAsync(bool manual){if(disposed||!await gate.WaitAsync(0))return;int version=revision;try{
   if(demoOnly)return;string key;PetConfig cfg;lock(stateLock){version=revision;cfg=Config;key=ReadKey();}if(String.IsNullOrWhiteSpace(key)){if(!Snapshot.IsDemo){Snapshot=Demo();Notify();}return;}
   var targets=PetConfig.ResolveAccounts(cfg);
   if(targets.Count==0){lock(stateLock){if(version!=revision||disposed)return;Snapshot=new PetSnapshot{IsDemo=false,Accounts=new List<AccountQuota>(),LastSuccess=Snapshot.LastSuccess,Error=cfg!=null&&cfg.AccountIds!=null&&cfg.AccountIds.Length>0?"已保存的账号全部处于停用状态，未查询站点。":"尚未配置账号，请在设置中添加。"};}Notify();return;}
   Snapshot.Busy=true;Notify();var client=new Sub2Client(cfg.BaseUrl,key);var accounts=new List<AccountQuota>();var errors=new List<string>();bool success=true;bool anySuccess=false;
   for(int i=0;i<targets.Count;i++){if(version!=revision||disposed)return;if(i>0){await Task.Delay(RequestGapMilliseconds).ConfigureAwait(false);if(version!=revision||disposed)return;}int id=targets[i].Id;string name=targets[i].Name;try{var a=await QueryQuotaAsync(client,cfg,id,name).ConfigureAwait(false);var activity=Snapshot.IsDemo?null:Snapshot.Accounts.FirstOrDefault(x=>x.Id==id);if(activity!=null){a.CurrentConcurrency=activity.CurrentConcurrency;a.Concurrency=activity.Concurrency;a.ActivityUpdatedAt=activity.ActivityUpdatedAt;}if(!String.IsNullOrEmpty(a.Error)){success=false;errors.Add(name+"："+a.Error);}else anySuccess=true;accounts.Add(a);}catch(Exception ex){success=false;string msg=SafeError(ex);errors.Add(name+"："+msg);AccountQuota old=Snapshot.IsDemo?null:Snapshot.Accounts.FirstOrDefault(a=>a.Id==id);accounts.Add(new AccountQuota{Id=id,Name=name,FiveHour=old==null?new QuotaWindow():old.FiveHour,SevenDay=old==null?new QuotaWindow():old.SevenDay,Error="更新失败 · 旧数据或未知"});}}
   lock(stateLock){if(version!=revision||disposed)return;
   // 额度一轮可能很慢，提交时使用最新活动采样，避免回写过时并发状态。
   foreach(var a in accounts){var latest=Snapshot.IsDemo?null:Snapshot.Accounts.FirstOrDefault(x=>x.Id==a.Id);if(latest!=null){a.CurrentConcurrency=latest.CurrentConcurrency;a.Concurrency=latest.Concurrency;a.ActivityUpdatedAt=latest.ActivityUpdatedAt;}}
   Snapshot=new PetSnapshot{IsDemo=false,Accounts=accounts,LastSuccess=success?(DateTime?)DateTime.Now:Snapshot.LastSuccess,Error=errors.Count==0?null:String.Join("\n",errors)};failures=anySuccess?0:Math.Min(4,failures+1);foreach(var a in accounts)if(String.IsNullOrEmpty(a.Error)){if(!a.Stale&&!a.SamplingWarning){Check(a,"5h",a.FiveHour);Check(a,"7d",a.SevenDay);}}}Notify();
  }catch(Exception ex){lock(stateLock){if(version==revision){if(Snapshot.IsDemo)Snapshot=new PetSnapshot();Snapshot.Error=SafeError(ex);failures=Math.Min(4,failures+1);}}}finally{Snapshot.Busy=false;gate.Release();Notify();if(!disposed&&timer!=null){int seconds=Math.Max(60,Math.Min(3600,Config.RefreshSeconds));try{timer.Change(version!=revision?100:Math.Min(3600,seconds*(1<<failures))*1000,Timeout.Infinite);}catch(ObjectDisposedException){}}}}
  public static string SafeError(Exception ex){return ex is ApiFailure?ex.Message:"查询未完成，请检查连接和设置。";}
  void Check(AccountQuota account,string label,QuotaWindow window){if(window==null||!window.UsedPercent.HasValue||Config.Muted)return;int threshold=window.UsedPercent>=100?100:window.UsedPercent>=95?95:window.UsedPercent>=80?80:0;if(threshold==0)return;string cycle=window.ResetsAt.HasValue?window.ResetsAt.Value.ToUniversalTime().ToString("yyyyMMddHHmm"):"unknown";string scope=Sub2Client.NormalizeBase(Config.BaseUrl)+":";string k=scope+account.Id+":"+label+":"+cycle+":"+threshold;if(alerts.Add(k)){foreach(int t in new[]{80,95,100})if(t<threshold)alerts.Add(scope+account.Id+":"+label+":"+cycle+":"+t);alerts.RemoveWhere(item=>{var pieces=item.Split(':');DateTime expiry;return pieces.Length>2&&DateTime.TryParseExact(pieces[pieces.Length-2],"yyyyMMddHHmm",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out expiry)&&expiry<DateTime.UtcNow.AddDays(-1);});if(!demoOnly)Store.SaveAlerts(alerts);var h=AlertRaised;if(h!=null)foreach(EventHandler<AlertEventArgs> subscriber in h.GetInvocationList())try{subscriber(this,new AlertEventArgs{Text=account.Name+" 的 "+label+" 额度已用 "+window.UsedPercent.Value.ToString("0.#")+"%。"});}catch{}}}
  // Token 统计：只读 GET，按启用监测账号逐个读取站点 trend 聚合。汇总与柱图同源（TotalTokens 恒等于 Points 之和），
  // 未知绝不填 0；单飞防止重入，配置 revision 防止旧站点/旧凭据的响应覆盖新状态，失败后按次数退避。
  public async Task RefreshTokensAsync(string range){
   if(disposed)return;
   string canonical=TokenRanges.Normalize(range);
   if(canonical==null){lock(stateLock){if(!disposed)Tokens=TokenUsageSnapshot.Unavailable(range,"不支持的 Token 统计时间范围（仅 all/30d/7d/24h），未发送请求。");}Notify();return;}
   if(demoOnly){lock(stateLock){if(!disposed)Tokens=TokenUsageSnapshot.Demo(canonical,TokenClock().UtcDateTime);}Notify();return;}
   bool blocked;lock(stateLock){blocked=TokenClock()<tokenRetryNotBefore;}
   if(blocked)return;
   if(!await tokenGate.WaitAsync(0).ConfigureAwait(false))return;
   int version=-1;   // 在 try 之前声明：异常路径也只能用最初捕获的版本提交
   try{
    PetConfig cfg;
    lock(stateLock){version=revision;cfg=Config;}
    string key;
    try{key=ReadKey();}
    catch(ApiFailure ex){Commit(version,TokenUsageSnapshot.Unavailable(canonical,ex.Message),false);return;}
    if(String.IsNullOrWhiteSpace(key)){Commit(version,TokenUsageSnapshot.Unavailable(canonical,"请先在设置中填写管理员 Key；未发送请求。"),false);return;}
    var accounts=PetConfig.ResolveAccounts(cfg);
    if(accounts.Count==0){Commit(version,TokenUsageSnapshot.Unavailable(canonical,"已保存的账号全部处于停用状态，未查询站点。"),false);return;}
    if(accounts.Count>TokenRanges.MaxAccounts){Commit(version,TokenUsageSnapshot.Unavailable(canonical,"启用监测账号过多（"+accounts.Count.ToString(CultureInfo.InvariantCulture)+" > "+TokenRanges.MaxAccounts.ToString(CultureInfo.InvariantCulture)+"），为避免无界请求已停止统计；未发送请求。"),false);return;}
    var window=TokenRanges.Plan(canonical,TokenClock().UtcDateTime);
    Sub2Client client;
    try{client=new Sub2Client(cfg.BaseUrl,key);}
    catch(ApiFailure ex){Commit(version,TokenUsageSnapshot.Unavailable(canonical,ex.Message),false);return;}
    var source=new TokenUsageSource(client.GetAsync,null);
    var results=new List<TokenAccountResult>();
    using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(TokenTimeoutSeconds>0?TokenTimeoutSeconds:Math.Min(120,20*accounts.Count+20)))){
     for(int i=0;i<accounts.Count;i++){
      if(disposed||version!=revision)return;
      if(i>0){try{await Task.Delay(RequestGapMilliseconds,deadline.Token).ConfigureAwait(false);}catch(OperationCanceledException){break;}}
      if(disposed||version!=revision)return;
      try{results.Add(await source.FetchAsync(accounts[i].Id,accounts[i].Name,window,deadline.Token).ConfigureAwait(false));}
      catch(OperationCanceledException){
       if(!deadline.IsCancellationRequested)throw;
       // Preserve completed accounts when the total round deadline expires.
       results.Add(new TokenAccountResult{AccountId=accounts[i].Id,Name=accounts[i].Name,Error="本轮 Token 查询已超时，未取得该账号统计。"});
       break;
      }
     }
    }
    // 未返回的账号按失败计入，绝不当作 0。
    Commit(version,TokenUsageAggregator.Combine(results,window,DateTimeOffset.Now,accounts.Count),true);
   }catch(Exception ex){
    // 用最初捕获的 version 提交：期间若已切站/换凭据，这次异常也不得覆盖新配置的快照。
    if(version>=0)Commit(version,TokenUsageSnapshot.Unavailable(canonical,SafeError(ex)),true);
   }
   finally{tokenGate.Release();}
  }
  void Commit(int version,TokenUsageSnapshot snapshot,bool countsAsAttempt){
   bool changed=false;
   lock(stateLock){
    if(disposed||version!=revision)return;
    Tokens=snapshot;changed=true;
    if(countsAsAttempt&&snapshot!=null&&snapshot.IsAvailable){tokenFailures=0;tokenRetryNotBefore=DateTimeOffset.MinValue;}
    else if(countsAsAttempt){tokenFailures=Math.Min(4,tokenFailures+1);tokenRetryNotBefore=TokenClock().AddSeconds(5*(1<<(tokenFailures-1)));}
   }
   if(changed)Notify();
  }
  public void Dispose(){lock(stateLock){disposed=true;usageTracker.Clear();}if(timer!=null)timer.Dispose();if(activityMonitor!=null)activityMonitor.Dispose();}
 }
}
