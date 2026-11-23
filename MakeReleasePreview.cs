using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuotaPet;

// Real WPF screenshots and opening frames, backed exclusively by isolated fictional data.
class MakeReleasePreview {
 static void Invoke(object target,string name,params object[] args){target.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(target,args);}
 static object Field(object target,string name){return target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(target);}
 static void Pump(int milliseconds){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
 static void Save(FrameworkElement visual,string path){visual.UpdateLayout();var image=new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(visual.ActualWidth)),Math.Max(1,(int)Math.Ceiling(visual.ActualHeight)),96,96,PixelFormats.Pbgra32);image.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var stream=File.Create(path))png.Save(stream);}
 [STAThread]static int Main(){string temporary=Path.Combine(Path.GetTempPath(),"QuotaPetGridPreview-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temporary;
  try{
   Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);
   var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Directory.CreateDirectory("verification-v7.3/opening-frames");
   using(var controller=new PetController(true)){
    var accounts=controller.Snapshot.Accounts;var now=DateTimeOffset.UtcNow;
    string[] names={"GPT","GPT2","GPT3","GPT No limit"};double[] five={32,13,47,95},seven={18,3,61,74};
    for(int i=0;i<accounts.Count;i++){accounts[i].Name=names[i%4];accounts[i].CurrentConcurrency=i==2?1:0;accounts[i].ActivityUpdatedAt=now;accounts[i].FiveHour.UsedPercent=five[i%4];accounts[i].SevenDay.UsedPercent=seven[i%4];accounts[i].FiveHour.ResetsAt=now.AddHours(2+i);accounts[i].SevenDay.ResetsAt=now.AddDays(3+i);}
    controller.RefreshTokensAsync("7d").GetAwaiter().GetResult();controller.Config.PanelAutoCloseSeconds=0;
    var pet=new PetWindow(controller);pet.Show();Pump(200);((PetMotion)Field(pet,"_motion")).FollowCursor=false;
    Invoke(pet,"MovePetTo",550.0,820.0,new Rect(0,0,1440,1000),false);
    pet.OpenPanelForTest();for(int i=0;i<15;i++){Save(pet,"verification-v7.3/opening-frames/"+i.ToString("00")+".png");Pump(40);}Pump(120);
    var panel=(Border)Field(pet,"_bubble");var dashboard=(DashboardTokenCard)Field(pet,"_dashboard");
    Save(panel,"verification-v7.3/compact-four-accounts.png");Save(pet,"verification-v7.3/full-pet-and-panel.png");
    Console.WriteLine("Four-account panel: "+panel.ActualWidth+" x "+panel.ActualHeight);
    dashboard.ShowPane(true);Pump(100);Save(panel,"verification-v7.3/reset-tile.png");dashboard.ShowPane(false);
    accounts[3].FiveHour.UsedPercent=null;Invoke(pet,"ApplySnapshot",controller.Snapshot);Pump(100);Save(panel,"verification-v7.3/unknown-quota.png");
    for(int i=5;i<=8;i++)accounts.Add(new AccountQuota{Id=i,Name="GPT "+i,CurrentConcurrency=0,ActivityUpdatedAt=now,FiveHour=new QuotaWindow{UsedPercent=i*7,ResetsAt=now.AddHours(1)},SevenDay=new QuotaWindow{UsedPercent=i*3,ResetsAt=now.AddDays(4)}});
    Invoke(pet,"ApplySnapshot",controller.Snapshot);Pump(120);Save(panel,"verification-v7.3/eight-accounts.png");
    Console.WriteLine("Eight-account panel: "+panel.ActualWidth+" x "+panel.ActualHeight);
    Invoke(pet,"ShowPanel",false);pet.Close();
   }
   app.Shutdown();return 0;
  }catch(Exception error){Console.Error.WriteLine(error);return 1;}
  finally{Store.TestDirectory=null;if(Directory.Exists(temporary))try{Directory.Delete(temporary,true);}catch{}}
 }
}
