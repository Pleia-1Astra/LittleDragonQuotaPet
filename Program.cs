using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly:System.Reflection.AssemblyVersion("7.7.7.0")]
[assembly:System.Reflection.AssemblyFileVersion("7.7.7.0")]
namespace QuotaPet {
 public static class Program {
  [STAThread] public static int Main(string[] args){
   bool smoke=Array.IndexOf(args,"--smoke-test")>=0;bool preview=Array.IndexOf(args,"--preview")>=0;bool demo=smoke||preview||Array.IndexOf(args,"--demo")>=0;bool created;
   using(var mutex=new Mutex(true,smoke?"Local\\LittleDragonQuotaPetSmoke":preview?"Local\\LittleDragonQuotaPetPreview":"Local\\LittleDragonQuotaPet",out created)){
    if(!created){if(Array.IndexOf(args,"--startup")<0)PetChrome.ShowMessage(null,"小龙娘额度桌宠已经运行，请检查系统托盘。","小龙娘额度桌宠");return 0;}
    try {ServiceSetup();using(var controller=new PetController(demo)){
     var app=new Application();app.ShutdownMode=ShutdownMode.OnMainWindowClose;var window=new PetWindow(controller,Array.IndexOf(args,"--startup")>=0,null);app.MainWindow=window;
     if(preview)window.Loaded+=(s,e)=>{controller.Config.PanelAutoCloseSeconds=0;window.OpenPanelForTest();};
     if(smoke){window.Loaded+=(s,e)=>{var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};timer.Tick+=(ss,ee)=>{timer.Stop();try{window.OpenPanelForTest();window.UpdateLayout();var bmp=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);bmp.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preview.png")))encoder.Save(stream);}catch(Exception ex){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"smoke-error.txt"),ex.ToString());Environment.ExitCode=1;}app.Shutdown();};timer.Start();};}else if(!demo)controller.Start();
     app.Run(window);return Environment.ExitCode;
    }}catch(Exception ex){if(smoke){try{File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"smoke-error.txt"),ex.ToString());}catch{}}else {string message="程序无法启动（"+ex.GetType().Name+"）。请确认 pet.png 与 EXE 位于同一目录，且 Windows 已启用 .NET Framework 4.8。";try{PetChrome.ShowMessage(null,message,"启动失败");}catch{MessageBox.Show(message,"启动失败");}}return 1;}
   }
  }
  static void ServiceSetup(){if(String.IsNullOrEmpty(Environment.GetEnvironmentVariable("windir")))Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);System.Net.ServicePointManager.SecurityProtocol=(System.Net.SecurityProtocolType)3072;}
 }
}
