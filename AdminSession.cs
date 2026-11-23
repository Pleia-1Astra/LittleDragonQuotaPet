using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuotaPet {
 public sealed class AdminSessionCredential {
  const string Prefix="admin-session:";
  public string Site {get;set;} public string SessionId {get;set;} public string AccessToken {get;set;} public string RefreshToken {get;set;} public long ExpiresUnixSeconds {get;set;}
  [ScriptIgnore] public DateTimeOffset ExpiresAt {get{return new DateTimeOffset(1970,1,1,0,0,0,TimeSpan.Zero).AddSeconds(ExpiresUnixSeconds);}set{ExpiresUnixSeconds=(long)(value.ToUniversalTime()-new DateTimeOffset(1970,1,1,0,0,0,TimeSpan.Zero)).TotalSeconds;}}
  public static bool IsSession(string value){return value!=null&&value.StartsWith(Prefix,StringComparison.Ordinal);}
  public string Encode(){return Prefix+Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)));}
  public static AdminSessionCredential Decode(string value){
   try{if(!IsSession(value)||value.Length>196608)throw new Exception();var s=new JavaScriptSerializer().Deserialize<AdminSessionCredential>(Encoding.UTF8.GetString(Convert.FromBase64String(value.Substring(Prefix.Length))));Guid id;
    if(s==null||!Guid.TryParse(s.SessionId,out id)||s.ExpiresUnixSeconds<0||s.ExpiresUnixSeconds>253402300799||!ValidToken(s.AccessToken)||(!String.IsNullOrEmpty(s.RefreshToken)&&!ValidToken(s.RefreshToken)))throw new Exception();s.Site=Sub2Client.NormalizeBase(s.Site);return s;
   }catch{throw new ApiFailure("管理员登录会话无效，请重新登录。未发送凭据。");}
  }
  internal static bool ValidToken(string value){if(String.IsNullOrWhiteSpace(value)||value.Length>65536)return false;foreach(char ch in value)if(Char.IsWhiteSpace(ch)||Char.IsControl(ch))return false;return true;}
  internal static DateTimeOffset TokenExpiry(string token){
   try{var pieces=token.Split('.');if(pieces.Length==3){string payload=pieces[1].Replace('-','+').Replace('_','/');payload=payload.PadRight((payload.Length+3)/4*4,'=');var obj=new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(Convert.FromBase64String(payload))) as Dictionary<string,object>;double seconds;if(Double.TryParse(Sub2Client.Text(obj,"exp"),NumberStyles.Float,CultureInfo.InvariantCulture,out seconds)&&seconds>0&&seconds<253402300799)return new DateTimeOffset(1970,1,1,0,0,0,TimeSpan.Zero).AddSeconds(seconds);}}catch{}
   return DateTimeOffset.UtcNow.AddMinutes(10);
  }
 }
 public sealed class AdminLoginResult {public string TemporaryToken {get;set;} public AdminSessionCredential Session {get;set;} public bool NeedsTwoFactor {get{return !String.IsNullOrEmpty(TemporaryToken);}}}
 public static class AdminLoginClient {
  public static async Task<AdminLoginResult> LoginAsync(string site,string email,string password,string temporaryToken,string totp){
   string root=Sub2Client.NormalizeBase(site);Dictionary<string,object> data;
   if(!String.IsNullOrEmpty(temporaryToken)){
    if(String.IsNullOrWhiteSpace(totp))throw new ApiFailure("请填写管理员账号的两步验证码。");
    data=await RequestAsync(root,"/auth/login/2fa",new Dictionary<string,object>{{"temp_token",temporaryToken},{"totp_code",totp.Trim()}},null).ConfigureAwait(false);
   }else{
    if(String.IsNullOrWhiteSpace(email)||String.IsNullOrEmpty(password))throw new ApiFailure("请填写后台管理员邮箱与密码。");
    data=await RequestAsync(root,"/auth/login",new Dictionary<string,object>{{"email",email.Trim()},{"password",password}},null).ConfigureAwait(false);
   }
   if(String.Equals(Sub2Client.Text(data,"requires_2fa"),"True",StringComparison.OrdinalIgnoreCase)){
    string pending=Sub2Client.Text(data,"temp_token");if(String.IsNullOrEmpty(pending))throw new ApiFailure("登录接口缺少两步验证凭据，请改用网页登录会话。");return new AdminLoginResult{TemporaryToken=pending};
   }
   RequireAdmin(Sub2Client.Map(data,"user"));return new AdminLoginResult{Session=ParseSession(root,data,null)};
  }
  static void RequireAdmin(Dictionary<string,object> profile){if(!String.Equals(Sub2Client.Text(profile,"role"),"admin",StringComparison.OrdinalIgnoreCase))throw new ApiFailure("该登录会话不是管理员账号，无法读取后台账号额度。");}
  internal static AdminSessionCredential ParseSession(string root,Dictionary<string,object> data,AdminSessionCredential previous){
   string access=Sub2Client.Text(data,"access_token"),refresh=Sub2Client.Text(data,"refresh_token");
   if(!AdminSessionCredential.ValidToken(access))throw new ApiFailure("登录接口没有返回有效访问令牌，请重新登录。");
   if(String.IsNullOrEmpty(refresh)&&previous!=null)refresh=previous.RefreshToken;
   if(!String.IsNullOrEmpty(refresh)&&!AdminSessionCredential.ValidToken(refresh))throw new ApiFailure("登录接口返回的刷新令牌无效。");
   var expiry=AdminSessionCredential.TokenExpiry(access);double lifetime;
   if(Double.TryParse(Sub2Client.Text(data,"expires_in"),NumberStyles.Float,CultureInfo.InvariantCulture,out lifetime)&&lifetime>0&&lifetime<=31536000)expiry=DateTimeOffset.UtcNow.AddSeconds(lifetime);
   return new AdminSessionCredential{Site=root,SessionId=previous==null?Guid.NewGuid().ToString("N"):previous.SessionId,AccessToken=access,RefreshToken=refresh,ExpiresAt=expiry};
  }
  public static async Task<AdminSessionCredential> ImportAsync(string site,string text){
   string root=Sub2Client.NormalizeBase(site),access=(text??"").Trim(),refresh=null;
   if(access.StartsWith("{",StringComparison.Ordinal)){
    Dictionary<string,object> obj;try{if(access.Length>196608)throw new Exception();obj=new JavaScriptSerializer().DeserializeObject(access) as Dictionary<string,object>;}catch{throw new ApiFailure("网页登录会话不是有效 JSON。");}
    access=Sub2Client.Text(obj,"access_token");refresh=Sub2Client.Text(obj,"refresh_token");
   }
   if(!AdminSessionCredential.ValidToken(access)||(!String.IsNullOrEmpty(refresh)&&!AdminSessionCredential.ValidToken(refresh)))throw new ApiFailure("请粘贴有效的后台访问令牌，或包含 access_token 的会话 JSON。");
   var profile=await RequestAsync(root,"/auth/me",null,access).ConfigureAwait(false);RequireAdmin(profile);
   return new AdminSessionCredential{Site=root,SessionId=Guid.NewGuid().ToString("N"),AccessToken=access,RefreshToken=refresh,ExpiresAt=AdminSessionCredential.TokenExpiry(access)};
  }
  internal static async Task<Dictionary<string,object>> RequestAsync(string root,string path,Dictionary<string,object> body,string bearer){
   var request=(HttpWebRequest)WebRequest.Create(root+path);request.Method=body==null?"GET":"POST";request.AllowAutoRedirect=false;request.Proxy=null;request.Accept="application/json";request.Timeout=20000;request.ReadWriteTimeout=20000;
   if(bearer!=null)request.Headers["Authorization"]="Bearer "+bearer;
   using(var deadline=new CancellationTokenSource(20000))using(deadline.Token.Register(()=>request.Abort())){
    try{
     if(body!=null){var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body));request.ContentType="application/json";request.ContentLength=bytes.Length;using(var stream=await request.GetRequestStreamAsync().ConfigureAwait(false))await stream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);}
     using(var response=(HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false)){
      if((int)response.StatusCode>=300)throw new ApiFailure("登录接口发生重定向，已停止发送凭据，请核对站点地址。");
      if(response.ContentLength>2097152)throw new ApiFailure("登录接口响应过大。");
      using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){var buffer=new char[4096];var text=new StringBuilder();int count;while((count=await reader.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))>0){text.Append(buffer,0,count);if(text.Length>2097152)throw new ApiFailure("登录接口响应过大。");}return Sub2Client.Unwrap(text.ToString());}
     }
    }catch(WebException ex){using(var response=ex.Response as HttpWebResponse){if(response!=null){int code=(int)response.StatusCode;if(code==400||code==401||code==403)throw new ApiFailure(path=="/auth/refresh"?"管理员登录会话已失效或被撤销，请在设置中重新登录。":"登录验证未通过（"+code+"）。请核对邮箱、密码或验证码；需要网页人机验证/单点登录时，请使用“导入网页登录会话”。",code);if(code==429)throw new ApiFailure("登录或会话刷新过于频繁，请稍后再试。",code);throw new ApiFailure("登录接口暂时不可用（HTTP "+code+"）。",code);}throw new ApiFailure("登录请求连接失败或超时，请稍后重试。");}}
   }
  }
 }
 public static class AdminSessionAuth {
  static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
  static readonly Dictionary<string,AdminSessionCredential> sessions=new Dictionary<string,AdminSessionCredential>();
  public static async Task<string> AccessAsync(string root,string encoded){
   var original=AdminSessionCredential.Decode(encoded);if(original.Site!=root)throw new ApiFailure("登录会话与站点不匹配，请重新登录目标站点。未发送凭据。");
   await gate.WaitAsync().ConfigureAwait(false);
   try{
    string identity=root+"\n"+original.SessionId;AdminSessionCredential current;if(!sessions.TryGetValue(identity,out current))current=original;
    if(current.ExpiresAt<=DateTimeOffset.UtcNow.AddSeconds(45)){
     if(String.IsNullOrEmpty(current.RefreshToken))throw new ApiFailure("管理员登录会话已到期，请在设置中重新登录或导入含刷新令牌的网页登录会话。");
     var data=await AdminLoginClient.RequestAsync(root,"/auth/refresh",new Dictionary<string,object>{{"refresh_token",current.RefreshToken}},null).ConfigureAwait(false);
     var updated=AdminLoginClient.ParseSession(root,data,current);if(updated.ExpiresAt<=DateTimeOffset.UtcNow)throw new ApiFailure("服务端返回的登录会话已过期，请重新登录。");
     current=updated;
     // Only replace the same explicitly saved session. A delayed refresh cannot restore a signed-out or replaced account.
     Store.TryUpdateSession(root,current.SessionId,current.Encode());
    }
    if(sessions.Count>=16&&!sessions.ContainsKey(identity))sessions.Clear();sessions[identity]=current;return current.AccessToken;
   }finally{gate.Release();}
  }
 }
}
