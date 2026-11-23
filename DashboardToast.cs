using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace QuotaPet {
 public partial class PetWindow {
  Window _noticeToast;
  void ShowNoticeToast(string title,string message){
   if(_shutdown||_controller.Config.Muted)return;
   if(_noticeToast!=null)_noticeToast.Close();
   var window=new Window{Title=title,Width=330,SizeToContent=SizeToContent.Height,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,ShowActivated=false,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,Topmost=true};PetTheme.Apply(window);
   var body=new DockPanel();var close=new Button{Content=PetDesign.Icon("close",12),Padding=new Thickness(6),Background=Brushes.Transparent,BorderThickness=new Thickness(0),ToolTip="关闭提醒",VerticalAlignment=VerticalAlignment.Top};close.Click+=delegate{window.Close();};DockPanel.SetDock(close,Dock.Right);body.Children.Add(close);
   var icon=PetDesign.Icon("bell",19);icon.Margin=new Thickness(0,2,12,0);icon.VerticalAlignment=VerticalAlignment.Top;DockPanel.SetDock(icon,Dock.Left);body.Children.Add(icon);
   var words=new StackPanel();words.Children.Add(new TextBlock{Text=title,FontSize=14,Foreground=PetTheme.Ink});words.Children.Add(new TextBlock{Text=message,ToolTip=message,MaxHeight=190,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.Wrap,FontSize=12,LineHeight=19,Foreground=PetTheme.Accent,Margin=new Thickness(0,8,0,0)});body.Children.Add(words);
   window.Content=new Border{Background=PetChrome.PanelBrush,BorderBrush=PetChrome.BorderBrush,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(18),Padding=new Thickness(18),Child=body};
   var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(8)};timeout.Tick+=delegate{timeout.Stop();window.Close();};window.Closed+=delegate{timeout.Stop();if(_noticeToast==window)_noticeToast=null;};window.Loaded+=delegate{var work=SystemParameters.WorkArea;window.Left=work.Right-window.ActualWidth-20;window.Top=work.Bottom-window.ActualHeight-20;timeout.Start();};_noticeToast=window;window.Show();
  }
 }
}
