using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using QuotaPet;

class AdminSessionTests {
 static int count;
 static void Check(bool value,string label){if(!value)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);count++;}
 static async Task Fails(Func<Task> action,string label){try{await action();}catch(ApiFailure e){Check(!e.Message.Contains("test-only-secret")&&!e.Message.Contains("refresh-one")&&!e.Message.Contains("access-one"),label);return;}throw new Exception("Expected failure: "+label);}
 sealed class Mock:IDisposable {
  readonly HttpListener listener=new HttpListener();readonly Task worker;public readonly string Root;
  public int Refreshes,UsageRequests,Requests,Unexpected,Redirects;public bool HeadersSafe=true,ValidPost=true;
  public Mock(){var pick=new TcpListener(IPAddress.Loopback,0);pick.Start();int port=((IPEndPoint)pick.LocalEndpoint).Port;pick.Stop();Root="http://127.0.0.1:"+port;listener.Prefixes.Add(Root+"/");listener.Start();worker=Task.Run(async()=>{
   try{while(listener.IsListening){var c=await listener.GetContextAsync();Requests++;string path=c.Request.Url.AbsolutePath,body="{}",authorization=c.Request.Headers["Authorization"];HeadersSafe&=c.Request.Headers["x-api-key"]==null;
    Dictionary<string,object> input=null;if(c.Request.HttpMethod=="POST"){using(var reader=new StreamReader(c.Request.InputStream))input=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await reader.ReadToEndAsync());ValidPost&=c.Request.ContentType=="application/json"&&authorization==null;}
    if(path=="/api/v1/auth/login"){
     if(Sub2Client.Text(input,"email")=="mfa@example.test")body="{\"requires_2fa\":true,\"temp_token\":\"pending-only\"}";
     else if(Sub2Client.Text(input,"email")=="redirect@example.test"){c.Response.StatusCode=302;c.Response.RedirectLocation=Root+"/must-not-follow";}
     else {ValidPost&=Sub2Client.Text(input,"password")=="test-only-secret";body=Session("access-one","refresh-one",Sub2Client.Text(input,"email")=="user@example.test"?"user":"admin");}
    }else if(path=="/api/v1/auth/login/2fa"){ValidPost&=Sub2Client.Text(input,"temp_token")=="pending-only"&&Sub2Client.Text(input,"totp_code")=="123456";body=Session("access-one","refresh-one","admin");}
    else if(path=="/api/v1/auth/refresh"){Refreshes++;if(Sub2Client.Text(input,"refresh_token")=="invalid-refresh")c.Response.StatusCode=401;else{ValidPost&=Sub2Client.Text(input,"refresh_token")=="refresh-one";body=Session("access-renewed","refresh-rotated","admin");}}
    else if(path=="/api/v1/auth/me"){HeadersSafe&=c.Request.HttpMethod=="GET";body=authorization=="Bearer user-session"?"{\"role\":\"user\"}":"{\"role\":\"admin\"}";}
    else if(path=="/api/v1/admin/accounts/1/usage"){UsageRequests++;HeadersSafe&=c.Request.HttpMethod=="GET"&&(authorization=="Bearer access-one"||authorization=="Bearer access-renewed");body="{\"five_hour\":{\"utilization\":10},\"seven_day\":{\"utilization\":75}}";}
    else if(path=="/must-not-follow"){Redirects++;}else{Unexpected++;c.Response.StatusCode=500;}
    var bytes=Encoding.UTF8.GetBytes(body);c.Response.ContentType="application/json";await c.Response.OutputStream.WriteAsync(bytes,0,bytes.Length);c.Response.Close();
   }}catch(HttpListenerException){if(listener.IsListening)throw;}catch(ObjectDisposedException){if(listener.IsListening)throw;}
  });}
  static string Session(string access,string refresh,string role){return "{\"access_token\":\""+access+"\",\"refresh_token\":\""+refresh+"\",\"expires_in\":3600,\"user\":{\"role\":\""+role+"\"}}";}
  public void Dispose(){listener.Stop();listener.Close();worker.GetAwaiter().GetResult();}
 }
 static async Task Run(){
  string directory=Path.Combine(Path.GetTempPath(),"QuotaPetAdminSession-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=directory;
  try{using(var mock=new Mock()){
   var login=await AdminLoginClient.LoginAsync(mock.Root,"admin@example.test","test-only-secret",null,null);Check(login.Session!=null&&!login.NeedsTwoFactor,"native login accepts a verified administrator profile");
   var session=login.Session;var encoded=session.Encode();var decoded=AdminSessionCredential.Decode(encoded);Check(decoded.AccessToken==session.AccessToken&&decoded.RefreshToken==session.RefreshToken&&decoded.ExpiresAt> DateTimeOffset.UtcNow.AddMinutes(50),"session encoding roundtrip retains refresh token and expiry");
   var quota=await new Sub2Client(mock.Root,encoded).UsageAsync(1,"A");Check(quota.FiveHour.UsedPercent==10&&quota.SevenDay.UsedPercent==75&&!quota.RestrictedScope,"administrator session reads real 5h and 7d quotas");
   var mfa=await AdminLoginClient.LoginAsync(mock.Root,"mfa@example.test","test-only-secret",null,null);Check(mfa.NeedsTwoFactor&&mfa.Session==null,"two-step challenge is not mistaken for a successful login");
   var complete=await AdminLoginClient.LoginAsync(mock.Root,"mfa@example.test",null,mfa.TemporaryToken,"123456");Check(complete.Session!=null,"two-step completion uses the temporary token and code");
   await Fails(async()=>{await AdminLoginClient.LoginAsync(mock.Root,"user@example.test","test-only-secret",null,null);},"non-admin native login is rejected");
   await Fails(async()=>{await AdminLoginClient.LoginAsync(mock.Root,"redirect@example.test","test-only-secret",null,null);},"login redirects are blocked without forwarding passwords");Check(mock.Redirects==0,"redirect target receives no credentials");
   var imported=await AdminLoginClient.ImportAsync(mock.Root,"{\"access_token\":\"browser-access\",\"refresh_token\":\"browser-refresh\"}");Check(imported.AccessToken=="browser-access"&&imported.RefreshToken=="browser-refresh","browser session import verifies admin profile and retains optional refresh token");
   await Fails(async()=>{await AdminLoginClient.ImportAsync(mock.Root,"user-session");},"non-admin browser session is rejected");
   int requests=mock.Requests;await Fails(async()=>{await AdminLoginClient.ImportAsync(mock.Root,"a\r\nb");},"header injection in an imported token is rejected");Check(mock.Requests==requests,"invalid imported token is rejected before network access");
   var expired=new AdminSessionCredential{Site=Sub2Client.NormalizeBase(mock.Root),SessionId=Guid.NewGuid().ToString("N"),AccessToken="expired-access",RefreshToken="refresh-one",ExpiresAt=DateTimeOffset.UtcNow.AddMinutes(-1)};
   Store.Save(new PetConfig{BaseUrl=mock.Root,AccountIds=new[]{1}},expired.Encode());
   var first=new Sub2Client(mock.Root,expired.Encode());var second=new Sub2Client(mock.Root,expired.Encode());var parallel=await Task.WhenAll(first.UsageAsync(1,"A"),second.UsageAsync(1,"A"));Check(mock.Refreshes==1&&parallel[0].QuotaAvailable&&parallel[1].QuotaAvailable,"concurrent quota requests share one refresh and use the renewed access token");
   var saved=AdminSessionCredential.Decode(Store.Key());Check(saved.AccessToken=="access-renewed"&&saved.RefreshToken=="refresh-rotated"&&saved.SessionId==expired.SessionId,"rotated session tokens are persisted in the matching saved session");
   Check(!File.ReadAllText(Path.Combine(directory,"settings.json")).Contains("access-renewed")&&!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(directory,"credential.bin"))).Contains("refresh-rotated"),"tokens stay out of plaintext settings and credentials use Windows encryption");
   Store.ClearKey();Check(!Store.TryUpdateSession(expired.Site,expired.SessionId,saved.Encode())&&Store.Key()=="","late refresh cannot recreate credentials after sign-out");
   Store.Save(new PetConfig{BaseUrl=mock.Root,AccountIds=new[]{1}},session.Encode());Check(!Store.TryUpdateSession(expired.Site,expired.SessionId,saved.Encode())&&AdminSessionCredential.Decode(Store.Key()).SessionId==session.SessionId,"late refresh cannot overwrite a different login session");
   requests=mock.Requests;await Fails(async()=>{await new Sub2Client("http://127.0.0.1:1",encoded).UsageAsync(1,"other site");},"session cannot be sent to a different site");Check(mock.Requests==requests,"site binding is checked before sending any request");
   var noRefresh=new AdminSessionCredential{Site=expired.Site,SessionId=Guid.NewGuid().ToString("N"),AccessToken="expired",ExpiresAt=DateTimeOffset.UtcNow.AddMinutes(-1)};
   await Fails(async()=>{await new Sub2Client(mock.Root,noRefresh.Encode()).UsageAsync(1,"expired");},"expired access-only session asks for login instead of fabricating quota");
   var revoked=new AdminSessionCredential{Site=expired.Site,SessionId=Guid.NewGuid().ToString("N"),AccessToken="expired",RefreshToken="invalid-refresh",ExpiresAt=DateTimeOffset.UtcNow.AddMinutes(-1)};
   await Fails(async()=>{await new Sub2Client(mock.Root,revoked.Encode()).UsageAsync(1,"revoked");},"revoked refresh token is reported without exposing token contents");
   Check(mock.HeadersSafe&&mock.ValidPost&&mock.Unexpected==0,"login and refresh use only auth POSTs; quota requests use only Bearer and never x-api-key");
  }}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(directory))Directory.Delete(directory,true);}
 }
 static void Main(){try{var task=Run();if(!task.Wait(TimeSpan.FromSeconds(40)))throw new Exception("Test deadline exceeded");task.GetAwaiter().GetResult();Console.WriteLine("TOTAL ADMIN SESSION: "+count+" passed");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
}
