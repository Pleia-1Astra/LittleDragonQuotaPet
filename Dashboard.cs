using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace QuotaPet {
 // Shared lavender palette for native WPF account and Token tiles.
 public static class DashboardTheme {
  public static readonly Color CardText = Color.FromRgb(0x39,0x33,0x42);   // 主文字 #393342
  public static readonly Color SubText = Color.FromRgb(0x7D,0x6A,0x91);    // badge/页签 #7d6a91
  public static readonly Color ToolsText = Color.FromRgb(0x90,0x7C,0xA2);  // 工具图标 #907ca2
  public static readonly Color HintText = Color.FromRgb(0x86,0x79,0x8F);   // 副标题 #86798f
  public static readonly Color CardBorder = Color.FromRgb(0xDF,0xD9,0xE6); // 卡片边框 #dfd9e6
  public static readonly Color CardBg = Color.FromRgb(0xFC,0xFA,0xFF);     // 卡片底 #fcfaff
  public static readonly Color SceneBg = Color.FromRgb(0xEE,0xEB,0xF2);    // 内嵌场景底 #eeebf2
  public static readonly Color BarFill = Color.FromRgb(0x6E,0x6A,0x8F);    // 进度紫 #6e6a8f
  public static readonly Color BarTrack = Color.FromRgb(0xE0,0xDB,0xE6);   // 进度槽 #e0dbe6
  public static readonly Color Danger = Color.FromRgb(0xC0,0x4F,0x4F);
  public static readonly Color Warn = Color.FromRgb(0xB0,0x6A,0x00);
  public static readonly Color Unknown = Color.FromRgb(0x8A,0x96,0xA3);
  public static readonly Color CapsuleBg = Color.FromRgb(0x2B,0x27,0x33);  // 深色胶囊
  public static readonly Color CapsuleText = Color.FromRgb(0xF2,0xEF,0xF5);
  public static Color TokenBar(double ratio){ // 柱图：低桶浅紫、高桶饱和紫
   if(ratio<0)ratio=0;if(ratio>1)ratio=1;
   byte r=(byte)(0xB5+(0x6E-0xB5)*ratio),g=(byte)(0xA9+(0x6A-0xA9)*ratio),b=(byte)(0xC4+(0x8F-0xC4)*ratio);
   return Color.FromRgb(r,g,b);
  }
  public static SolidColorBrush Brush(Color color){return PetTheme.Brush(color.R,color.G,color.B);}
 }

 // 只读消费 TokenUsageSnapshot 的卡片：Token/重置两组真实页签、all/30d/7d/24h 切换、
 // 启用监测账号合计柱图与今日 Token 行。不估算：不可用显示"未知"+可见错误说明，绝不画成 0。
 // 面向约 250x250 的右侧卡片区；长错误限高并保留完整 ToolTip。
 public sealed class DashboardTokenCard {
  readonly bool _compact;
  double ChartHeight{get{return _compact?34:80;}}
  const int MaxVisibleBars=30;
  readonly PetController _controller;
  Border _root;
  TextBlock _totalText,_todayText,_errorText,_rangeHint,_barStart,_barEnd;
  Grid _barHost,_todayRow;
  Grid _tokenPane;
  Border _resetPane;
  RangeChip _tokenTab,_resetTab;
  readonly List<RangeChip> _chips=new List<RangeChip>();
  static readonly string[] Ranges={"all","30d","7d","24h"};
  static readonly string[] RangeNames={"全部","30天","7天","24h"};
  bool _querying;
  int _requestSeq;

  public DashboardTokenCard(PetController controller,bool compact=false){
   _controller=controller;_compact=compact;
   _root=Build();
   if(_compact)_root.SizeChanged+=delegate{_barHost.Width=Math.Max(1,_root.ActualWidth-16);};
   if(_controller.Tokens!=null)Update(_controller.Tokens);
   else Update(TokenUsageSnapshot.Unavailable("7d","尚未查询 Token 统计。"));
  }

  public FrameworkElement Content{get{return _root;}}
  public TextBlock TotalText{get{return _totalText;}}
  public TextBlock TodayText{get{return _todayText;}}
  public TextBlock ErrorText{get{return _errorText;}}
  public FrameworkElement Bars{get{return _barHost;}}
  public IReadOnlyList<RangeChip> Chips{get{return _chips;}}
  public RangeChip TokenTab{get{return _tokenTab;}}
  public RangeChip ResetTab{get{return _resetTab;}}
  public string SelectedRange{get;private set;}
  public bool IsQuerying{get{return _querying;}}

  // 页签点击 / 外部刷新共用入口；立即反馈"查询中"，回包由 ApplyLatest 落地。
  public void SelectRange(string range){
   for(int i=0;i<Ranges.Length;i++)if(Ranges[i]==range){Pick(i);return;}
  }

  // Background refresh keeps the user's current pane, including the default status pane.
  public void RefreshRange(){
   int index=Array.IndexOf(Ranges,SelectedRange??"7d");Pick(index<0?2:index,false);
  }

  // await 刷新：回包永远回到 UI 线程（WPF SynchronizationContext）；
  // 请求序号保证旧响应不会覆盖最新选择；单飞丢弃/退避时给出"未更新"提示，不卡住、不高频重试。
  async void Pick(int index,bool showTokens=true){
   SelectedRange=Ranges[index];
   foreach(var chip in _chips)chip.Selected=chip.Range==SelectedRange;
   if(showTokens)ShowPane(false);
   _querying=true;
   int requestId=++_requestSeq;
   _totalText.Text="查询中…";
   _errorText.Visibility=Visibility.Collapsed;
   _totalText.Foreground=DashboardTheme.Brush(DashboardTheme.Unknown);
   try{await _controller.RefreshTokensAsync(SelectedRange);}
   catch(Exception ex){
    if(requestId!=_requestSeq)return;
    _querying=false;
    Update(TokenUsageSnapshot.Unavailable(SelectedRange,PetController.SafeError(ex)));
    return;
   }
   if(requestId!=_requestSeq)return; // 已有更新的选择，丢弃旧响应
   ApplyLatest();
  }

  // 刷新返回后读取控制器最新快照；单飞丢弃或退避时 Range 可能不是所选——提示未更新，保留旧显示。
  void ApplyLatest(){
   _querying=false;
   var snapshot=_controller.Tokens;
   if(snapshot!=null&&snapshot.Range==SelectedRange){Update(snapshot);return;}
   ShowStaleNote();
  }

  string _lastTotalText="未知";
  void ShowStaleNote(){
   _totalText.Text=_lastTotalText;
   _totalText.Foreground=DashboardTheme.Brush(DashboardTheme.SubText);
   _errorText.Visibility=Visibility.Visible;
   _errorText.Foreground=DashboardTheme.Brush(DashboardTheme.Warn);
   _errorText.Text=_compact?"范围未更新 · 显示旧值":"查询排队或退避中：所选范围（"+SelectedRange+"）暂未更新，仍显示上次结果；稍后可再切换页签重试。";
   _errorText.ToolTip="所选范围暂未更新，仍显示上次结果。稍后可重试。";
  }

  Border Build(){
   var root=new Border{
    Background=DashboardTheme.Brush(DashboardTheme.SceneBg),
    BorderBrush=DashboardTheme.Brush(DashboardTheme.CardBorder),
    BorderThickness=new Thickness(1),
    CornerRadius=new CornerRadius(_compact?14:24),
    Padding=_compact?new Thickness(7,5,7,5):new Thickness(12,8,12,10)
   };
   var outer=new Grid();
   outer.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});   // 页签行
   outer.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)}); // 内容
   root.Child=outer;

   var tabsRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,_compact?2:6)};
   _tokenTab=MakeChip(tabsRow,"Token","__token",true);
   _tokenTab.Chip.ToolTip="Token 用量柱图与合计；统计启用监测账号的账号池合计。";
   _tokenTab.Chip.Cursor=Cursors.Hand;
   _tokenTab.Chip.MouseLeftButtonDown+=delegate{ShowPane(false);};
   _resetTab=MakeChip(tabsRow,"重置","__reset",false);
   _resetTab.Chip.ToolTip="额度窗口重置信息。";
   _resetTab.Chip.Cursor=Cursors.Hand;
   _resetTab.Chip.MouseLeftButtonDown+=delegate{ShowPane(true);};
   outer.Children.Add(tabsRow);

   var host=new Grid{Background=Brushes.Transparent};
   Grid.SetRow(host,1);
   outer.Children.Add(host);

   _tokenPane=BuildTokenPane();
   host.Children.Add(_tokenPane);

   _resetPane=new Border{
    Background=DashboardTheme.Brush(DashboardTheme.SceneBg),
    CornerRadius=new CornerRadius(16),
    Padding=new Thickness(_compact?1:8),
    Visibility=Visibility.Collapsed
   };
   _resetPane.Child=new TextBlock{
    Text="重置信息未挂接。",
    FontSize=11,Foreground=DashboardTheme.Brush(DashboardTheme.HintText),
    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
    TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center
   };
   host.Children.Add(_resetPane);
   return root;
  }

  Grid BuildTokenPane(){
   // Reserve text/footer rows; only the chart shrinks when the compact tile is tight.
   var stack=new Grid();
   Action<FrameworkElement,bool> add=(element,flexible)=>{int row=stack.RowDefinitions.Count;stack.RowDefinitions.Add(new RowDefinition{Height=flexible?new GridLength(1,GridUnitType.Star):GridLength.Auto});Grid.SetRow(element,row);stack.Children.Add(element);};

   var rangeRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,2)};
   for(int i=0;i<Ranges.Length;i++){
    int index=i;
    var chip=MakeChip(rangeRow,RangeNames[i],Ranges[i],Ranges[i]=="7d");
    chip.Chip.Cursor=Cursors.Hand;
    chip.Chip.MouseLeftButtonDown+=delegate{Pick(index);};
    chip.Chip.ToolTip="切换 Token 统计时间范围；统计启用监测账号的账号池合计，不随左侧选中账号变化。"+(Ranges[index]=="all"?"\n全部：自 2020 年起的 UTC 日界合计。":"");
    _chips.Add(chip);
   }
   add(rangeRow,false);

   _totalText=new TextBlock{
    FontSize=_compact?14:18,FontWeight=FontWeights.SemiBold,
    Foreground=DashboardTheme.Brush(DashboardTheme.CardText),
    HorizontalAlignment=HorizontalAlignment.Center,
    ToolTip="启用监测账号的账号池合计；与柱图同源（合计恒等于柱高之和），未知时绝不显示 0。"
   };
   add(_totalText,false);

   _rangeHint=new TextBlock{
    FontSize=_compact?8:10,Foreground=DashboardTheme.Brush(DashboardTheme.HintText),
    HorizontalAlignment=HorizontalAlignment.Center,TextAlignment=TextAlignment.Center,
    TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,_compact?0:2,0,0),MaxHeight=_compact?11:26,TextTrimming=TextTrimming.CharacterEllipsis
   };
   add(_rangeHint,false);

   _errorText=new TextBlock{
    FontSize=_compact?8:10.5,Foreground=DashboardTheme.Brush(DashboardTheme.Warn),
    TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,
    TextTrimming=TextTrimming.CharacterEllipsis,
    MaxHeight=_compact?11:42,
    Margin=new Thickness(0,_compact?0:3,0,0)
   };
   add(_errorText,false);

   _barHost=new Grid{Height=ChartHeight,Margin=new Thickness(0,_compact?3:6,0,0),VerticalAlignment=VerticalAlignment.Bottom};
   _barHost.Children.Add(new TextBlock{
    Text="快照不可用，柱图留空；不把未知画成 0。",
    FontSize=10.5,Foreground=DashboardTheme.Brush(DashboardTheme.Unknown),
    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
    TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center
   });
   if(_compact){
    _barHost.Width=126;
    var chartView=new Viewbox{Child=_barHost,Stretch=Stretch.Fill,StretchDirection=StretchDirection.DownOnly,MaxHeight=ChartHeight+3,VerticalAlignment=VerticalAlignment.Bottom,ClipToBounds=true};
    add(chartView,true);
   }else add(_barHost,false);

   var dateRow=new Grid{Margin=new Thickness(0,2,0,0)};
   dateRow.ColumnDefinitions.Add(new ColumnDefinition());
   var rightCol=new ColumnDefinition{Width=GridLength.Auto};
   dateRow.ColumnDefinitions.Add(rightCol);
   _barStart=new TextBlock{FontSize=_compact?8:10,Foreground=DashboardTheme.Brush(DashboardTheme.HintText)};
   _barEnd=new TextBlock{FontSize=_compact?8:10,Foreground=DashboardTheme.Brush(DashboardTheme.HintText)};
   Grid.SetColumn(_barEnd,1);
   dateRow.Children.Add(_barStart);dateRow.Children.Add(_barEnd);
   add(dateRow,false);

   _todayRow=new Grid{Margin=new Thickness(0,_compact?2:8,0,0)};
   _todayRow.ColumnDefinitions.Add(new ColumnDefinition());
   var todayRight=new ColumnDefinition{Width=GridLength.Auto};
   _todayRow.ColumnDefinitions.Add(todayRight);
   var todayStack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   todayStack.Children.Add(new TextBlock{Text="今日 Token",FontSize=_compact?9:12,Foreground=DashboardTheme.Brush(DashboardTheme.CardText),VerticalAlignment=VerticalAlignment.Center});
   _todayText=new TextBlock{FontSize=_compact?10:14,FontWeight=FontWeights.SemiBold,Margin=new Thickness(_compact?5:10,0,0,0),VerticalAlignment=VerticalAlignment.Center,
    ToolTip="站点本地日界（UTC 口径）内启用监测账号的合计用量，与柱图同源。"};
   todayStack.Children.Add(_todayText);
   if(_compact)_todayRow.Children.Add(new Viewbox{Child=todayStack,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left});
   else _todayRow.Children.Add(todayStack);
   var todayHint=new TextBlock{Text="启用账号合计",FontSize=10,Foreground=DashboardTheme.Brush(DashboardTheme.HintText),VerticalAlignment=VerticalAlignment.Center,
    ToolTip="Token 数字与柱图均为启用监测账号的账号池合计；切换左侧账号不会改变本卡片。"};
   todayHint.Visibility=_compact?Visibility.Collapsed:Visibility.Visible;
   Grid.SetColumn(todayHint,1);
   _todayRow.Children.Add(todayHint);
   add(_todayRow,false);
   return stack;
  }

  RangeChip MakeChip(StackPanel parent,string text,string range,bool selected){
   var chip=new RangeChip{Range=range};
   chip.Chip=new Border{
    CornerRadius=new CornerRadius(9),
    Padding=_compact?new Thickness(4,1,4,1):new Thickness(9,3,9,3),
    Margin=new Thickness(_compact?0:2,0,_compact?0:2,0),
    Child=new TextBlock{Text=text,FontSize=_compact?9:11}
   };
   chip.Selected=selected;
   parent.Children.Add(chip.Chip);
   return chip;
  }

  // The Token tile retains its optional reset announcement view.
  public void ShowPane(bool reset){
   if(_tokenPane!=null)_tokenPane.Visibility=reset?Visibility.Collapsed:Visibility.Visible;
   if(_resetPane!=null)_resetPane.Visibility=reset?Visibility.Visible:Visibility.Collapsed;
   if(_tokenTab!=null)_tokenTab.Selected=!reset;
   if(_resetTab!=null)_resetTab.Selected=reset;
  }

  // root 把 PetWindow 的重置提醒内容挂进真正的重置页签面板。
  public void SetResetContent(FrameworkElement resetContent){
   _resetPane.Child=resetContent??new TextBlock{
    Text="重置信息未挂接。",
    FontSize=11,Foreground=DashboardTheme.Brush(DashboardTheme.HintText),
    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
   };
  }

  // root 需要把"今日 Token"行移到大卡片底部时调用；摘除后 TodayText 仍可继续更新。
  public FrameworkElement DetachTodayRow(){
   if(_todayRow==null)return null;
   var row=_todayRow;
   if(_tokenPane!=null)_tokenPane.Children.Remove(row);
   _todayRow=null;
   return row;
  }

  public sealed class RangeChip {
   public Border Chip;public string Range;bool _selected;
   public bool Selected{get{return _selected;}set{_selected=value;Refresh();}}
   public void Refresh(){
    var label=(TextBlock)Chip.Child;
    Chip.Background=Selected?DashboardTheme.Brush(Color.FromRgb(0xE6,0xE0,0xEC)):Brushes.Transparent;
    Chip.BorderBrush=Selected?Selected?DashboardTheme.Brush(DashboardTheme.CardBorder):Brushes.Transparent:Brushes.Transparent;
    Chip.BorderThickness=new Thickness(1);
    label.Foreground=DashboardTheme.Brush(Selected?DashboardTheme.CardText:DashboardTheme.SubText);
    label.FontWeight=Selected?FontWeights.SemiBold:FontWeights.Normal;
   }
  }

  // 控制器回包入口（root 在 Changed 上调用）。查询中的旧 Range 响应一律丢弃；
  // 非查询期收到不同 Range 的快照视为过期数据：不清掉最新选择，仅提示未更新。
  public void Update(TokenUsageSnapshot snapshot){
   if(snapshot==null)return;
   if(SelectedRange==null){
    SelectedRange=snapshot.Range; // 构造后首个快照：采纳其范围
   } else if(snapshot.Range!=SelectedRange){
    if(_querying)return;          // 旧响应绝不清掉最新选择
    ShowStaleNote();
    return;
   }
   _querying=false;
   for(int i=0;i<_chips.Count;i++)_chips[i].Selected=_chips[i].Range==snapshot.Range;

   bool unavailable=!snapshot.IsAvailable;
   bool showError=unavailable||!String.IsNullOrEmpty(snapshot.Error)&&!(_compact&&snapshot.IsDemo);
   _errorText.Visibility=showError?Visibility.Visible:Visibility.Collapsed;
   _rangeHint.Visibility=_compact&&showError?Visibility.Collapsed:Visibility.Visible;
   if(showError){
    _errorText.Foreground=DashboardTheme.Brush(snapshot.IsDemo?DashboardTheme.HintText:DashboardTheme.Warn);
    _errorText.Text=_compact?(snapshot.IsDemo?"虚构演示":snapshot.IsPartial?"部分统计 · 详见悬停":"统计异常 · 详见悬停"):ErrorLine(snapshot);
    _errorText.ToolTip=snapshot.Error; // 完整错误始终可读
   } else _errorText.ToolTip=null;

   if(unavailable||!snapshot.TotalTokens.HasValue){
    _totalText.Text="未知";
    _totalText.Foreground=DashboardTheme.Brush(DashboardTheme.Unknown);
   } else {
    _totalText.Text=(snapshot.IsDemo?"演示 · ":"合计 · ")+FormatTokens(snapshot.TotalTokens.Value);
    _totalText.Foreground=DashboardTheme.Brush(DashboardTheme.CardText);
   }
   _totalText.ToolTip="启用监测账号的账号池合计；与柱图同源（合计恒等于柱高之和）。\n来源："+snapshot.Source;

   string hint=RangeHint(snapshot);
   if(_rangeHint.Text!=hint)_rangeHint.Text=_compact?(snapshot.IsDemo?"虚构演示 · UTC":snapshot.IsPartial?"启用账号合计 · 部分":"启用账号合计 · UTC"):hint;
   _rangeHint.ToolTip=hint;

   if(unavailable||!snapshot.TodayTokens.HasValue){
    _todayText.Text="未知";
    _todayText.Foreground=DashboardTheme.Brush(DashboardTheme.Unknown);
   } else {
    _todayText.Text=FormatTokens(snapshot.TodayTokens.Value);
    _todayText.Foreground=DashboardTheme.Brush(DashboardTheme.CardText);
   }

   RenderBars(snapshot);
   _lastTotalText=_totalText.Text;
  }

  string ErrorLine(TokenUsageSnapshot s){
   string text=s.Error;
   if(String.IsNullOrEmpty(text))text=s.IsPartial?"部分统计：数字只含已成功账号；详见设置诊断。":null;
   if(text==null)return null;
   string prefix=s.IsDemo?"演示数据 · ":"";
   string partial=s.IsPartial?"（部分统计：数字只含已成功账号）":"";
   return prefix+text+partial;
  }

  string RangeHint(TokenUsageSnapshot s){
   if(!s.IsAvailable)return "Token 统计暂不可用；未知不等于零，详见错误说明。";
   bool hour=s.Granularity=="hour";
   string basis=hour?"小时桶 · UTC 整点锚定":"日界 UTC · 桶标签为站点会话时区";
   string coverage=s.CoverageStart.HasValue&&s.CoverageEnd.HasValue
    ?s.CoverageStart.Value.ToString(hour?"MM/dd HH:00":"MM/dd",CultureInfo.InvariantCulture)+" ~ "+s.CoverageEnd.Value.ToString(hour?"MM/dd HH:00":"MM/dd",CultureInfo.InvariantCulture)
    :"覆盖范围未知";
   string flags="";
   if(s.HistoryClipped)flags+=" · 最早记录可能被截断";
   if(s.OutOfWindowBuckets>0)flags+=" · 排除 "+s.OutOfWindowBuckets.ToString(CultureInfo.InvariantCulture)+" 个窗外桶";
   if(!s.IsComplete&&!s.IsDemo)flags+=" · 完整性未验证";
   if(s.IsDemo)flags=" · 虚构演示";
   return (s.IsDemo?"演示数据":"启用账号合计")+" · "+basis+" · "+coverage+flags;
  }

  // 真实可见柱图：每根 Border 按 Tokens/maxTokens 显式设 Height；
  // UniformGrid 均分实际可用宽度（不会溢出容器）；超过 MaxVisibleBars 的长历史按时序聚合。
  void RenderBars(TokenUsageSnapshot snapshot){
   _barHost.Children.Clear();
   if(!snapshot.IsAvailable||snapshot.Points==null||snapshot.Points.Count==0){
    _barHost.Children.Add(new TextBlock{
     Text=snapshot.IsAvailable?"快照没有可绘制的柱图数据。":"快照不可用，柱图留空；不把未知画成 0。",
     FontSize=10.5,Foreground=DashboardTheme.Brush(DashboardTheme.Unknown),
     HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
     TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Margin=new Thickness(8,0,8,0)
    });
    _barStart.Text="";_barEnd.Text="";
    return;
   }
   var points=snapshot.Points;
   int count=points.Count;
   bool hour=snapshot.Granularity=="hour";
   int perGroup=(int)Math.Ceiling(count/(double)(_compact?18:MaxVisibleBars));
   int groups=(int)Math.Ceiling(count/(double)perGroup);
   var sums=new long[groups];long max=0;
   for(int g=0;g<groups;g++){for(int i=g*perGroup;i<Math.Min(count,(g+1)*perGroup);i++)sums[g]+=points[i].Tokens;if(sums[g]>max)max=sums[g];}
   var grid=new UniformGrid{Rows=1,Columns=groups};
   for(int g=0;g<groups;g++){
    int start=g*perGroup,end=Math.Min(count,start+perGroup);
    long sum=sums[g];
    double ratio=max>0?(double)sum/max:0;
    double height=sum>0?Math.Max(2,ratio*ChartHeight):1.5; // 已知零桶给 1.5px 基线，不是未知
    var bar=new Border{
     Height=height,
     CornerRadius=new CornerRadius(2),
     VerticalAlignment=VerticalAlignment.Bottom,
     HorizontalAlignment=HorizontalAlignment.Stretch,
     Margin=new Thickness(1,0,1,0),
     Background=DashboardTheme.Brush(DashboardTheme.TokenBar(ratio)),
     ToolTip=BarToolTip(points[start],points[end-1],sum,hour,end-start>1)
    };
    grid.Children.Add(bar);
   }
   _barHost.Children.Add(grid);
   _barStart.Text=FormatTick(points[0].Day,hour);
   _barEnd.Text=FormatTick(points[count-1].Day,hour);
  }

  string BarToolTip(TokenUsagePoint first,TokenUsagePoint last,long sum,bool hour,bool merged){
   string span=first.Day==last.Day
    ?(hour?first.Day.ToString("MM/dd HH:00",CultureInfo.InvariantCulture)+"（UTC 整点）":first.Day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))
    :(hour
      ?first.Day.ToString("MM/dd HH:00",CultureInfo.InvariantCulture)+" ~ "+last.Day.ToString("MM/dd HH:00",CultureInfo.InvariantCulture)
      :first.Day.ToString("MM/dd",CultureInfo.InvariantCulture)+" ~ "+last.Day.ToString("MM/dd",CultureInfo.InvariantCulture));
   if(merged)span+="（相邻 "+Math.Max(1,(last.Day-first.Day).Days+(hour?1:1)).ToString(CultureInfo.InvariantCulture)+" 桶聚合）";
   return span+" · "+sum.ToString("N0",CultureInfo.InvariantCulture)+" tokens（启用账号合计）";
  }

  static string FormatTick(DateTime day,bool hour){
   return hour?day.ToString("MM/dd HH:00",CultureInfo.InvariantCulture):day.ToString("MM/dd",CultureInfo.InvariantCulture);
  }

  public static string FormatTokens(long tokens){
   double abs=Math.Abs((double)tokens);
   if(abs>=100000000)return (tokens/100000000.0).ToString("0.##",CultureInfo.InvariantCulture)+"亿";
   if(abs>=1000000)return (tokens/1000000.0).ToString("0.##",CultureInfo.InvariantCulture)+"M";
   if(abs>=10000)return (tokens/10000.0).ToString("0.##",CultureInfo.InvariantCulture)+"万";
   return tokens.ToString("N0",CultureInfo.InvariantCulture);
  }
 }

}
