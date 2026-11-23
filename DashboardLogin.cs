using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace QuotaPet {
 public partial class SettingsWindow {
  readonly ComboBox _authMode=new ComboBox();
  readonly TextBox _adminEmail=new TextBox();
  readonly PasswordBox _adminPassword=new PasswordBox();
  readonly TextBox _adminTotp=new TextBox();
  readonly PasswordBox _sessionImport=new PasswordBox();
  readonly Button _adminLoginButton=new Button{Content="登录并验证管理员身份"};
  readonly Button _importSessionButton=new Button{Content="验证网页登录会话"};
  readonly TextBlock _loginStatus=new TextBlock{TextWrapping=TextWrapping.Wrap};
  StackPanel _loginControls;
  string _draftSession,_pendingLoginToken;
  DateTimeOffset _pendingLoginAt;
  bool _loginClosed,_sessionReplacementPending;
  void BuildLoginControls(StackPanel connection){
   _authMode.Items.Add("管理员 API Key");_authMode.Items.Add("管理员登录（后台额度）");_authMode.SelectedIndex=0;
   FieldRow(connection,"连接方式",_authMode,"后台能显示额度、受限 Key 却返回 403 时，可使用管理员登录；此方式使用后台管理员权限。");
   _loginControls=new StackPanel();connection.Children.Add(_loginControls);
   FieldRow(_loginControls,"后台管理员邮箱",_adminEmail,null);FieldRow(_loginControls,"后台登录密码",_adminPassword,"仅用于本次登录，不保存密码。");
   FieldRow(_loginControls,"两步验证码（已开启时填写）",_adminTotp,"先登录；提示两步验证后，再填验证码并点击登录。");
   _adminLoginButton.Margin=new Thickness(0,6,0,8);_adminLoginButton.HorizontalAlignment=HorizontalAlignment.Left;_adminLoginButton.Click+=AdminLoginClick;_loginControls.Children.Add(_adminLoginButton);
   _loginStatus.FontSize=11;_loginStatus.Foreground=PetTheme.Accent;_loginControls.Children.Add(_loginStatus);
   var importBody=new StackPanel();FieldRow(importBody,"网页登录会话",_sessionImport,"适用于人机验证或单点登录。粘贴后台访问令牌，或包含 access_token / refresh_token 的 JSON；操作方法见 README。");
   _importSessionButton.Click+=ImportSessionClick;_importSessionButton.Margin=new Thickness(0,6,0,6);_importSessionButton.HorizontalAlignment=HorizontalAlignment.Left;importBody.Children.Add(_importSessionButton);
   _loginControls.Children.Add(new Expander{Header="使用已登录的后台网页会话",Content=importBody,Margin=new Thickness(0,12,0,0)});
   _authMode.SelectionChanged+=delegate{UpdateLoginMode();};_adminEmail.TextChanged+=delegate{_pendingLoginToken=null;_draftSession=null;_sessionReplacementPending=true;};
   Closed+=delegate{_loginClosed=true;_draftSession=null;_pendingLoginToken=null;_adminPassword.Clear();_sessionImport.Clear();};UpdateLoginMode();
  }
  void UpdateLoginMode(){
   if(_loginControls==null)return;bool login=_authMode.SelectedIndex==1;_loginControls.Visibility=login?Visibility.Visible:Visibility.Collapsed;
   var keyRow=_key.Parent as FrameworkElement;if(keyRow!=null)keyRow.Visibility=login?Visibility.Collapsed:Visibility.Visible;
  }
  void UpdateLoginBusy(bool busy){_adminLoginButton.IsEnabled=!busy;_importSessionButton.IsEnabled=!busy;_authMode.IsEnabled=!busy;_adminEmail.IsEnabled=!busy;_adminPassword.IsEnabled=!busy;_adminTotp.IsEnabled=!busy;_sessionImport.IsEnabled=!busy;}
  bool AllowLoginRequest(){
   if(_controller.IsIsolated){ShowProblem("隔离演示模式不允许登录真实站点，请正常启动桌宠后操作。");return false;}
   if(IsPlainHttp(_url.Text)&&_httpAgree.IsChecked!=true){ShowProblem("请先勾选同意 HTTP 明文传输风险；邮箱、密码与会话令牌会发送至所填站点。");return false;}return true;
  }
  async void AdminLoginClick(object sender,RoutedEventArgs e){
   if(_busy||!AllowLoginRequest())return;
   try{
    string root=Sub2Client.NormalizeBase(_url.Text);if(_pendingLoginToken!=null&&DateTimeOffset.UtcNow-_pendingLoginAt>TimeSpan.FromMinutes(5))_pendingLoginToken=null;
    _draftSession=null;_sessionReplacementPending=true;
    string password=_adminPassword.Password;_adminPassword.Clear();SetBusy(true,"正在验证管理员登录…");
    var result=await AdminLoginClient.LoginAsync(root,_adminEmail.Text,password,_pendingLoginToken,_adminTotp.Text);
    password=null;if(_loginClosed)return;if(Sub2Client.NormalizeBase(_url.Text)!=root){_pendingLoginToken=null;ShowProblem("站点已变更，已丢弃本次登录结果，请重新登录。");return;}
    if(result.NeedsTwoFactor){_pendingLoginToken=result.TemporaryToken;_pendingLoginAt=DateTimeOffset.UtcNow;_loginStatus.Text="请输入两步验证码，再点击登录。";_adminTotp.Focus();return;}
    AcceptSession(result.Session);_pendingLoginToken=null;_adminTotp.Clear();
   }catch(Exception ex){if(!_loginClosed)ShowProblem(PetController.SafeError(ex));}finally{if(!_loginClosed)SetBusy(false,null);}
  }
  async void ImportSessionClick(object sender,RoutedEventArgs e){
   if(_busy||!AllowLoginRequest())return;
   try{
    _draftSession=null;_sessionReplacementPending=true;
    string root=Sub2Client.NormalizeBase(_url.Text),text=_sessionImport.Password;_sessionImport.Clear();SetBusy(true,"正在验证网页登录会话…");
    var session=await AdminLoginClient.ImportAsync(root,text);text=null;if(_loginClosed)return;if(Sub2Client.NormalizeBase(_url.Text)!=root){ShowProblem("站点已变更，已丢弃导入结果，请重新验证。");return;}AcceptSession(session);
   }catch(Exception ex){if(!_loginClosed)ShowProblem(PetController.SafeError(ex));}finally{if(!_loginClosed)SetBusy(false,null);}
  }
  void AcceptSession(AdminSessionCredential session){_draftSession=session.Encode();_sessionReplacementPending=false;_loginStatus.Text="管理员身份已验证。点击“保存更改”后开始查询；会话令牌使用 Windows 加密保存。";_message.Text="登录成功，可查询候选账号或保存更改。";}
  string SessionForTransfer(out string problem){
   problem=null;if(_sessionReplacementPending||!String.IsNullOrEmpty(_sessionImport.Password)){problem="本次管理员登录或会话导入尚未验证，请完成验证后再保存。";return null;}string encoded=_draftSession;
   try{
    if(String.IsNullOrEmpty(encoded)&&_keyPresent)encoded=_controller.ReadKey();
    if(!AdminSessionCredential.IsSession(encoded)){problem="请先登录管理员账号，或验证已登录的后台网页会话。";return null;}
    var session=AdminSessionCredential.Decode(encoded);if(session.Site!=Sub2Client.NormalizeBase(_url.Text)){problem="管理员会话与当前站点不匹配，请重新登录目标站点。";return null;}return encoded;
   }catch(Exception ex){problem=PetController.SafeError(ex);return null;}
  }
 }
}
