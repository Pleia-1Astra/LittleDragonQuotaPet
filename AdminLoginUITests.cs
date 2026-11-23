using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuotaPet;

class AdminLoginUITests {
 static int checks;
 static void Check(bool value,string label){if(!value)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);checks++;}
 static T Field<T>(object value,string name){return (T)value.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(value);}
 static object Call(object value,string name,params object[] args){return value.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(value,args);}
 static string Transfer(SettingsWindow view,out string problem){object[] args={null};string result=(string)Call(view,"KeyForTransfer",args);problem=(string)args[0];return result;}
 [STAThread] static void Main(){
  string directory=Path.Combine(Path.GetTempPath(),"QuotaPetAdminUI-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=directory;
  try{
   Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);
   var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var config=new PetConfig{BaseUrl="http://127.0.0.1:1",AccountIds=new[]{1},AccountNames=new[]{"测试账号"}};Store.Save(config,"original-mock-key");
   var session=new AdminSessionCredential{Site=Sub2Client.NormalizeBase(config.BaseUrl),SessionId=Guid.NewGuid().ToString("N"),AccessToken="mock-access",RefreshToken="mock-refresh",ExpiresAt=DateTimeOffset.UtcNow.AddHours(1)};
   using(var controller=new PetController()){
    var view=new SettingsWindow(controller,null);view.Show();view.UpdateLayout();var mode=Field<ComboBox>(view,"_authMode");
    Check(mode.SelectedIndex==0,"legacy API-key settings remain the default");mode.SelectedIndex=1;view.UpdateLayout();
    Check(Field<StackPanel>(view,"_loginControls").Visibility==Visibility.Visible&&((FrameworkElement)Field<PasswordBox>(view,"_key").Parent).Visibility==Visibility.Collapsed,"administrator mode shows login fields and hides API-key entry");
    string problem;Check(Transfer(view,out problem)==null&&problem.Contains("登录"),"switching mode cannot accidentally send a saved API key as a session");
    view.GetType().GetField("_draftSession",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(view,session.Encode());Check(Transfer(view,out problem)==session.Encode(),"verified draft session is available for account queries before save");
    Check(Store.Key()=="original-mock-key","login draft does not replace persisted credentials before Save");
    var url=Field<TextBox>(view,"_url");url.Text="http://127.0.0.1:2";Check(Transfer(view,out problem)==null&&problem.Contains("站点"),"changing site prevents transmitting the draft session to another site");url.Text=config.BaseUrl;
    Call(view,"SetBusy",true,null);Check(!Field<Button>(view,"_adminLoginButton").IsEnabled&&!Field<Button>(view,"_importSessionButton").IsEnabled&&!mode.IsEnabled,"busy state prevents duplicate login or mode changes");Call(view,"SetBusy",false,null);
    Field<TextBox>(view,"_adminEmail").Text="admin@example.test";Call(view,"AdminLoginClick",null,new RoutedEventArgs());Check(Field<TextBlock>(view,"_message").Text.Contains("HTTP"),"native login requires explicit HTTP transport consent");
    Directory.CreateDirectory("verification-v7.7.5");view.UpdateLayout();var image=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);image.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var output=File.Create("verification-v7.7.5/admin-login-settings.png"))encoder.Save(output);
    view.Close();Check(Store.Key()=="original-mock-key","closing settings cancels the draft without changing the saved Key");Check(Field<PasswordBox>(view,"_adminPassword").Password.Length==0,"closing settings clears the password field");
   }
   Store.Save(config,session.Encode());using(var controller=new PetController()){
    var view=new SettingsWindow(controller,null);view.Show();view.UpdateLayout();var mode=Field<ComboBox>(view,"_authMode");string problem;
    Check(mode.SelectedIndex==1&&Field<PasswordBox>(view,"_key").Password=="","saved session restores login mode without revealing tokens");
    Check(Transfer(view,out problem)==session.Encode(),"saved administrator session can be retained without entering the password again");
    Field<TextBox>(view,"_adminEmail").Text="different@example.test";Check(Transfer(view,out problem)==null&&problem.Contains("验证"),"an unverified replacement login cannot silently reuse the previous administrator identity");
    mode.SelectedIndex=0;Check(Transfer(view,out problem)==null,"API-key mode cannot send an encoded session through x-api-key");Field<PasswordBox>(view,"_key").Password="new-mock-key";Check(Transfer(view,out problem)=="new-mock-key","user can explicitly switch back to a new API key");
    Call(view,"ClearKeyClick",null,new RoutedEventArgs());Check(Store.Key()==""&&Field<PasswordBox>(view,"_key").Password=="","Clear credentials removes the stored session and visible Key");view.Close();
   }
   using(var demo=new PetController(true)){var view=new SettingsWindow(demo,null);Field<ComboBox>(view,"_authMode").SelectedIndex=1;Call(view,"AdminLoginClick",null,new RoutedEventArgs());Check(Field<TextBlock>(view,"_message").Text.Contains("隔离演示"),"isolated preview blocks real administrator login");view.Close();}
   app.Shutdown();Console.WriteLine("TOTAL ADMIN LOGIN UI: "+checks+" passed");
  }catch(Exception error){Console.WriteLine(error);Environment.ExitCode=1;}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(directory))Directory.Delete(directory,true);}
 }
}
