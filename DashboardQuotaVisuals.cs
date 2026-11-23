using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace QuotaPet {
 public sealed class DashboardAccountStatus {
  public int Id {get;private set;}
  public string Name {get;private set;}
  public string Status {get;private set;}
  public bool Disabled {get;private set;}
  public double? FiveRemaining {get;private set;}
  public double? SevenRemaining {get;private set;}
  public DateTimeOffset? FiveReset {get;private set;}
  public DateTimeOffset? SevenReset {get;private set;}
  public bool ReferenceSample {get;private set;}
  public string SampleHint {get;private set;}
  AccountQuota _account;
  public DashboardAccountStatus(int id){Id=id;}
  public static double? Remaining(double? used){return !used.HasValue||Double.IsNaN(used.Value)||Double.IsInfinity(used.Value)||used.Value<0?(double?)null:Math.Max(0,100-used.Value);}
  public void Update(string name,string status,bool disabled,AccountQuota account){
   bool valid=!disabled&&account!=null&&String.IsNullOrEmpty(account.Error);
   _account=account;SampleHint=QuotaPresentation.Hint(account,DateTimeOffset.UtcNow)+(account!=null&&account.SamplingWarning?"\n"+account.CapabilityHint:"");ReferenceSample=valid&&(QuotaPresentation.IsReference(account,DateTimeOffset.UtcNow)||account.SamplingWarning);
   Name=name;Status=status;Disabled=disabled;QuotaAvailable=account!=null&&account.QuotaAvailable;AccountScope=account!=null&&account.RestrictedScope;CapabilityHint=account==null?null:account.CapabilityHint;
   FiveRemaining=valid?QuotaPresentation.Remaining(account,account.FiveHour):null;
   SevenRemaining=valid?QuotaPresentation.Remaining(account,account.SevenDay):null;
   FiveReset=valid&&account.FiveHour!=null?account.FiveHour.ResetsAt:null;
   SevenReset=valid&&account.SevenDay!=null?account.SevenDay.ResetsAt:null;
  }
  public void Tick(){ReferenceSample=!Disabled&&_account!=null&&String.IsNullOrEmpty(_account.Error)&&(QuotaPresentation.IsReference(_account,DateTimeOffset.UtcNow)||_account.SamplingWarning);SampleHint=QuotaPresentation.Hint(_account,DateTimeOffset.UtcNow)+(_account!=null&&_account.SamplingWarning?"\n"+_account.CapabilityHint:"");}
  public override string ToString(){return Name+" · ID "+Id+"\n"+Status+"\n5h 剩余 "+Percent(FiveRemaining)+" · 周剩余 "+Percent(SevenRemaining)+"\n"+SampleHint+(ModelHint());}
  string ModelHint(){return AccountScope&&!String.IsNullOrWhiteSpace(CapabilityHint)?"\n"+CapabilityHint:"";}
  bool QuotaAvailable{get;set;} bool AccountScope{get;set;} string CapabilityHint{get;set;}
  static string Percent(double? value){return value.HasValue?value.Value.ToString("0.##",CultureInfo.InvariantCulture)+"%":"未知";}
 }

 // One complete account per tile; no selector, nested status pane, or circular quota gauge.
 public sealed class DashboardAccountTile:Border {
  public readonly DashboardAccountStatus Model;
  readonly TextBlock _name;
  readonly TextBlock _sampleBadge;
  readonly Ellipse _activity;
  readonly Cycle _five,_seven;
  public DashboardAccountTile(int id){
   Model=new DashboardAccountStatus(id);CornerRadius=new CornerRadius(14);Padding=new Thickness(10,7,10,4);
   Background=PetTheme.Brush(0xF3,0xF0,0xF6);BorderBrush=DashboardTheme.Brush(DashboardTheme.CardBorder);BorderThickness=new Thickness(.6);
   var stack=new StackPanel();var header=new Grid{Margin=new Thickness(0,0,0,4)};
   header.ColumnDefinitions.Add(new ColumnDefinition());header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   _name=new TextBlock{FontSize=12,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=DashboardTheme.Brush(DashboardTheme.CardText)};header.Children.Add(_name);
   _sampleBadge=new TextBlock{Text="◷",FontSize=10,Foreground=PetTheme.Accent,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3,0,0,0),Visibility=Visibility.Collapsed};Grid.SetColumn(_sampleBadge,1);header.Children.Add(_sampleBadge);
   _activity=new Ellipse{Width=5,Height=5,Margin=new Thickness(5,0,0,0),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(_activity,2);header.Children.Add(_activity);stack.Children.Add(header);
   _five=new Cycle("5h剩余");_seven=new Cycle("周剩余");stack.Children.Add(_five.Content);stack.Children.Add(_seven.Content);Child=stack;
  }
  string _lastName,_lastStatus,_lastSummary;
  Brush _lastActivityFill;
  bool _lastReference;
  public void Update(string name,string status,bool disabled,AccountQuota account){
   Model.Update(name,status,disabled,account);
   if(_lastName!=name){_lastName=name;_name.Text=name;_name.ToolTip=name+" · ID "+Model.Id;}
   var activityFill=DashboardTheme.Brush(disabled?DashboardTheme.Unknown:status.StartsWith("正在使用")?DashboardTheme.ToolsText:status.StartsWith("空闲")?DashboardTheme.BarTrack:DashboardTheme.Warn);
   if(!Object.ReferenceEquals(_lastActivityFill,activityFill)){_lastActivityFill=activityFill;_activity.Fill=activityFill;}
   if(_lastStatus!=status){_lastStatus=status;_activity.ToolTip=status;}
   RefreshSampleDisplay();
  }
  void RefreshSampleDisplay(){
   if(_lastReference!=Model.ReferenceSample){_lastReference=Model.ReferenceSample;_sampleBadge.Visibility=Model.ReferenceSample?Visibility.Visible:Visibility.Collapsed;}
   if(!Object.Equals(_sampleBadge.ToolTip,Model.SampleHint))_sampleBadge.ToolTip=Model.SampleHint;
   string summary=Model.ToString();
   if(_lastSummary!=summary){_lastSummary=summary;ToolTip=summary;System.Windows.Automation.AutomationProperties.SetName(this,summary);}
   _five.Update(Model.FiveRemaining,Model.FiveReset,Model.ReferenceSample,Model.SampleHint,"服务端未提供 5h");
   _seven.Update(Model.SevenRemaining,Model.SevenReset,Model.ReferenceSample,Model.SampleHint,"服务端未提供周额度");
  }
  public void Tick(){Model.Tick();RefreshSampleDisplay();}
  public bool ReferenceBadgeVisible {get{return _sampleBadge.Visibility==Visibility.Visible;}}
  public string FiveText{get{return _five.Value.Text;}}
  public string SevenText{get{return _seven.Value.Text;}}
  public string FiveResetText{get{return _five.Reset.Text;}}
  public double FiveRatio{get{return _five.Ratio;}}
  public double SevenRatio{get{return _seven.Ratio;}}
  sealed class Cycle {
   public readonly StackPanel Content;
   public readonly TextBlock Value,Reset;
   readonly Grid _track;readonly Border _fill;
   public double Ratio;
   public Cycle(string label){
    Content=new StackPanel{Margin=new Thickness(0,0,0,3)};var row=new Grid();row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
    row.Children.Add(new TextBlock{Text=label,FontSize=11,Foreground=DashboardTheme.Brush(DashboardTheme.SubText),VerticalAlignment=VerticalAlignment.Center});
    Value=new TextBlock{FontFamily=PetFonts.Digits,FontSize=21,Foreground=DashboardTheme.Brush(DashboardTheme.CardText),HorizontalAlignment=HorizontalAlignment.Right};Grid.SetColumn(Value,1);row.Children.Add(Value);Content.Children.Add(row);
    _track=new Grid{Height=5,ClipToBounds=true};_fill=new Border{CornerRadius=new CornerRadius(2.5),HorizontalAlignment=HorizontalAlignment.Left,Background=DashboardTheme.Brush(DashboardTheme.ToolsText)};_track.Children.Add(_fill);
    _track.SizeChanged+=delegate{_fill.Width=Math.Max(0,_track.ActualWidth*Ratio);};
    Content.Children.Add(new Border{Child=_track,Background=DashboardTheme.Brush(DashboardTheme.BarTrack),CornerRadius=new CornerRadius(2.5),Margin=new Thickness(0,1,0,0)});
    Reset=new TextBlock{FontSize=9,Foreground=DashboardTheme.Brush(DashboardTheme.HintText),TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,3,0,0)};Content.Children.Add(Reset);
   }
   string _lastValueText,_lastValueTip,_lastResetText,_lastResetTip;
   double _lastRatio=-1;
   public void Update(double? remaining,DateTimeOffset? reset,bool reference,string hint,string missing){
    string valText=remaining.HasValue?remaining.Value.ToString("0.#",CultureInfo.InvariantCulture)+"%":"—";
    if(_lastValueText!=valText){_lastValueText=valText;Value.Text=valText;}
    string valTip=remaining.HasValue?(reference?"服务端旧采样剩余额度，仅供参考。\n":"剩余额度；按100%减服务端已用比例计算。\n")+hint:"额度未知；缺失、失败或停用，不当作0%。\n"+hint;
    if(_lastValueTip!=valTip){_lastValueTip=valTip;Value.ToolTip=valTip;}
    double ratio=remaining.HasValue?Math.Max(0,Math.Min(1,remaining.Value/100)):0;
    if(_lastRatio!=ratio){_lastRatio=ratio;Ratio=ratio;_fill.Width=Math.Max(0,_track.ActualWidth*Ratio);}
    string resetText=remaining.HasValue?ResetCountdown(reset):missing;
    if(_lastResetText!=resetText){_lastResetText=resetText;Reset.Text=resetText;}
    string resetTip=remaining.HasValue?(reset.HasValue?"服务端重置时间："+reset.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"):"服务端未提供有效重置时间。")+"\n"+hint:hint;
    if(_lastResetTip!=resetTip){_lastResetTip=resetTip;Reset.ToolTip=resetTip;}
   }
  }
  public static string ResetCountdown(DateTimeOffset? at){
   if(!at.HasValue)return "重置时间未知";var span=at.Value-DateTimeOffset.UtcNow;
   if(span.TotalSeconds<=0)return "等待重置更新";
   if(span.TotalDays>=1)return ((int)span.TotalDays)+"天"+(span.Hours>0?span.Hours+"小时":"")+"后重置";
   if(span.TotalHours>=1)return ((int)span.TotalHours)+"小时"+(span.Minutes>0?span.Minutes+"分":"")+"后重置";
   return Math.Max(1,(int)span.TotalMinutes)+"分钟后重置";
  }
 }
}
