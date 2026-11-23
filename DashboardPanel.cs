using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace QuotaPet {
 public partial class PetWindow {
  const double DashboardTileWidth=142,DashboardTileHeight=136,DashboardTileGap=8;
  DashboardTokenCard _dashboard;
  TextBlock _dashboardCount;
  Border _dashboardResetTile;
  TextBlock _dashboardResetStatus,_dashboardResetTime,_dashboardResetNote;
  readonly List<DashboardAccountTile> _dashboardAccountTiles=new List<DashboardAccountTile>();
  Grid _dashboardTileGrid;
  Viewbox _dashboardTileView;
  PetSnapshot _dashboardSnapshot;
  TokenUsageSnapshot _dashboardLastTokens;
  int _dashboardColumns=1;

  Border BuildAccountDashboard(){
   _dashboardPanelBackground=new SolidColorBrush(DashboardTheme.CardBg);
   var border=new Border{Width=PanelWidth,Padding=new Thickness(11,10,11,10),CornerRadius=new CornerRadius(22),Background=_dashboardPanelBackground,BorderBrush=DashboardTheme.Brush(DashboardTheme.CardBorder),BorderThickness=new Thickness(1),Visibility=Visibility.Collapsed};
   var panelTransform=new TransformGroup();panelTransform.Children.Add(_dashboardPanelScale);panelTransform.Children.Add(_dashboardPanelOffset);border.RenderTransform=panelTransform;
   var root=new StackPanel();
   var header=new Grid{Margin=new Thickness(3,0,1,7)};header.ColumnDefinitions.Add(new ColumnDefinition());header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   var brand=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   brand.Children.Add(new TextBlock{Text="账号池",FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=DashboardTheme.Brush(DashboardTheme.CardText)});
   _dashboardCount=new TextBlock{FontSize=10,Margin=new Thickness(7,3,0,0),Foreground=DashboardTheme.Brush(DashboardTheme.SubText)};brand.Children.Add(_dashboardCount);
   _badgeText=new TextBlock{FontSize=9,Margin=new Thickness(9,3,0,0),Foreground=DashboardTheme.Brush(DashboardTheme.HintText)};brand.Children.Add(_badgeText);header.Children.Add(brand);
   var tools=new StackPanel{Orientation=Orientation.Horizontal};
   _refreshButton=DashboardTool("M20,5 L20,11 L14,11 M20,10 A8,8 0 1 0 20,16","刷新额度与 Token");_refreshButton.Click+=delegate{RefreshSafely(true);RefreshDashboardTokens();};tools.Children.Add(_refreshButton);
   var settings=DashboardTool("M4,5 L18,5 M4,11 L13,11 M4,17 L13,17 M16,9 L21,14 L16,19 M13,14 L21,14","管理账号与设置");settings.Click+=delegate{OpenSettings();};tools.Children.Add(settings);
   var close=DashboardTool("M6,6 L18,18 M18,6 L6,18","收起面板");close.Click+=delegate{ShowPanel(false);};tools.Children.Add(close);Grid.SetColumn(tools,1);header.Children.Add(tools);root.Children.Add(header);
   _summaryText=new TextBlock();_lastSuccessText=new TextBlock();
   _demoText=new TextBlock{FontSize=9,Foreground=DashboardTheme.Brush(DashboardTheme.HintText),Margin=new Thickness(3,-3,0,6)};root.Children.Add(_demoText);
   _errorText=new TextBlock{FontSize=10,MaxHeight=28,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=DashboardTheme.Brush(DashboardTheme.Warn),Visibility=Visibility.Collapsed,Margin=new Thickness(3,0,3,5)};root.Children.Add(_errorText);
   _noteText=new TextBlock{FontSize=10,MaxHeight=28,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,Margin=new Thickness(3,0,3,5)};root.Children.Add(_noteText);
   _dashboardTileGrid=new Grid();_dashboardTileView=new Viewbox{Child=_dashboardTileGrid,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left};root.Children.Add(_dashboardTileView);
   _dashboard=new DashboardTokenCard(_controller,true);
   _dashboardResetTile=BuildDashboardResetTile();
   var resetContent=new StackPanel();resetContent.Children.Add(new TextBlock{Text="公开重置记录",FontSize=10,Margin=new Thickness(0,0,0,5),Foreground=DashboardTheme.Brush(DashboardTheme.SubText)});resetContent.Children.Add(BuildResetReminderBar());
   resetContent.Children.Add(new TextBlock{Text="第三方公告，不代表个人额度已重置。",FontSize=9,TextWrapping=TextWrapping.Wrap,Foreground=DashboardTheme.Brush(DashboardTheme.HintText),Margin=new Thickness(0,5,0,0)});_dashboard.SetResetContent(resetContent);
   _dashboardPanelContent=root;border.Child=root;
   border.MouseEnter+=delegate{_hideTimer.Stop();};border.MouseLeave+=delegate{if(!_panelPinned)_hideTimer.Start();};return border;
  }
  Button DashboardTool(string geometry,string tooltip){
   var path=new Path{Data=Geometry.Parse(geometry),Stroke=DashboardTheme.Brush(DashboardTheme.ToolsText),StrokeThickness=1.8,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform,Width=14,Height=14};
   var button=new Button{Content=path,Width=23,Height=23,Padding=new Thickness(4),Margin=new Thickness(2,0,0,0),Background=Brushes.Transparent,BorderThickness=new Thickness(0),ToolTip=tooltip};System.Windows.Automation.AutomationProperties.SetName(button,tooltip);return button;
  }
  Border BuildDashboardResetTile(){
   var body=new Grid{Width=120,Height=114};
   body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});body.RowDefinitions.Add(new RowDefinition());body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
   body.Children.Add(new TextBlock{Text="重置预告  ›",FontSize=11,Foreground=PetTheme.Accent});
   _dashboardResetStatus=new TextBlock{Text="等待检查",FontSize=15,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,7,0,3),TextTrimming=TextTrimming.CharacterEllipsis};Grid.SetRow(_dashboardResetStatus,1);body.Children.Add(_dashboardResetStatus);
   _dashboardResetTime=new TextBlock{Text="尚未获取预告",FontSize=10,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis};Grid.SetRow(_dashboardResetTime,2);body.Children.Add(_dashboardResetTime);
   _dashboardResetNote=new TextBlock{Text="预测非到账 · 点击详情",FontSize=8,Foreground=PetTheme.Accent};Grid.SetRow(_dashboardResetNote,3);body.Children.Add(_dashboardResetNote);
   var button=new Button{Content=body,Padding=new Thickness(9),Background=Brushes.Transparent,BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
   System.Windows.Automation.AutomationProperties.SetName(button,"重置预告看板，查看详情");button.Click+=delegate{OpenResetDetails();};
   return new Border{Child=button,CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(1),BorderBrush=DashboardTheme.Brush(DashboardTheme.CardBorder),Background=DashboardTheme.Brush(DashboardTheme.SceneBg)};
  }
  void UpdateDashboardResetTile(DateTimeOffset now){
   if(_dashboardResetTile==null||_resetSnapshot==null)return;
   var s=_resetSnapshot;var p=s.Preview;bool issue=s.HasError||s.PreviewSourceFailed||s.IsStale(now);
   bool expired=p!=null&&(p.Kind==ResetPreviewKind.Expired||(p.EndUtc.HasValue&&p.EndUtc.Value<=now)||(p.StartUtc.HasValue&&p.StartUtc.Value<=now));
   _dashboardResetStatus.Text=p==null?(issue?"更新未完成":s.PreviewChecked?"暂无预告":"等待检查"):expired?"已过期 · 待确认":p.IsObservation?(String.IsNullOrEmpty(p.LevelLabel)?"观察信号":p.LevelLabel):"重置预告";
   var time=p==null?(DateTimeOffset?)null:(p.IsObservation?p.EndUtc:(p.StartUtc??p.EndUtc));
   _dashboardResetTime.Text=p==null?(issue?"暂时无法确认\n请点击查看来源":s.PreviewChecked?"站点暂无明确预告\n不代表不会重置":"尚未获取预告\n请稍候或检查更新"):(time.HasValue?time.Value.ToOffset(TimeSpan.FromHours(8)).ToString("MM/dd HH:mm")+(p.IsObservation?" 前":"")+"（北京）\n":"具体时间未公布\n")+(p.IsObservation?(p.ResetChance>0?"可能性 "+p.ResetChance+"% · ":"")+"非排期":"待上游确认完成");
   _dashboardResetNote.Text=issue?"来源未更新 · 点击详情":"预测非到账 · 点击详情";
   _dashboardResetStatus.Foreground=issue?DashboardTheme.Brush(DashboardTheme.Warn):PetTheme.Ink;
   _dashboardResetTile.ToolTip="预告依据：codex-resets.com/zh-CN\n"+ResetBarTitle(s,now)+"\n"+ResetBarSubtitle(s,now)+(issue?"\n来源未更新，可能为缓存预告。":"")+"\n点击查看公告详情；不代表个人额度已到账。";
  }
  void RefreshDashboardTokens(){if(_dashboard!=null)_dashboard.RefreshRange();}
  static bool DashboardActivityKnown(AccountQuota a){return a!=null&&a.CurrentConcurrency.HasValue&&a.ActivityUpdatedAt.HasValue&&DateTimeOffset.UtcNow-a.ActivityUpdatedAt.Value>=TimeSpan.FromSeconds(-5)&&DateTimeOffset.UtcNow-a.ActivityUpdatedAt.Value<TimeSpan.FromSeconds(20);}
  static string DashboardStatus(AccountQuota a){if(a==null)return "待查询";if(!String.IsNullOrEmpty(a.Error))return "查询失败";if(a.RestrictedScope&&!a.QuotaAvailable)return "账号已读取 · 额度不可用";string sample=QuotaPresentation.IsReference(a,DateTimeOffset.UtcNow)?" · 额度为旧采样":"";if(!DashboardActivityKnown(a))return "状态未知"+sample;return (a.CurrentConcurrency.Value>0?"正在使用，当前占用 "+a.CurrentConcurrency.Value+(a.Concurrency.HasValue?" / "+a.Concurrency.Value:""):"空闲，暂无并发占用")+sample;}

  void UpdateDashboardTiles(){
   if(_dashboardTileGrid==null)return;
   var accounts=_shownAccounts??new List<AccountQuota>();var byId=accounts.GroupBy(a=>a.Id).ToDictionary(group=>group.Key,group=>group.First());
   var existing=_dashboardAccountTiles.ToDictionary(tile=>tile.Model.Id);var ordered=new List<DashboardAccountTile>();var seen=new HashSet<int>();
   Action<int,string,bool,AccountQuota> add=(id,name,disabled,account)=>{
    if(!seen.Add(id))return;DashboardAccountTile tile;if(!existing.TryGetValue(id,out tile))tile=new DashboardAccountTile(id);
    tile.Update(name,disabled?"已停用":DashboardStatus(account),disabled,account);ordered.Add(tile);
   };
   if(_dashboardSnapshot==null||!_dashboardSnapshot.IsDemo){var config=_controller.Config;var ids=config.AccountIds??new int[0];for(int i=0;i<ids.Length;i++){
    AccountQuota a;byId.TryGetValue(ids[i],out a);add(ids[i],PetConfig.NameAt(config.AccountNames,i,ids[i]),!PetConfig.IsEnabled(config.AccountEnabled,i),a);
   }}
   foreach(var a in accounts)add(a.Id,a.Name,false,a);
   bool changed=ordered.Count!=_dashboardAccountTiles.Count||ordered.Where((tile,i)=>i>=_dashboardAccountTiles.Count||!Object.ReferenceEquals(tile,_dashboardAccountTiles[i])).Any();
   if(changed||_dashboardTileGrid.Children.Count==0){
    _dashboardAccountTiles.Clear();_dashboardAccountTiles.AddRange(ordered);_dashboardTileGrid.Children.Clear();
    foreach(var tile in ordered)_dashboardTileGrid.Children.Add(tile);
    if(ordered.Count==0)_dashboardTileGrid.Children.Add(new Border{CornerRadius=new CornerRadius(14),Background=PetTheme.Brush(0xF3,0xF0,0xF6),Padding=new Thickness(12),Child=new TextBlock{Text="暂无账号\n请在设置中添加",FontSize=12,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Foreground=DashboardTheme.Brush(DashboardTheme.SubText)}});
    _dashboardTileGrid.Children.Add(_dashboard.Content);LayoutDashboardTiles(_activeWork.IsEmpty?new Rect(0,0,SystemParameters.WorkArea.Width,SystemParameters.WorkArea.Height):_activeWork);
   }
   _dashboardCount.Text=ordered.Count+" 个账号";
  }

  double LayoutDashboardTiles(Rect work){
   if(_dashboardTileGrid==null)return PanelWidth;
   // Derive the grid from accounts + Token only, never from the optional filler.
   int count=Math.Max(1,_dashboardAccountTiles.Count)+1;
   int preferred=Math.Max(2,(int)Math.Ceiling(Math.Sqrt(count+1)));
   int columns=Math.Min(preferred,Math.Max(1,(int)((work.Width-24)/(DashboardTileWidth+DashboardTileGap))));
   int rows=(int)Math.Ceiling(count/(double)columns);_dashboardColumns=columns;
   if(_dashboardTileGrid.ColumnDefinitions.Count!=columns){
    _dashboardTileGrid.ColumnDefinitions.Clear();
    for(int c=0;c<columns;c++)_dashboardTileGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(DashboardTileWidth+DashboardTileGap)});
   }
   if(_dashboardTileGrid.RowDefinitions.Count!=rows){
    _dashboardTileGrid.RowDefinitions.Clear();
    for(int r=0;r<rows;r++)_dashboardTileGrid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(DashboardTileHeight+DashboardTileGap)});
   }
   int spare=rows*columns-count;
   bool showReset=spare>0;
   if(showReset&&!_dashboardTileGrid.Children.Contains(_dashboardResetTile))_dashboardTileGrid.Children.Add(_dashboardResetTile);
   else if(!showReset)_dashboardTileGrid.Children.Remove(_dashboardResetTile);
   int cell=0;
   for(int i=0;i<_dashboardTileGrid.Children.Count;i++){
    var tile=(FrameworkElement)_dashboardTileGrid.Children[i];
    int span=Object.ReferenceEquals(tile,_dashboard.Content)?columns-cell%columns-(showReset?1:0):1;
    tile.Width=span*(DashboardTileWidth+DashboardTileGap)-DashboardTileGap;tile.Height=DashboardTileHeight;tile.Margin=new Thickness(0,0,DashboardTileGap,DashboardTileGap);
    Grid.SetColumnSpan(tile,span);Grid.SetColumn(tile,cell%columns);Grid.SetRow(tile,cell/columns);cell+=span;
   }
   double naturalWidth=columns*(DashboardTileWidth+DashboardTileGap)-DashboardTileGap,naturalHeight=rows*(DashboardTileHeight+DashboardTileGap)-DashboardTileGap;
   _dashboardTileGrid.Width=naturalWidth+DashboardTileGap;_dashboardTileGrid.Height=naturalHeight+DashboardTileGap;
   double availableHeight=Math.Max(80,work.Height-105);
   double scale=Math.Min(1,Math.Min(Math.Max(100,work.Width-24)/_dashboardTileGrid.Width,availableHeight/_dashboardTileGrid.Height));
   _dashboardTileView.Width=_dashboardTileGrid.Width*scale;_dashboardTileView.Height=_dashboardTileGrid.Height*scale;
   if(_resetBar!=null)((Grid)_resetBar.Content).Width=DashboardTileWidth-30;
   return Math.Max(250,_dashboardTileView.Width+24);
  }
  void UpdateDashboard(PetSnapshot snapshot=null){
   if(snapshot!=null)_dashboardSnapshot=snapshot;if(_dashboard==null)return;
   if(_dashboardSnapshot!=null&&_dashboardSnapshot.IsDemo){_errorText.Visibility=Visibility.Collapsed;_demoText.Text="隔离演示 · 虚构数据";}
   _badgeText.ToolTip=_summaryText.Text+"\n"+_lastSuccessText.Text;_errorText.ToolTip=_errorText.Text;
   if(_controller.Tokens!=null&&!Object.ReferenceEquals(_controller.Tokens,_dashboardLastTokens)){_dashboardLastTokens=_controller.Tokens;_dashboard.Update(_controller.Tokens);}
   UpdateDashboardTiles();
  }
  void OnDashboardTick(){UpdateDashboardTiles();}
 }
}
