using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuotaPet;

class QuotaSnapshotUITests {
 static int count;
 static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);count++;}
 static readonly int[] ids={1,2,8,9,10};static readonly string[] names={"GPT","GPT2","GPT3","GPTNL","Gemini"};
 static string Fixture(int id){var now=DateTimeOffset.UtcNow;double used=id==1?8:id==2?1:0;int week=id==1?50:id==2?48:id==8?35:24;bool old=id==8||id==9;return "{\"five_hour\":{\"utilization\":"+used+",\"resets_at\":\""+(id==9?now.AddMinutes(-25):now.AddHours(4)).ToString("o")+"\"}"+(id==10?"":",\"seven_day\":{\"utilization\":"+week+",\"resets_at\":\""+now.AddDays(2).ToString("o")+"\"}")+",\"updated_at\":\""+(old?now.AddMinutes(-35):now).ToString("o")+"\"}";}
 static DashboardAccountTile Tile(int id,string name,AccountQuota account){var tile=new DashboardAccountTile(id);tile.Update(name,"状态未知",false,account);tile.Measure(new Size(142,148));tile.Arrange(new Rect(0,0,142,148));return tile;}
 static void MainChecks(){
  var grid=new Grid{Background=DashboardTheme.Brush(DashboardTheme.CardBg),Margin=new Thickness(12)};for(int i=0;i<3;i++)grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(152)});for(int i=0;i<2;i++)grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(158)});
  var expectedFive=new[]{"92%","99%","100%","100%","100%"};var expectedSeven=new[]{"50%","52%","65%","76%","—"};
  for(int i=0;i<ids.Length;i++){
   var a=Sub2Client.ParseUsage(ids[i],names[i],Sub2Client.Unwrap(Fixture(ids[i])));var tile=Tile(ids[i],names[i],a);Check(tile.FiveText==expectedFive[i]&&tile.SevenText==expectedSeven[i],"both returned quota windows survive independent account parsing: "+names[i]);
   Check(tile.ReferenceBadgeVisible==(i==2||i==3),"only older or elapsed server snapshots have a visible reference badge: "+names[i]);
   Check(tile.ToolTip.ToString().Contains("采样时间"),"account tooltip exposes source timestamps: "+names[i]);
   tile.Margin=new Thickness(4);Grid.SetRow(tile,i/3);Grid.SetColumn(tile,i%3);grid.Children.Add(tile);
   if(i==4)Check(tile.ToolTip.ToString().Contains("未提供有效周额度"),"Gemini missing weekly quota is explained rather than inferred from five-hour quota");
  }
  var aOld=Sub2Client.ParseUsage(8,"old",Sub2Client.Unwrap(Fixture(8)));Check(aOld.Stale,"upstream stale flag remains intact for alert and consumption guards");
  Check(UsageSessionTracker.Current(aOld,DateTimeOffset.UtcNow).Contains("未知"),"old quota is not treated as a fresh usage-boundary sample");
  var oldSession=new UsageSession{Baseline=aOld,Began=DateTimeOffset.UtcNow.AddMinutes(-1),Ended=DateTimeOffset.UtcNow};Check(UsageSessionTracker.Summary(oldSession,aOld).Contains("采样不足"),"displaying reference values does not enable estimated consumption on stale data");
  aOld.Error="query failed";var failed=Tile(8,"failed",aOld);Check(failed.FiveText=="—"&&failed.SevenText=="—"&&!failed.ReferenceBadgeVisible,"query failures remain unknown, never presented as valid cached quotas");
  aOld.Error=null;failed.Update("disabled","已停用",true,aOld);Check(failed.FiveText=="—"&&failed.SevenText=="—","disabled accounts remain unknown");
  var missing=new AccountQuota{FiveHour=new QuotaWindow(),SevenDay=new QuotaWindow{UsedPercent=22}};var partial=Tile(22,"partial",missing);Check(partial.FiveText=="—"&&partial.SevenText=="78%","a missing window cannot erase a valid sibling window");
  foreach(double bad in new[]{Double.NaN,Double.PositiveInfinity,-1}){missing.FiveHour.UsedPercent=bad;partial.Update("invalid","状态未知",false,missing);Check(partial.FiveText=="—"&&partial.SevenText=="78%","invalid numeric data remains unknown without hiding a valid sibling");}
  var age=new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=25,UpdatedAt=DateTimeOffset.UtcNow.AddMinutes(-19)},SevenDay=new QuotaWindow()};var aging=Tile(23,"aging",age);Check(!aging.ReferenceBadgeVisible,"recent sampled quota does not show an old-sample warning");age.FiveHour.UpdatedAt=DateTimeOffset.UtcNow.AddMinutes(-21);aging.Tick();Check(aging.ReferenceBadgeVisible&&aging.FiveText=="75%","time updates add old-sample warnings without clearing valid quota values");
  var reset=new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=0,ResetsAt=DateTimeOffset.UtcNow.AddMinutes(-1)},SevenDay=new QuotaWindow{UsedPercent=24}};var resetTile=Tile(24,"reset",reset);Check(resetTile.FiveText=="100%"&&resetTile.SevenText=="76%"&&resetTile.FiveResetText=="等待重置更新"&&!resetTile.ReferenceBadgeVisible,"fresh explicit zero after reset is shown as full without a false old-sample warning");
  var note=new TextBlock{Text="旧采样：保留服务端最后一次数据\n悬停可见更新时间；非实时额度\n缺失周期保持未知",TextWrapping=TextWrapping.Wrap,FontSize=12,Foreground=PetTheme.Accent,Margin=new Thickness(12)};Grid.SetColumn(note,2);Grid.SetRow(note,1);grid.Children.Add(note);
  var window=new Window{Content=grid,Width=492,Height=380,WindowStyle=WindowStyle.None,ShowInTaskbar=false};window.Show();window.UpdateLayout();Directory.CreateDirectory("verification-v7.7.7");var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create("verification-v7.7.7/multi-account-snapshots.png"))encoder.Save(file);window.Close();
 }
 static async Task Integration(){
  var pick=new TcpListener(IPAddress.Loopback,0);pick.Start();int port=((IPEndPoint)pick.LocalEndpoint).Port;pick.Stop();string root="http://127.0.0.1:"+port;var paths=new List<string>();using(var listener=new HttpListener()){
   listener.Prefixes.Add(root+"/");listener.Start();var server=Task.Run(async()=>{try{while(listener.IsListening){var c=await listener.GetContextAsync();string path=c.Request.Url.AbsolutePath;paths.Add(path);string[] pieces=path.Split('/');int id=pieces.Length==7?Int32.Parse(pieces[5]):0;if(c.Request.HttpMethod!="GET"||c.Request.Headers["x-api-key"]!="mock-key"||!path.EndsWith("/usage")||Array.IndexOf(ids,id)<0){c.Response.StatusCode=404;}var bytes=Encoding.UTF8.GetBytes(id==0?"{}":Fixture(id));await c.Response.OutputStream.WriteAsync(bytes,0,bytes.Length);c.Response.Close();}}catch(HttpListenerException){if(listener.IsListening)throw;}catch(ObjectDisposedException){if(listener.IsListening)throw;}});
   try{using(var controller=new PetController()){controller.SaveConfig(new PetConfig{BaseUrl=root,AccountIds=ids,AccountNames=names,ActiveQuotaSampling=false},"mock-key");await controller.RefreshAsync(true);Check(paths.Count==5&&controller.Snapshot.Accounts.Count==5,"controller polls and retains all five monitored accounts");for(int i=0;i<ids.Length;i++){var a=controller.Snapshot.Accounts[i];Check(a.Id==ids[i]&&a.Error==null&&a.QuotaAvailable,"account refresh succeeds independently: "+names[i]);Check(QuotaPresentation.Remaining(a,a.FiveHour).HasValue,"valid returned five-hour quota remains displayable: "+names[i]);}Check(controller.Snapshot.Accounts[2].Stale&&controller.Snapshot.Accounts[3].Stale,"old server samples remain flagged rather than falsified as freshly updated");}}
   finally{listener.Stop();server.GetAwaiter().GetResult();}
  }
 }
 [STAThread] static void Main(){string temp=Path.Combine(Path.GetTempPath(),"QuotaSnapshotTests-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temp;try{Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};MainChecks();Integration().GetAwaiter().GetResult();app.Shutdown();Console.WriteLine("TOTAL QUOTA SNAPSHOT UI: "+count+" passed");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(temp))Directory.Delete(temp,true);}}
}
