using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuotaPet;

// Real WPF rendering, geometry and quota semantics, without live credentials.
class BubbleTests {
 static int count;
 static readonly string Output="verification-v7.4.3";
 static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);count++;}
 static void Pump(int milliseconds){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
 static UsageNotice Notice(bool start,string current,string detail){return new UsageNotice{Name="GPT",Started=start,CurrentQuota=current,Detail=detail};}
 static RenderTargetBitmap Render(UsageBubbleWindow window){
  window.Surface.Measure(new Size(300,144));window.Surface.Arrange(new Rect(0,0,300,144));window.Surface.UpdateLayout();
  var visual=new DrawingVisual();using(var dc=visual.RenderOpen())dc.DrawRectangle(new VisualBrush(window.Surface),null,new Rect(0,0,540,259.2));
  var image=new RenderTargetBitmap(540,260,96,96,PixelFormats.Pbgra32);image.Render(visual);return image;
 }
 static void Save(BitmapSource image,string name){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var file=File.Create(Path.Combine(Output,name)))encoder.Save(file);}
 static void Geometry(UsageBubbleWindow window){
  var l=window.CurrentLayout;foreach(var glyph in l.Glyphs)Check(UsageBubbleWindow.InsideFrame(glyph.Bounds),"inside tile frame: "+glyph.Key);
  Check(UsageBubbleWindow.FiveHourTile.Contains(l.FiveHourBounds)&&UsageBubbleWindow.SevenDayTile.Contains(l.SevenDayBounds),"values stay in their own tiles");
  Check(Math.Abs((l.PeriodFiveHourBounds.Top+l.PeriodFiveHourBounds.Height/2)-(l.PeriodSevenDayBounds.Top+l.PeriodSevenDayBounds.Height/2))<.01,"period labels align");
  Check(l.NameBounds.Right<184&&l.TitleBounds.IsEmpty||l.NameBounds.Right<l.TitleBounds.Left-12,"account and status stay separate");
  Check(l.FiveHourBounds.Top>l.PeriodFiveHourBounds.Bottom+6,"remaining has clear gap below period");
  Check(!l.IsVisible("currentLabel")&&!l.IsVisible("detailLabel")&&!l.IsVisible("detailNote"),"no extra label paragraphs on the tile");
  Check(UsageBubbleWindow.FiveHourProgress.Top>l.FiveHourBounds.Bottom+2&&UsageBubbleWindow.SevenDayProgress.Top>l.SevenDayBounds.Bottom+2,"progress remains below quota numbers");
  if(l.IsVisible("detailFiveHourValue"))Check(l.DetailFiveHourBounds.Top>UsageBubbleWindow.FiveHourProgress.Bottom+2,"consumption stays below progress without overlap");
 }
 [STAThread]static int Main(){string temporary=Path.Combine(Path.GetTempPath(),"QuotaPetTiles-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temporary;
  try{
   Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);
   var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Directory.CreateDirectory(Output);
   var window=new UsageBubbleWindow{ReducedMotion=true};
   window.SetNotice(Notice(true,"当前已用\n5h 12%\n7d 22%",null));
   var l=window.CurrentLayout;
   Check(l.FiveHour=="88%"&&l.SevenDay=="78%","start converts used to remaining independently");
   Check(l.Title=="使用中"&&l.Kind=="begin"&&!l.HasDetail,"start is compact and has no session delta");
   Check(window.Width==270&&Math.Abs(window.Height-129.6)<.01,"compact B reminder is 270 by 129.6 logical pixels");
   Check(l.CurrentValueFontSize*.9>=24&&l.CurrentValueFontSize>l.TitleFontSize,"remaining is the primary readable number");
   Check(!window.ShowActivated&&!window.ShowInTaskbar&&window.AllowsTransparency,"reminder does not steal focus or taskbar space");
   Geometry(window);var start=Render(window);Save(start,"usage-start.png");
   var pixels=new byte[540*260*4];start.CopyPixels(pixels,540*4,0);
   Check(pixels[3]==0&&pixels[(259*540+539)*4+3]==0,"rounded corners remain transparent");
   Check(pixels[(130*540+270)*4+3]>240,"card centre remains opaque");
   Check(UsageBubbleWindow.ProgressFraction(l.FiveHour)==.88&&UsageBubbleWindow.ProgressFraction(l.SevenDay)==.78,"progress matches displayed remaining independently");
   int barY=(int)((111+2)*1.8),filledX=(int)((24+109*.8)*1.8),emptyX=(int)((24+109*.95)*1.8);
   Check(Math.Abs(pixels[(barY*540+filledX)*4+2]-156)<8&&Math.Abs(pixels[(barY*540+emptyX)*4+2]-227)<8,"real pixels show proportional progress and empty track");
   window.SetNotice(Notice(false,"当前已用\n5h 14%\n7d 23%","本次约用\n5h +2%\n7d +1%"));l=window.CurrentLayout;
   Check(l.Title=="已完成"&&l.FiveHour=="86%"&&l.SevenDay=="77%","completion retains remaining as the primary values");
   Check(l.TextIs("detailFiveHourValue","↓2")&&l.TextIs("detailSevenDayValue","↓1"),"session consumption is a small decrease in percentage points");
   Check(l.ToolTipText.Contains("百分点")&&l.ToolTipText.Contains("估算")&&l.ToolTipText.Contains("本次约用"),"tooltip explains consumption units and uncertainty");
   Check(AutomationProperties.GetName(window.Surface).Contains("5h 剩余 86%")&&AutomationProperties.GetHelpText(window.Surface).Contains("+2%"),"accessible description has remaining and full session evidence");
   Geometry(window);var end=Render(window);Save(end,"usage-end.png");
   window.Settle();l=window.CurrentLayout;
   Check(l.Settled&&l.Title==String.Empty&&!l.IsVisible("title")&&!l.IsVisible("detailFiveHourValue"),"settling removes completion and delta from visible card");
   Check(l.FiveHour=="86%"&&l.SevenDay=="77%"&&l.ToolTipText.Contains("+2%"),"settling preserves remaining and hover detail");
   Check(UsageBubbleWindow.ProgressFraction(l.FiveHour)==.86&&UsageBubbleWindow.ProgressFraction(l.SevenDay)==.77,"settling keeps progress and remaining unchanged");
   var settled=Render(window);Save(settled,"usage-settled.png");
   window.SetNotice(Notice(true,"当前已用\n5h 0%\n7d 130.5%",null));
   Check(window.CurrentLayout.FiveHour=="100%"&&window.CurrentLayout.SevenDay=="0%","unused and overspent quotas map to 100 and zero remaining");
   Check(UsageBubbleWindow.ProgressFraction(window.CurrentLayout.FiveHour)==1&&UsageBubbleWindow.ProgressFraction(window.CurrentLayout.SevenDay)==0,"progress supports full and exhausted quotas");
   window.SetNotice(Notice(true,"当前剩余\n5h 88%\n7d 78%",null));
   Check(window.CurrentLayout.FiveHour=="88%"&&window.CurrentLayout.SevenDay=="78%","already-remaining text is not inverted twice");
   foreach(string invalid in new[]{"NaN%","Infinity%","-2%","未知","0","","周期未知"}){
    window.SetNotice(Notice(true,"当前已用\n5h "+invalid+"\n7d 100%",null));
    Check(window.CurrentLayout.FiveHour=="—"&&window.CurrentLayout.SevenDay=="0%","invalid input stays unknown, valid exhausted sibling stays zero: "+invalid);
   }
   window.SetNotice(Notice(false,"当前已用\n5h 未知\n7d 22%","本次用量未知\n采样中断"));l=window.CurrentLayout;
   Check(l.FiveHour=="—"&&l.SevenDay=="78%"&&!l.IsVisible("detailFiveHourValue"),"interruption never fabricates consumption");
   Check(l.ToolTipText.Contains("采样中断")&&l.ToolTipText.Contains("额度未知"),"unknown reasons remain reachable by hover");
   Check(!UsageBubbleWindow.ProgressFraction(l.FiveHour).HasValue&&UsageBubbleWindow.ProgressFraction(l.SevenDay)==.78,"unknown progress stays empty without affecting valid sibling");
   Geometry(window);var unknown=Render(window);Save(unknown,"usage-unknown.png");
   window.SetNotice(Notice(false,"当前已用\n5h 16%\n7d 24%","本次用量\n5h 跨周期\n7d +1.25%"));
   Check(!window.CurrentLayout.IsVisible("detailFiveHourValue")&&window.CurrentLayout.TextIs("detailSevenDayValue","↓1.25"),"cross-cycle window cannot hide valid sibling change or invent its own");
   Check(window.CurrentLayout.ToolTipText.Contains("跨周期"),"cycle reason remains available in tooltip");
   window.SetNotice(Notice(false,"当前已用\n5h 12%\n7d 22%","本次用量\n未观察到增加"));
   Check(!window.CurrentLayout.IsVisible("detailFiveHourValue")&&window.CurrentLayout.ToolTipText.Contains("未观察到增加"),"unchanged samples are not described as exact zero consumption");
   var longNotice=Notice(false,"当前已用\n5h 12.25%\n7d 22.45%","额度净增（估算）\n5h +123456.78%\n7d +0.35%");longNotice.Name="很长的账号昵称_ABCDEFGHIJKLMNOPQRSTUVWXYZ😀";window.SetNotice(longNotice);
   Check(window.CurrentLayout.NameTrimmed&&window.NameToolTip==longNotice.Name&&window.Surface.ToolTip.ToString().Contains(longNotice.Name),"long name trims in header and stays complete on hover");
   Check(window.CurrentLayout.TextIs("detailFiveHourValue","↓123456.78"),"large positive delta is fitted without losing precision");
   Geometry(window);Save(Render(window),"usage-long-name.png");
   var boundary=DateTimeOffset.UtcNow;
   var sample=new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=12,ResetsAt=boundary.AddHours(2)},SevenDay=new QuotaWindow{UsedPercent=22,ResetsAt=boundary.AddDays(5)}};
   window.SetNotice(new UsageNotice{Name="GPT",Started=true,CurrentSample=sample,SampleBoundary=boundary,CurrentQuota="当前已用\n5h 99%\n7d 99%"});
   Check(window.CurrentLayout.FiveHour=="88%"&&window.CurrentLayout.ToolTipText.Contains("5h 重置：")&&window.CurrentLayout.ToolTipText.Contains("周 重置："),"boundary sample supplies remaining and hover reset times");
   sample.Stale=true;window.SetNotice(new UsageNotice{CurrentSample=sample,SampleBoundary=boundary});
   Check(window.CurrentLayout.FiveHour=="88%"&&window.CurrentLayout.SevenDay=="78%"&&window.CurrentLayout.ReferenceSample&&window.CurrentLayout.ToolTipText.Contains("仅供参考"),"old server samples remain visible but are explicitly marked as reference values");
   sample.Stale=false;sample.FiveHour.UpdatedAt=boundary.AddMinutes(-2);sample.SevenDay.ResetsAt=boundary.AddSeconds(-1);
   window.SetNotice(new UsageNotice{CurrentSample=sample,SampleBoundary=boundary});
   Check(window.CurrentLayout.FiveHour=="88%"&&window.CurrentLayout.SevenDay=="78%"&&window.CurrentLayout.ReferenceSample&&window.CurrentLayout.ToolTipText.Contains("等待更新"),"old and elapsed windows retain the last server snapshot and explicit reference warning");
   Geometry(window);Save(Render(window),"usage-old-sample.png");
   var resetNow=DateTimeOffset.UtcNow;
   var resetUnused=Sub2Client.ParseUsage(7,"GPT No limit",Sub2Client.Unwrap("{\"five_hour\":{\"utilization\":0,\"resets_at\":\"2000-01-01T00:00:00Z\"},\"seven_day\":{\"utilization\":11},\"updated_at\":\""+resetNow.ToString("o",CultureInfo.InvariantCulture)+"\"}"));
   window.SetNotice(new UsageNotice{AccountId=7,Name="GPT No limit",Started=true,CurrentSample=resetUnused,SampleBoundary=resetNow});
   Check(window.CurrentLayout.FiveHour=="100%"&&window.CurrentLayout.SevenDay=="89%","reset unused account renders 100 percent beside the unchanged weekly balance");
   Check(UsageBubbleWindow.ProgressFraction(window.CurrentLayout.FiveHour)==1&&UsageBubbleWindow.ProgressFraction(window.CurrentLayout.SevenDay)==.89,"reset unused quota has a full bar and independent weekly progress");
   Geometry(window);var resetImage=Render(window);Save(resetImage,"usage-reset-unused.png");
   var resetPixels=new byte[540*260*4];resetImage.CopyPixels(resetPixels,540*4,0);
   Check(Math.Abs(resetPixels[(barY*540+emptyX)*4+2]-156)<8,"real reset screenshot fills the progress track through the final 95 percent");
   resetUnused.FiveHour.UsedPercent=null;
   window.SetNotice(new UsageNotice{CurrentSample=resetUnused,SampleBoundary=resetNow});
   Check(window.CurrentLayout.FiveHour=="—"&&window.CurrentLayout.SevenDay=="89%","missing utilization after reset is still unknown rather than invented full quota");
   var culture=CultureInfo.CurrentCulture;
   try{CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("de-DE");window.SetNotice(Notice(false,"当前已用\n5h 12,25%\n7d 22,5%","本次约用\n5h +1,25%\n7d +0,5%"));Check(window.CurrentLayout.FiveHour=="87,75%"&&window.CurrentLayout.TextIs("detailFiveHourValue","↓1,25"),"decimal comma data stays accurate");}
   finally{CultureInfo.CurrentCulture=culture;}
   // Real visible-time transition, not just an invocation of the timer callback.
   window.SetNotice(Notice(false,"当前已用\n5h 14%\n7d 23%","本次约用\n5h +2%\n7d +1%"));
   var settle=(DispatcherTimer)typeof(UsageBubbleWindow).GetField("settleTimer",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(window);
   Check(!settle.IsEnabled,"unseen or deferred completion does not consume its display time");
   window.Show();Check(settle.IsEnabled,"visible completion starts settling timer");settle.Interval=TimeSpan.FromMilliseconds(30);Pump(100);
   Check(window.CurrentLayout.Settled&&!settle.IsEnabled,"visible completion settles through the actual dispatcher timer");
   window.SetNotice(Notice(true,"当前已用\n5h 12%\n7d 22%",null));Check(!settle.IsEnabled&&!window.CurrentLayout.Settled,"next start cancels previous completion timer");
   window.ReducedMotion=false;var indicator=(SolidColorBrush)typeof(UsageBubbleWindow).GetField("activeIndicator",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(window);
   Check(indicator.HasAnimatedProperties,"active status gently pulses");window.ReducedMotion=true;Check(!indicator.HasAnimatedProperties,"reduced motion keeps indicator steady");
   window.Hide();Check(!indicator.HasAnimatedProperties&&!settle.IsEnabled,"hiding releases transient animations and timers");
   var sheet=new DrawingVisual();using(var dc=sheet.RenderOpen()){
    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF6,0xF3,0xF9)),null,new Rect(0,0,1180,720));
    string[] labels={"使用中","已完成 · 本次变化","收起状态后","采样不足"};BitmapSource[] images={start,end,settled,unknown};
    for(int i=0;i<4;i++){double x=30+(i%2)*580,y=40+(i/2)*340;
     dc.DrawText(new FormattedText(labels[i],CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,new Typeface(PetFonts.Body,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),17,new SolidColorBrush(Color.FromRgb(0x70,0x5F,0x80)),1.0),new Point(x,y));
     dc.DrawImage(images[i],new Rect(x,y+32,540,260));}
   }
   var combined=new RenderTargetBitmap(1180,720,96,96,PixelFormats.Pbgra32);combined.Render(sheet);Save(combined,"usage-tile-states.png");
   window.Close();app.Shutdown();Console.WriteLine("TOTAL BUBBLE: "+count+" passed");return 0;
  }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
  finally{Store.TestDirectory=null;if(Directory.Exists(temporary))try{Directory.Delete(temporary,true);}catch{}}
 }
}
