using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace QuotaPet {
 public partial class PetWindow {
  ResetReminderService _resetService;
  ResetSnapshot _resetSnapshot;
  DispatcherTimer _resetClock;
  Button _resetBar;
  TextBlock _resetTitle,_resetSubtitle,_resetIndicator;
  Window _resetDialog;
  TextBox _resetDetails,_resetDiagnostics;
  string _resetDisplayMinute;

  FrameworkElement BuildResetReminderBar() {
   var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   var words=new StackPanel();
   _resetTitle=new TextBlock{FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=PetTheme.Accent,Text="Codex 重置提醒",TextTrimming=TextTrimming.CharacterEllipsis};
   _resetSubtitle=new TextBlock{FontSize=11,Margin=new Thickness(0,3,0,0),Foreground=PetTheme.Ink,Text="等待检查公开公告",TextTrimming=TextTrimming.CharacterEllipsis};
   words.Children.Add(_resetTitle);words.Children.Add(_resetSubtitle);grid.Children.Add(words);
   _resetIndicator=new TextBlock{Text="›",FontSize=20,Foreground=PetTheme.Accent,Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center};
   Grid.SetColumn(_resetIndicator,1);grid.Children.Add(_resetIndicator);
   _resetBar=new Button{Content=grid,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(9,7,9,7),Margin=new Thickness(0,7,0,0),Background=PetTheme.Brush(0xF0,0xE9,0xF6),ToolTip="查看公告来源、计时依据和检查状态；仅监测公开公告，不代表个人账号到账。"};
   // The shared button template centers its presenter; stretch this grid explicitly.
   grid.Width=PanelWidth-48;
   System.Windows.Automation.AutomationProperties.SetName(_resetBar,"Codex 重置提醒详情");
   _resetBar.Click+=delegate{OpenResetDetails();};
   return _resetBar;
  }

  void InitializeResetReminder() {
   _resetClock=NewTimer(TimeSpan.FromMinutes(1),delegate{UpdateResetReminderBar();UpdateResetDetails();},false);
   if(_controller.IsIsolated||Store.TestDirectory!=null) {
    _resetSnapshot=CreateResetDemo(false);
   } else {
    try {
     _resetService=new ResetReminderService(new ResetOptions{CacheDirectory=Store.DirectoryPath});
     _resetSnapshot=_resetService.Snapshot;
     _resetService.Changed+=ResetReminderChanged;
     _resetService.NewAnnouncement+=ResetAnnouncement;
    } catch {
     if(_resetService!=null)_resetService.Dispose();_resetService=null;
     _resetSnapshot=new ResetSnapshot{HasError=true,LastError="重置提醒暂不可用，未影响账号额度功能。"};
    }
   }
   UpdateResetReminderBar();
  }
  void StartResetReminder(){if(_resetService!=null)_resetService.Start();}
  void StopResetReminder(){if(_resetClock!=null)_resetClock.Stop();if(_resetDialog!=null)_resetDialog.Close();if(_resetService!=null){_resetService.Changed-=ResetReminderChanged;_resetService.NewAnnouncement-=ResetAnnouncement;_resetService.Dispose();}}
  void ResetReminderChanged(object sender,EventArgs e){OnUi(delegate{if(_shutdown||_resetService==null)return;_resetSnapshot=_resetService.Snapshot;_resetDisplayMinute=null;if(_panelShown&&IsVisible)UpdateResetReminderBar();UpdateResetDetails();});}
  void ResetAnnouncement(object sender,ResetAnnouncementEventArgs e){OnUi(delegate{
   if(_shutdown||_controller.Config.Muted||_tray==null||_resetService==null)return;
   try{ShowNoticeToast("Codex 重置消息",e.Title+"\n"+e.Detail);}catch{}
  });}
  void UpdateResetReminderBar() {
   if(_resetClock==null)return;
   if(_panelShown&&IsVisible)_resetClock.Start();else _resetClock.Stop();
   var now=DateTimeOffset.UtcNow;string minute=now.ToString("yyyyMMddHHmm");
   if(_resetSnapshot==null||_resetDisplayMinute==minute)return;_resetDisplayMinute=minute;
   UpdateDashboardResetTile(now);
   string title=ResetBarTitle(_resetSnapshot,now),subtitle=ResetBarSubtitle(_resetSnapshot,now);
   if(_resetTitle.Text!=title)_resetTitle.Text=title;
   if(_resetSubtitle.Text!=subtitle)_resetSubtitle.Text=subtitle;
   bool issue=_resetSnapshot.IsStale(now)||_resetSnapshot.HasError||_resetSnapshot.PreviewSourceFailed;
   _resetIndicator.Text=issue?"!":"›";
   _resetIndicator.Foreground=issue?PetTheme.Brush(0xB0,0x6A,0x00):PetTheme.Accent;
   _resetBar.ToolTip=title+"\n"+subtitle+(issue?"\n消息更新异常或来源延迟；详情查看检查状态。":"")+"\n点击查看来源和计时依据；不代表个人账号到账。";
   UpdateResetDetails();
  }

  void OpenResetDetails() {
   if(_resetDialog!=null&&_resetDialog.IsLoaded){_resetDialog.Activate();return;}
   if(_settingsOpen)return;
   _settingsOpen=true;
   try {
   var dialog=new Window{Title="Codex 重置 · 公告详情",Owner=this,Width=600,Height=620,MinWidth=440,MinHeight=420,WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=false,Background=PetTheme.Brush(0xFC,0xFA,0xFF),Topmost=Topmost};
   PetTheme.Apply(dialog);_resetDialog=dialog;
   var root=new DockPanel{Margin=new Thickness(28,12,28,24)};
   var heading=new TextBlock{Text="重置观察站",FontSize=26,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
   var note=new TextBlock{Text="公开记录，仅作提醒；实际额度以账号为准。",FontSize=11,TextWrapping=TextWrapping.Wrap,Foreground=PetTheme.Accent,Margin=new Thickness(0,0,0,22)};DockPanel.SetDock(note,Dock.Top);root.Children.Add(note);
   var buttons=new WrapPanel{Margin=new Thickness(0,16,0,0)};DockPanel.SetDock(buttons,Dock.Bottom);
   var refresh=new Button{Content=_controller.IsIsolated?"演示：切换状态":"检查更新",ToolTip="手动检查最短间隔1分钟；已有请求未结束时不会重复请求。",FontSize=11,Padding=new Thickness(9,5,9,5)};
   refresh.Click+=async delegate{if(_controller.IsIsolated){_resetSnapshot=CreateResetDemo(_resetSnapshot.Preview==null);_resetDisplayMinute=null;UpdateResetReminderBar();UpdateResetDetails();return;}if(_resetService==null)return;refresh.IsEnabled=false;try{await _resetService.ForceRefreshAsync();UpdateResetDetails();}catch{if(!_shutdown&&_resetDetails!=null)_resetDetails.Text="检查暂时失败，已保留上次记录；请稍后重试。";}finally{if(!_shutdown)refresh.IsEnabled=true;}};
   refresh.MinHeight=34;refresh.SetResourceReference(FrameworkElement.StyleProperty,PetChrome.PrimaryStyleKey);
   buttons.Children.Add(refresh);
   foreach(var source in new[]{new[]{"Codex Resets（预告）","https://codex-resets.com/zh-CN"},new[]{"NextReset（记录）","https://nextreset.net/"}}){string url=source[1];var button=new Button{Content=source[0],FontSize=11,Padding=new Thickness(9,5,9,5),Margin=new Thickness(6,0,0,0)};button.Click+=delegate{try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{PetChrome.ShowMessage(dialog,"无法打开浏览器，请手动访问："+url,"打开来源");}};buttons.Children.Add(button);}
   var original=new Button{Content="原公告",FontSize=11,Padding=new Thickness(9,5,9,5),Margin=new Thickness(6,0,0,0)};
   original.Click+=delegate {
    if(_resetSnapshot==null)return;
    string url=_resetSnapshot.Preview!=null?_resetSnapshot.Preview.SourceUrl:_resetSnapshot.LastDirectReset!=null?_resetSnapshot.LastDirectReset.SourceUrl:null;
    Uri target;
    if(!Uri.TryCreate(url,UriKind.Absolute,out target)||target.Scheme!="https"||!String.IsNullOrEmpty(target.UserInfo)||!(target.Host=="x.com"||target.Host=="twitter.com"||target.Host=="nextreset.net"||target.Host=="codex-resets.com")){PetChrome.ShowMessage(dialog,"当前没有可打开的公告链接，请查看详情中的来源说明。","原公告");return;}
    try{Process.Start(new ProcessStartInfo(target.AbsoluteUri){UseShellExecute=true});}catch{PetChrome.ShowMessage(dialog,"无法打开浏览器，请复制详情中的来源链接。","原公告");}
   };
   buttons.Children.Add(original);
   root.Children.Add(buttons);
   var tabs=new TabControl{BorderBrush=DashboardTheme.Brush(DashboardTheme.CardBorder),Background=Brushes.White,Padding=new Thickness(12)};
   _resetDetails=ResetReadOnlyText();_resetDiagnostics=ResetReadOnlyText();
   tabs.Items.Add(new TabItem{Header="公告摘要",Content=_resetDetails});
   tabs.Items.Add(new TabItem{Header="诊断信息",Content=_resetDiagnostics});
   root.Children.Add(tabs);dialog.Content=root;
   PetChrome.WrapWindow(dialog);
   UpdateResetDetails();
   dialog.ShowDialog();
   } catch {ShowNote("公告详情暂时无法打开，请稍后重试；额度监测不受影响。");}
   finally{_resetDialog=null;_resetDetails=null;_resetDiagnostics=null;_settingsOpen=false;AutoCloseTick(null,EventArgs.Empty);}
  }
  static TextBox ResetReadOnlyText(){return new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=Brushes.White,BorderThickness=new Thickness(0),FontSize=13,Padding=new Thickness(12),VerticalContentAlignment=VerticalAlignment.Top,AcceptsReturn=true};}
  static void SetResetText(TextBox box,string text){if(box==null||box.Text==text)return;int start=box.SelectionStart,length=box.SelectionLength;double offset=box.VerticalOffset;box.Text=text;box.Select(Math.Min(start,text.Length),Math.Min(length,Math.Max(0,text.Length-start)));box.ScrollToVerticalOffset(offset);}
  void UpdateResetDetails(){if(_resetDetails==null||_resetSnapshot==null)return;var now=DateTimeOffset.UtcNow;SetResetText(_resetDetails,(_controller.IsIsolated?"【演示数据，未联网】\r\n\r\n":"")+ResetSummary(_resetSnapshot,now));SetResetText(_resetDiagnostics,ResetLocalTimeSummary(_resetSnapshot,now,TimeZoneInfo.Local)+_resetSnapshot.GetDetail(now));}
  static string ResetSummary(ResetSnapshot snapshot,DateTimeOffset now) {
   string result;
   var entry=snapshot.LastDirectReset;
   if(snapshot.Preview!=null){var preview=snapshot.Preview;result=preview.IsObservation?"重置观察信号\r\n":"重置预告\r\n";result+=ResetBarSubtitle(snapshot,now)+"\r\n";
    if(preview.StartUtc.HasValue)result+="北京时间："+preview.StartUtc.Value.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm")+"\r\n";
    if(preview.IsObservation){
     if(preview.EndUtc.HasValue)result+="预测窗口（北京）："+preview.EndUtc.Value.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm")+"\r\n";
     if(preview.ResetChance>0)result+="可能概率："+preview.ResetChance+"%（站点预测，非已排期）\r\n";
    }
    result+="\r\n"+CleanResetExcerpt(preview.Text)+"\r\n";}
   else if(entry!=null){result="距最近重置记录\r\n"+ResetBarSubtitle(snapshot,now)+"\r\n\r\n记录时间（北京）："+entry.PublishedAtUtc.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm")+"\r\n计时依据：第三方收录的直接重置公告\r\n\r\n"+CleanResetExcerpt(entry.SourceExcerpt??entry.Summary??entry.Title)+"\r\n";}
   else result="暂无可用的直接重置记录\r\n";
   result+="\r\n来源：codex-resets.com（预告）· nextreset.net（确认记录）\r\n";
   if(snapshot.HasError)result+="更新异常，保留已有记录。\r\n";
   else if(snapshot.PreviewSourceFailed)result+="预告来源本次未更新，保留上次可信预告。\r\n";
   else if(snapshot.XSourceDelayed||snapshot.IsStale(now))result+="来源同步有延迟，可能尚有新消息。\r\n";
   else result+="自动检查：约15分钟一次\r\n";
   if(snapshot.LastCheckUtc.HasValue)result+="最近检查："+snapshot.LastCheckUtc.Value.ToLocalTime().ToString("MM-dd HH:mm")+"（本地）\r\n";
   return result;
  }
  static string CleanResetExcerpt(string text){if(String.IsNullOrWhiteSpace(text))return "未提供公告摘要，可点“原公告”查看。";text=System.Text.RegularExpressions.Regex.Replace(text,@"https?://\S+","");text=System.Text.RegularExpressions.Regex.Replace(text,@"\s+"," ").Trim();return text.Length>180?text.Substring(0,180)+"…":text;}
  static string ResetLocalTimeSummary(ResetSnapshot snapshot,DateTimeOffset now,TimeZoneInfo zone) {
   string result="当前本机时间："+TimeZoneInfo.ConvertTime(now,zone).ToString("yyyy-MM-dd HH:mm zzz")+"\r\n系统时区："+zone.Id+"\r\n（读取电脑时钟，按分钟更新，非网络校时）\r\n\r\n";
   DateTimeOffset? time=snapshot.Preview!=null?(snapshot.Preview.StartUtc??snapshot.Preview.EndUtc):snapshot.LastDirectReset!=null?(DateTimeOffset?)snapshot.LastDirectReset.PublishedAtUtc:null;
   if(!time.HasValue)return result;
   return result+(snapshot.Preview!=null?"预告时间（非当前时间）":"最近直接重置记录发布时间（非当前时间）")+"\r\n"+(snapshot.Preview!=null?"预告 · 北京时间：":"公告 · 北京时间：")+time.Value.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm zzz")+"\r\n"+(snapshot.Preview!=null?"预告 · 本地时间：":"公告 · 本地时间：")+TimeZoneInfo.ConvertTime(time.Value,zone).ToString("yyyy-MM-dd HH:mm zzz")+"\r\n\r\n";
  }
  string ResetBarTitle(ResetSnapshot snapshot,DateTimeOffset now) {
   string title;
   if(snapshot.Preview!=null&&snapshot.Preview.IsObservation)title=snapshot.Preview.EndUtc.HasValue&&snapshot.Preview.EndUtc.Value<=now?"观察窗口已过 · 待确认":"Codex 重置观察 · "+(String.IsNullOrEmpty(snapshot.Preview.LevelLabel)?"有迹象":snapshot.Preview.LevelLabel);
   else if(snapshot.Preview!=null)title=snapshot.Preview.Kind==ResetPreviewKind.Expired||snapshot.Preview.EndUtc.HasValue&&snapshot.Preview.EndUtc.Value<=now?"预告时间已过 · 待确认":snapshot.Preview.StartUtc.HasValue&&snapshot.Preview.StartUtc.Value<=now?"已到预告时间 · 待确认":"Codex 临时重置预告";
   else if(snapshot.LastDirectReset!=null)title="距最近重置记录 · 第三方";
   else title="Codex 重置提醒";
   if(_controller.IsIsolated)return title+" · 演示";
   return title+(snapshot.HasError?" · 更新异常":snapshot.IsStale(now)?" · 来源延迟":"");
  }
  static string ResetBarSubtitle(ResetSnapshot snapshot,DateTimeOffset now) {
   var preview=snapshot.Preview;
   if(preview!=null) {
    if(preview.Kind==ResetPreviewKind.Expired||preview.EndUtc.HasValue&&preview.EndUtc.Value<=now)return "预告已过期，尚未确认完成";
    if(preview.IsObservation){
     var window=preview.EndUtc.HasValue?preview.EndUtc.Value.ToOffset(TimeSpan.FromHours(8)).ToString("M月d日 HH:mm"):null;
     string chance=preview.ResetChance>0?"约"+preview.ResetChance+"% 可能":"可能";
     return (window==null?chance+"重置 · 站点未给出时间":chance+"在 "+window+"（北京）前重置 · 观察站信号，未排期");
    }
    if(preview.Kind==ResetPreviewKind.ExplicitTime&&preview.StartUtc.HasValue) {
     if(preview.StartUtc.Value<=now)return "已到预告时间，等待完成消息";
     return "预计还有 "+ResetDuration(preview.StartUtc.Value-now)+(preview.Banked?" · 备用额度":"");
    }
    if(preview.Kind==ResetPreviewKind.DateOnly&&preview.DateOnly.HasValue)return "预计 "+preview.DateOnly.Value.ToString("M月d日")+" · 具体时间未公布";
    return "已有新预告 · 具体时间未公布";
   }
   if(snapshot.LastDirectReset!=null) {
    var elapsed=now-snapshot.LastDirectReset.PublishedAtUtc;
    return elapsed.TotalSeconds<0?"公告时间异常 · 待核对":"已过去 "+ResetDuration(elapsed);
   }
   return snapshot.HasError?"检查失败 · 点击查看状态":snapshot.HasData?"暂无可信的上次重置公告":"等待检查公开公告";
  }
  static string ResetDuration(TimeSpan value) {
   int minutes=(int)Math.Max(0,Math.Floor(value.TotalMinutes));
   if(minutes<1)return "不足1分钟";
   if(minutes>=1440)return (minutes/1440)+"天 "+(minutes/60%24)+"小时 "+(minutes%60)+"分";
   if(minutes>=60)return (minutes/60)+"小时 "+(minutes%60)+"分";
   return minutes+"分钟";
  }
  // Test/demo fixtures contain no user information and never trigger network requests.
  static ResetSnapshot CreateResetDemo(bool preview) {
   var now=DateTimeOffset.UtcNow;
   return new ResetSnapshot{HasData=true,SourceFresh=true,SourceFreshKnown=true,LastSuccessUtc=now,
    LastConfirmedDirectReset=new ResetEntry{Id="demo-completion",Kind=ResetKind.Regular,Confidence=ResetConfidence.Confirmed,Provenance=ResetProvenance.XPost,PublishedAtUtc=now-TimeSpan.FromDays(2)-TimeSpan.FromHours(6)-TimeSpan.FromMinutes(32),Title="虚构的重置完成公告",Summary="仅供外观演示，不是真实重置记录。",SourceUrl="https://codex-resets.com/zh-CN"},
    Preview=preview?new ResetPreview{Kind=ResetPreviewKind.ExplicitTime,StartUtc=now+TimeSpan.FromHours(6)+TimeSpan.FromMinutes(42),EndUtc=now+TimeSpan.FromHours(7),PublishedAtUtc=now,Text="虚构预告，仅供外观演示。",SourceUrl="https://codex-resets.com/zh-CN"}:null};
  }
 }
}
