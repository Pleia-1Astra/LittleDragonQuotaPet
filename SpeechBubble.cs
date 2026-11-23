using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace QuotaPet {
 public sealed class SpeechBubbleGlyph {
  public string Key {get;private set;} public string Text {get;private set;} public string FullText {get;private set;}
  public Rect Bounds {get;private set;} public double FontSize {get;private set;} public bool Trimmed {get;private set;}
  public double CenterX {get{return Bounds.IsEmpty?Double.NaN:Bounds.Left+Bounds.Width/2;}}
  public double CenterY {get{return Bounds.IsEmpty?Double.NaN:Bounds.Top+Bounds.Height/2;}}
  public SpeechBubbleGlyph(string key,string text,string fullText,Rect bounds,double size,bool trimmed){Key=key;Text=text;FullText=fullText;Bounds=bounds;FontSize=size;Trimmed=trimmed;}
 }
 // The layout is also the source of the accessible summary and real-pixel tests.
 public sealed class SpeechBubbleLayout {
  readonly List<SpeechBubbleGlyph> glyphs=new List<SpeechBubbleGlyph>();
  readonly ReadOnlyCollection<SpeechBubbleGlyph> view;
  public SpeechBubbleLayout(){view=new ReadOnlyCollection<SpeechBubbleGlyph>(glyphs);}
  public string Kind,AccountName,Title,CurrentLabel,DetailLabel,FiveHour,SevenDay,DetailFiveHour,DetailSevenDay,DetailNote,AccessibleText,ToolTipText;
  public bool HasDetail,HasDetailColumns,NameTrimmed,IsActive,Settled,ReferenceSample;
  public double NameFontSize,TitleFontSize,CurrentLabelFontSize,DetailLabelFontSize,PeriodFontSize,CurrentValueFontSize,DetailValueFontSize,NoteFontSize,CloseFontSize;
  public Rect NameBounds,TitleBounds,CurrentLabelBounds,DetailLabelBounds,DetailNoteBounds,CloseBounds;
  public Rect PeriodFiveHourBounds,PeriodSevenDayBounds,ClockBounds,CalendarBounds;
  public Rect FiveHourBounds,SevenDayBounds,DetailFiveHourBounds,DetailSevenDayBounds;
  public IList<SpeechBubbleGlyph> Glyphs {get{return view;}}
  public SpeechBubbleGlyph Find(string key){foreach(var glyph in glyphs)if(glyph.Key==key)return glyph;return null;}
  public bool IsVisible(string key){return Find(key)!=null;}
  public bool TextIs(string key,string value){var glyph=Find(key);return glyph!=null&&glyph.Text==value;}
  internal void Reset(){glyphs.Clear();NameBounds=TitleBounds=CurrentLabelBounds=DetailLabelBounds=DetailNoteBounds=CloseBounds=PeriodFiveHourBounds=PeriodSevenDayBounds=ClockBounds=CalendarBounds=FiveHourBounds=SevenDayBounds=DetailFiveHourBounds=DetailSevenDayBounds=Rect.Empty;}
  internal Rect Add(string key,string text,string full,Rect bounds,double size,bool trimmed){if(!bounds.IsEmpty)glyphs.Add(new SpeechBubbleGlyph(key,text,full,bounds,size,trimmed));return bounds;}
 }
 // B: two quiet side-by-side quota tiles. All dimensions are logical WPF pixels;
 // The v7.4.0 compact layout is retained, with remaining-quota progress bars.
 public sealed class UsageBubbleWindow:Window {
  public const double CanvasWidth=300,CanvasHeight=144;
  public const double CenterX=150,CenterY=72,RadiusX=150,RadiusY=72;
  public const double ColumnLeft=78.5,ColumnRight=221.5;
  public static readonly Rect FiveHourTile=new Rect(12,44,133,88),SevenDayTile=new Rect(155,44,133,88);
  static readonly Brush Fill=Brush(0xFC,0xFA,0xFE),TileFill=Brush(0xF1,0xED,0xF7),InkBrush=Brush(0x39,0x31,0x42),Secondary=Brush(0x8C,0x76,0x9F),FrameStroke=Brush(0xE4,0xDC,0xEC),Inactive=Brush(0x91,0xAA,0x9B);
  public static readonly Rect FiveHourProgress=new Rect(24,111,109,4),SevenDayProgress=new Rect(167,111,109,4);
  static readonly Brush ProgressTrack=Brush(0xE3,0xDA,0xED),ProgressFill=Brush(0x9C,0x84,0xBB);
  static readonly Pen FramePen=CreatePen(FrameStroke,1,false),CheckPen=CreatePen(Inactive,1.6,true);
  static readonly CultureInfo ZhCulture=CultureInfo.GetCultureInfo("zh-CN");
  static readonly Dictionary<FontFamily,Typeface> TypefaceCache=new Dictionary<FontFamily,Typeface>();
  static Pen CreatePen(Brush brush,double thickness,bool round){var pen=new Pen(brush,thickness);if(round){pen.StartLineCap=PenLineCap.Round;pen.EndLineCap=PenLineCap.Round;}pen.Freeze();return pen;}
  static Typeface CachedTypeface(FontFamily family){Typeface tf;if(!TypefaceCache.TryGetValue(family,out tf)){tf=new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);TypefaceCache[family]=tf;}return tf;}
  readonly BubbleSurface surface;
  readonly TextBlock nameModel=new TextBlock(),titleModel=new TextBlock(),labelModel=new TextBlock(),detailLabelModel=new TextBlock();
  readonly DispatcherTimer settleTimer;
  readonly SolidColorBrush activeIndicator=new SolidColorBrush(Color.FromRgb(0x9C,0x84,0xBB));
  SpeechBubbleLayout layout;
  bool reducedMotion;
  public UsageBubbleWindow(){
   WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
   ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;ShowActivated=false;Focusable=false;
   Width=270;Height=129.6;Title="小龙娘 · 额度提醒";
   surface=new BubbleSurface{Indicator=activeIndicator};
   Content=new Viewbox{Stretch=Stretch.Uniform,Child=surface};
   ToolTipService.SetInitialShowDelay(surface,200);ToolTipService.SetShowDuration(surface,15000);
   settleTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
   settleTimer.Tick+=delegate{Settle();};
   IsVisibleChanged+=delegate{UpdateTimers();};
   Closed+=delegate{settleTimer.Stop();activeIndicator.BeginAnimation(System.Windows.Media.Brush.OpacityProperty,null);};
   MouseLeftButtonUp+=delegate{ActiveClose();};
  }
  public event EventHandler Dismissed;
  public FrameworkElement Surface {get{return surface;}}
  public SpeechBubbleLayout CurrentLayout {get{return layout;}}
  public string RenderedName {get{return nameModel.Text;}}
  public string RenderedDetail {get{return layout==null?String.Empty:layout.DetailLabel+" "+layout.DetailFiveHour+" "+layout.DetailSevenDay+" "+layout.DetailNote;}}
  public string NameToolTip {get;private set;}
  public TextBlock DiagnosticName {get{return nameModel;}}
  public TextBlock DiagnosticTitle {get{return titleModel;}}
  public TextBlock DiagnosticDetailLabel {get{return detailLabelModel;}}
  public TextBlock DiagnosticCurrentLabel {get{return labelModel;}}
  public bool ReducedMotion {get{return reducedMotion;}set{reducedMotion=value;UpdateTimers();}}
  public void ActiveClose(){Hide();var handler=Dismissed;if(handler!=null)handler(this,EventArgs.Empty);}
  public void SetNotice(UsageNotice notice){
   settleTimer.Stop();
   if(notice==null)notice=new UsageNotice();
   layout=new SpeechBubbleLayout{AccountName=notice.Name??String.Empty,Title=notice.Started?"使用中":"已完成",Kind=notice.Started?"begin":"end",IsActive=notice.Started,CurrentLabel="剩余",HasDetail=!notice.Started&&!String.IsNullOrEmpty(notice.Detail)};
   string current=notice.CurrentSample!=null?UsageSessionTracker.Current(notice.CurrentSample,notice.SampleBoundary):notice.CurrentQuota;
   string currentLabel,five,seven,note;bool columns;
   Parse(current,"当前已用",out currentLabel,out five,out seven,out note,out columns);
   bool remaining=currentLabel.IndexOf("剩余",StringComparison.Ordinal)>=0;
   layout.FiveHour=Remaining(five,remaining);layout.SevenDay=Remaining(seven,remaining);
   if(notice.CurrentSample!=null){
    var sample=notice.CurrentSample;double? f=QuotaPresentation.Remaining(sample,sample.FiveHour),s=QuotaPresentation.Remaining(sample,sample.SevenDay);
    layout.ReferenceSample=sample.SamplingWarning||QuotaPresentation.IsReference(sample,DateTimeOffset.UtcNow)||(f.HasValue&&layout.FiveHour=="—")||(s.HasValue&&layout.SevenDay=="—");
    layout.FiveHour=f.HasValue?f.Value.ToString("0.##",CultureInfo.CurrentCulture)+"%":"—";layout.SevenDay=s.HasValue?s.Value.ToString("0.##",CultureInfo.CurrentCulture)+"%":"—";
   }
   if(layout.HasDetail)Parse(notice.Detail,"本次用量",out layout.DetailLabel,out layout.DetailFiveHour,out layout.DetailSevenDay,out layout.DetailNote,out layout.HasDetailColumns);
   string tip=layout.AccountName+"\n"+(notice.Started?(notice.AlreadyActive?"检测时已在使用":"使用中"):"已完成")+"\n5h 剩余 "+layout.FiveHour+"\n周剩余 "+layout.SevenDay;
   if(notice.CurrentSample!=null){tip+="\n"+ResetTip("5h",notice.CurrentSample.FiveHour)+"\n"+ResetTip("周",notice.CurrentSample.SevenDay)+"\n"+QuotaPresentation.Hint(notice.CurrentSample,DateTimeOffset.UtcNow);if(notice.CurrentSample.SamplingWarning)tip+="\n"+notice.CurrentSample.CapabilityHint;if(layout.ReferenceSample)tip+="\n旧采样仅供参考，不用于本次消耗估算。";}
   if(layout.FiveHour=="—"||layout.SevenDay=="—")tip+="\n— 表示额度未知，等待有效采样";
   if(layout.HasDetail)tip+="\n"+notice.Detail+"\n↓ 表示本次观测的额度变化（百分点，估算）";
   layout.ToolTipText=tip;
   RefreshLayout();UpdateTimers();
  }
  // Invoked after four visible seconds of a finish notice. Keep its full sampling
  // explanation in the tooltip, but return the card itself to just quota values.
  internal void Settle(){settleTimer.Stop();if(layout==null||layout.IsActive)return;layout.Settled=true;layout.Title=String.Empty;RefreshLayout();}
  void UpdateTimers(){
   activeIndicator.BeginAnimation(System.Windows.Media.Brush.OpacityProperty,null);activeIndicator.Opacity=1;
   if(!IsVisible||layout==null){settleTimer.Stop();return;}
   if(layout.IsActive&&!ReducedMotion)activeIndicator.BeginAnimation(System.Windows.Media.Brush.OpacityProperty,new DoubleAnimation(.45,1,TimeSpan.FromSeconds(.9)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
   if(!layout.IsActive&&!layout.Settled)settleTimer.Start();
  }
  void RefreshLayout(){
   Build(layout);layout.AccessibleText=layout.AccountName+" "+layout.Title+(layout.ReferenceSample?" 旧采样，仅供参考":"")+" 5h 剩余 "+layout.FiveHour+" 周剩余 "+layout.SevenDay;
   if(layout.HasDetail&&!layout.Settled)layout.AccessibleText+=" "+layout.DetailLabel+" 5h "+layout.DetailFiveHour+" 周 "+layout.DetailSevenDay+" "+layout.DetailNote;
   nameModel.Text=layout.AccountName;nameModel.FontSize=layout.NameFontSize;
   titleModel.Text=layout.Title;titleModel.FontSize=layout.TitleFontSize;labelModel.Text=layout.CurrentLabel;detailLabelModel.Text=layout.DetailLabel??String.Empty;
   NameToolTip=layout.NameTrimmed?layout.AccountName:null;surface.ToolTip=layout.ToolTipText;
   AutomationProperties.SetName(surface,layout.AccessibleText);AutomationProperties.SetHelpText(surface,layout.ToolTipText);
   surface.Layout=layout;surface.InvalidateVisual();
  }
  static string ResetTip(string period,QuotaWindow window){return period+" 重置："+(window==null||!window.ResetsAt.HasValue?"未知":window.ResetsAt.Value<=DateTimeOffset.UtcNow?"等待更新":window.ResetsAt.Value.ToLocalTime().ToString("MM-dd HH:mm",CultureInfo.CurrentCulture));}
  static bool Percent(string value,out double number){
   number=0;if(String.IsNullOrWhiteSpace(value)||!value.EndsWith("%",StringComparison.Ordinal))return false;
   string text=value.Substring(0,value.Length-1).Trim();
   if(!Double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out number)&&!Double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out number))return false;
   return !Double.IsNaN(number)&&!Double.IsInfinity(number)&&number>=0;
  }
  static string Remaining(string value,bool alreadyRemaining){double number;if(!Percent(value,out number))return "—";return Math.Max(0,Math.Min(100,alreadyRemaining?number:100-number)).ToString("0.##",CultureInfo.CurrentCulture)+"%";}
  static string Delta(string value){double number;return Percent(value,out number)&&number>0?"↓"+number.ToString("0.##",CultureInfo.CurrentCulture):String.Empty;}
  static void Parse(string text,string fallback,out string label,out string five,out string seven,out string note,out bool columns){
   label=null;five=seven=null;columns=false;var extras=new List<string>();
   foreach(string row in (text??String.Empty).Replace("\r",String.Empty).Split('\n'))foreach(string piece in row.Split(new[]{" · "},StringSplitOptions.None)){
    string part=piece.Trim();if(part.Length==0)continue;
    if(part=="5h"||part.StartsWith("5h ",StringComparison.Ordinal)){five=part.Substring(2).Trim();columns=true;}
    else if(part=="7d"||part.StartsWith("7d ",StringComparison.Ordinal)){seven=part.Substring(2).Trim();columns=true;}
    else if(label==null)label=part;else extras.Add(part);
   }
   label=label??fallback;five=five??"未知";seven=seven??"未知";note=String.Join(" ",extras.ToArray());
  }
  public static bool InsideFrame(Rect bounds){return bounds.IsEmpty||new Rect(4,4,292,136).Contains(bounds);}
  public static bool InsideFrame(Rect bounds,double cx,double cy,double rx,double ry,double factor){return InsideFrame(bounds);}
  static void Build(SpeechBubbleLayout l){
   l.Reset();l.NameFontSize=15;l.TitleFontSize=11;l.PeriodFontSize=11;l.CloseFontSize=15;
   string name=Ellipsize(l.AccountName,PetFonts.Body,15,163);l.NameTrimmed=name!=l.AccountName;
   l.NameBounds=Put(l,"name",name,l.AccountName,PetFonts.Body,15,14,23,163,false);
   if(!String.IsNullOrEmpty(l.Title))l.TitleBounds=Put(l,"title",l.Title,l.Title,PetFonts.Body,11,270,23,65,true);
   l.CloseBounds=Put(l,"close","×","关闭提醒",PetFonts.Body,15,291,22,13,true);
   l.PeriodFiveHourBounds=Put(l,"periodFiveHour",l.ReferenceSample?"5h 剩余 ·":"5h 剩余","5 小时剩余额度",PetFonts.Body,11,24,61,109,false);
   l.PeriodSevenDayBounds=Put(l,"periodSevenDay",l.ReferenceSample?"周剩余 ·":"周剩余","每周剩余额度",PetFonts.Body,11,167,61,109,false);
   double size=Math.Min(Fit(l.FiveHour,PetFonts.Digits,35,109),Fit(l.SevenDay,PetFonts.Digits,35,109));l.CurrentValueFontSize=size;
   l.FiveHourBounds=Put(l,"fiveHourValue",l.FiveHour,l.FiveHour,PetFonts.Digits,size,24,94,109,false);
   l.SevenDayBounds=Put(l,"sevenDayValue",l.SevenDay,l.SevenDay,PetFonts.Digits,size,167,94,109,false);
   if(l.HasDetail&&!l.Settled){
    string five=Delta(l.DetailFiveHour),seven=Delta(l.DetailSevenDay);l.DetailValueFontSize=11;
    l.DetailFiveHourBounds=Put(l,"detailFiveHourValue",five,l.DetailFiveHour,PetFonts.Body,11,133,124,109,true);
    l.DetailSevenDayBounds=Put(l,"detailSevenDayValue",seven,l.DetailSevenDay,PetFonts.Body,11,276,124,109,true);
   }
  }
  static Rect Put(SpeechBubbleLayout l,string key,string text,string full,FontFamily family,double size,double x,double cy,double max,bool right){
   if(String.IsNullOrEmpty(text))return Rect.Empty;size=Fit(text,family,size,max);
   var ink=Format(text,family,size,InkBrush).BuildGeometry(new Point()).Bounds;if(ink.IsEmpty)return Rect.Empty;
   return l.Add(key,text,full,new Rect(right?x-ink.Width:x,cy-ink.Height/2,ink.Width,ink.Height),size,text!=full);
  }
  static double WidthOf(string text,FontFamily family,double size){var bounds=Format(text??String.Empty,family,size,InkBrush).BuildGeometry(new Point()).Bounds;return bounds.IsEmpty?0:bounds.Width;}
  static double Fit(string text,FontFamily family,double size,double max){double width=WidthOf(text,family,size);return width>max?size*max/width:size;}
  static string Ellipsize(string text,FontFamily family,double size,double max){
   if(WidthOf(text,family,size)<=max)return text;
   var elements=StringInfo.ParseCombiningCharacters(text);int low=0,high=elements.Length;string best="…";
   while(low<=high){int mid=low+(high-low)/2;string candidate=text.Substring(0,mid==elements.Length?text.Length:elements[mid])+"…";if(WidthOf(candidate,family,size)<=max){best=candidate;low=mid+1;}else high=mid-1;}return best;
  }
  static FormattedText Format(string text,FontFamily family,double size,Brush brush){return new FormattedText(text,ZhCulture,FlowDirection.LeftToRight,CachedTypeface(family),Math.Max(1,size),brush,1.0);}
  internal static double? ProgressFraction(string remaining){double value;return Percent(remaining,out value)?(double?)Math.Max(0,Math.Min(1,value/100)):null;}
  static void DrawProgress(DrawingContext dc,Rect bounds,string remaining){
   dc.DrawRoundedRectangle(ProgressTrack,null,bounds,2,2);
   var fraction=ProgressFraction(remaining);
   if(fraction.HasValue&&fraction.Value>0)dc.DrawRoundedRectangle(ProgressFill,null,new Rect(bounds.Left,bounds.Top,bounds.Width*fraction.Value,bounds.Height),2,2);
  }
  internal static void Paint(DrawingContext dc,SpeechBubbleLayout l,Brush indicator){
   dc.DrawRoundedRectangle(Fill,FramePen,new Rect(.5,.5,299,143),15,15);
   dc.DrawRoundedRectangle(TileFill,null,FiveHourTile,10,10);dc.DrawRoundedRectangle(TileFill,null,SevenDayTile,10,10);
   if(l==null)return;
   DrawProgress(dc,FiveHourProgress,l.FiveHour);DrawProgress(dc,SevenDayProgress,l.SevenDay);
   if(!String.IsNullOrEmpty(l.Title)){
    if(l.IsActive)dc.DrawEllipse(indicator,null,new Point(225,23),2.5,2.5);
    else {dc.DrawLine(CheckPen,new Point(225,23),new Point(227,25));dc.DrawLine(CheckPen,new Point(227,25),new Point(231,20));}
   }
   foreach(var glyph in l.Glyphs){
    bool value=glyph.Key=="fiveHourValue"||glyph.Key=="sevenDayValue";
    var brush=value||glyph.Key=="name"?InkBrush:Secondary;var family=value?PetFonts.Digits:PetFonts.Body;
    var text=Format(glyph.Text,family,glyph.FontSize,brush);var ink=text.BuildGeometry(new Point()).Bounds;
    dc.DrawText(text,new Point(glyph.Bounds.Left-ink.Left,glyph.Bounds.Top-ink.Top));
   }
  }
  static Brush Brush(byte r,byte g,byte b){var brush=new SolidColorBrush(Color.FromRgb(r,g,b));brush.Freeze();return brush;}
 }
 internal sealed class BubbleSurface:FrameworkElement {
  internal SpeechBubbleLayout Layout;internal Brush Indicator;
  protected override Size MeasureOverride(Size available){return new Size(UsageBubbleWindow.CanvasWidth,UsageBubbleWindow.CanvasHeight);}
  protected override Size ArrangeOverride(Size final){return new Size(UsageBubbleWindow.CanvasWidth,UsageBubbleWindow.CanvasHeight);}
  protected override void OnRender(DrawingContext dc){UsageBubbleWindow.Paint(dc,Layout,Indicator);}
 }
}
