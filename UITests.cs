using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuotaPet;
class UITests {
 static int count;
 sealed class StartupMemory:IStartupStore {public string Value;public bool Fail;public int Writes;public string Read(){if(Fail)throw new UnauthorizedAccessException();return Value;}public void Write(string value){if(Fail)throw new UnauthorizedAccessException();Writes++;Value=value;}public void Delete(){if(Fail)throw new UnauthorizedAccessException();Value=null;}}
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
 static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);count++;}
 static object Field(object target,string name){return target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).GetValue(target);}
 static void Call(object target,string name){target.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(target,new object[]{null,new RoutedEventArgs()});}
 static void Invoke(object target,string name,params object[] args){target.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(target,args);}
 static IList Rows(object settings){return (IList)Field(settings,"_editors");}
 static IEnumerable<T> Descendants<T>(DependencyObject obj) where T:DependencyObject {for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++){var child=VisualTreeHelper.GetChild(obj,i);if(child is T)yield return (T)child;foreach(var nested in Descendants<T>(child))yield return nested;}}
 static void CommitDesktop(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
 static void Set(object target,string name,object value){target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(target,value);}
 static TextBox Id(object row){return (TextBox)Field(row,"Id");}
 static TextBox Name(object row){return (TextBox)Field(row,"Name");}
 static bool InsideBubble(UsageBubbleWindow speech,FrameworkElement element){var canvas=(Canvas)((Viewbox)speech.Content).Child;var topLeft=element.TranslatePoint(new Point(0,0),canvas);return UsageBubbleWindow.InsideFrame(new Rect(topLeft,new Size(element.ActualWidth,element.ActualHeight)));}
 static void CheckBubbleTypography(UsageBubbleWindow speech){
  var layout=speech.CurrentLayout;Check(layout!=null,"bubble provides actual rendered glyph layout");
  foreach(var glyph in layout.Glyphs)Check(UsageBubbleWindow.InsideFrame(glyph.Bounds),"visible glyph inside rounded card: "+glyph.Key);
  Check(UsageBubbleWindow.FiveHourTile.Contains(layout.FiveHourBounds)&&UsageBubbleWindow.SevenDayTile.Contains(layout.SevenDayBounds),"remaining values stay inside separate tiles");
  Check(layout.NameBounds.Right<184&&(layout.TitleBounds.IsEmpty||layout.NameBounds.Right<layout.TitleBounds.Left-12),"account and status have a clear header gap");
  Check(Math.Abs((layout.PeriodFiveHourBounds.Top+layout.PeriodFiveHourBounds.Height/2)-(layout.PeriodSevenDayBounds.Top+layout.PeriodSevenDayBounds.Height/2))<.1,"quota labels share a row");
 }
 static void Render(Window window,string path){window.UpdateLayout();var b=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);b.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(b));using(var f=File.Create(path))encoder.Save(f);}
 [STAThread] static int Main(){Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);string temp=Path.Combine(Path.GetTempPath(),"QuotaPetUI-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temp;try{var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};using(var controller=new PetController(true)){
  var pet=new PetWindow(controller);pet.Show();pet.UpdateLayout();Check(pet.Icon!=null&&pet.Icon.IsFrozen,"pet window uses embedded dragon icon");var tray=(System.Windows.Forms.NotifyIcon)Field(pet,"_tray");Check(tray!=null&&tray.Visible&&tray.Icon!=null,"tray loads embedded dragon icon");using(var expectedStream=typeof(PetTheme).Assembly.GetManifestResourceStream("QuotaPet.Icon"))using(var expectedIcon=new System.Drawing.Icon(expectedStream,System.Windows.Forms.SystemInformation.SmallIconSize))using(var expectedBitmap=expectedIcon.ToBitmap())using(var actualBitmap=tray.Icon.ToBitmap()){bool same=expectedBitmap.Size==actualBitmap.Size;for(int y=0;same&&y<expectedBitmap.Height;y++)for(int x=0;same&&x<expectedBitmap.Width;x++)same=expectedBitmap.GetPixel(x,y)==actualBitmap.GetPixel(x,y);Check(same,"tray pixels match approved portrait resource");}((DispatcherTimer)Field(pet,"_floatTimer")).Stop();((PetMotion)Field(pet,"_motion")).FollowCursor=false;Check(!(bool)Field(pet,"_panelShown"),"panel hidden on initial launch");double anchorBefore=(double)Field(pet,"_petLeft");pet.OpenPanelForTest();Check((bool)Field(pet,"_panelShown"),"click/test opens panel");Check(Math.Abs((double)Field(pet,"_petLeft")-anchorBefore)<.1,"dashboard opens without moving character anchor");Check(controller.Snapshot.IsDemo,"demo visibly flagged");var art=(Image)Field(pet,"_petImage");Check(art.Source!=null&&RenderOptions.GetBitmapScalingMode(art)==BitmapScalingMode.HighQuality,"GPT artwork loads with high-quality scaling");Check(art.Margin.Bottom==8&&((Grid)Field(pet,"_imageHost")).Children.Count==2,"bottom quota label removed, no reserved label gap");Check(((DispatcherTimer)Field(pet,"_floatTimer")).Interval.TotalMilliseconds==100,"animation uses low frequency watchdog while stable gaze may detach rendering");var poses=(IDictionary)Field(pet,"_petPoses");Check(poses.Count==1&&poses["idle"]!=null&&((BitmapSource[])Field(pet,"_gazeFrames")).Length==0,"startup loads only base pose and no fallback atlas");Invoke(pet,"SetPetPose","greeting");Check(art.Source==poses["greeting"]&&poses.Count==2,"greeting lazily loads supplied pose");Invoke(pet,"SetPetPose","missing");Check(art.Source==poses["idle"],"missing pose falls back to idle");Invoke(pet,"ApplySnapshot",new PetSnapshot{Busy=true});Check((string)Field(pet,"_petPose")=="working","busy selects working pose");Invoke(pet,"ApplySnapshot",new PetSnapshot{Error="test warning"});Check((string)Field(pet,"_petPose")=="attention","warning selects attention pose");Invoke(pet,"ApplySnapshot",new PetSnapshot());Check((string)Field(pet,"_petPose")=="idle","healthy state returns to idle");
  var motion=(PetMotion)Field(pet,"_motion");motion.FollowCursor=true;motion.ReducedMotion=true;motion.Cursor(100,0,0,true);Invoke(pet,"UpdatePetPose");Check((string)Field(pet,"_petPose")=="look"&&(int)Field(pet,"_gazeFrame")==30,"screen-relative gaze selects right-facing artwork");double px=pet.Left,py=pet.Top;motion.Cursor(-100,0,0,true);Invoke(pet,"UpdatePetPose");Check((int)Field(pet,"_gazeFrame")==90&&pet.Left==px&&pet.Top==py,"cursor changes artwork not window position");motion.FollowCursor=false;Invoke(pet,"UpdatePetPose");Check((string)Field(pet,"_petPose")=="idle","UI follow toggle returns to base pose");motion.FollowCursor=true;
  Invoke(pet,"PlayPetAction","jump");Check((string)Field(pet,"_petPose")=="jump","manual action dispatch reaches renderer");Invoke(pet,"PlayPetAction","sleep");Check((string)Field(pet,"_petPose")=="sleep","sleep pose renders");Invoke(pet,"PlayPetAction","wake");Check((string)Field(pet,"_petPose")=="wake","wake pose renders");
  motion.Tick(((System.Diagnostics.Stopwatch)Field(pet,"_motionClock")).Elapsed.TotalSeconds+6,false);
  var host=(Grid)Field(pet,"_imageHost");Directory.CreateDirectory("inputs/motion-render");
  ((DispatcherTimer)Field(pet,"_floatTimer")).Stop();
  bool screenDirections=true;
  for(int i=0;i<24;i++){
   double angle=i*15*Math.PI/180;double w=art.ActualWidth,h=art.ActualHeight,scale=Math.Min(w/240,h/300);
   Point eyes=art.PointToScreen(new Point((w-240*scale)/2+240*scale*(280.0/576),(h-300*scale)/2+300*scale*.55));
   Invoke(pet,"SampleCursorAt",new System.Drawing.Point((int)(eyes.X+Math.Sin(angle)*180),(int)(eyes.Y-Math.Cos(angle)*180)));
   Invoke(pet,"UpdatePetPose");
   screenDirections &= Math.Abs(PetMotion.Arc(motion.Angle,i*15))<1.5;
   pet.Dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate{}));
   var frame=new RenderTargetBitmap((int)host.ActualWidth,(int)host.ActualHeight,96,96,PixelFormats.Pbgra32);var visual=new DrawingVisual();using(var dc=visual.RenderOpen())dc.DrawRectangle(new VisualBrush(host),null,new Rect(0,0,host.ActualWidth,host.ActualHeight));frame.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(frame));using(var f=File.Create("inputs/motion-render/"+i.ToString("D2")+".png"))encoder.Save(f);
  }
  Check(screenDirections,"24 physical-screen cursor positions map to correct gaze angles");
  Check(host.ActualWidth>0&&host.ActualHeight>0,"scripted cursor renders real WPF frames");
  pet.Hide();Check(!((DispatcherTimer)Field(pet,"_floatTimer")).IsEnabled,"hidden pet stops animation timer");pet.Show();Check(((DispatcherTimer)Field(pet,"_floatTimer")).IsEnabled,"shown pet resumes animation timer");
  motion.FollowCursor=false;
  ((DispatcherTimer)Field(pet,"_floatTimer")).Stop();
  double dpi=(double)Field(pet,"_scale");
  foreach(var screen in System.Windows.Forms.Screen.AllScreens){
   var a=screen.WorkingArea;var work=new Rect(a.Left/dpi,a.Top/dpi,a.Width/dpi,a.Height/dpi);
   foreach(double edge in new[]{work.Left,work.Right-210}){
    Invoke(pet,"MovePetTo",edge,work.Bottom,work,true);pet.UpdateLayout();
    Point p=host.PointToScreen(new Point(0,host.ActualHeight));
    Check(Math.Abs(p.X-edge*dpi)<2&&Math.Abs(p.Y-work.Bottom*dpi)<2,"actual monitor edge reached with panel: "+screen.DeviceName+" "+edge);
    if(!screen.Primary&&edge==work.Left)Render(pet,"secondary-edge-preview.png");
    Check(pet.Left>=work.Left-1&&pet.Top>=work.Top-1&&pet.Left+pet.Width<=work.Right+1,"expanded panel on selected monitor");
    double anchor=(double)Field(pet,"_petLeft");Invoke(pet,"ShowPanel",false);Invoke(pet,"ShowPanel",true);Check(Math.Abs(anchor-(double)Field(pet,"_petLeft"))<.1,"collapse-expand preserves character anchor on "+screen.DeviceName);
   }
   Invoke(pet,"MovePetTo",work.Left,work.Top+210,work,false);pet.UpdateLayout();Check(Math.Abs(host.PointToScreen(new Point(0,0)).Y-work.Top*dpi)<2,"top docking independent of panel height");
  }
  // Exercise the same drag method used by mouse events, not just direct placement.
  var origin=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
  foreach(var screen in System.Windows.Forms.Screen.AllScreens){if(screen.Primary)continue;
   var a=screen.WorkingArea;pet.GetType().GetField("_cursorStart",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,new System.Drawing.Point(origin.Left+150,origin.Top+300));
   pet.GetType().GetField("_leftStart",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,(origin.Left+50)/dpi);
   pet.GetType().GetField("_topStart",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,(origin.Top+400)/dpi);
   Invoke(pet,"DragPetAt",new System.Drawing.Point(a.Left+150,a.Top+300));pet.UpdateLayout();
   Check((double)Field(pet,"_petLeft")<0&&host.PointToScreen(new Point(0,0)).X<0,"mouse-event drag path crosses into negative-coordinate secondary screen");
   pet.GetType().GetField("_dragged",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,false);motion.Dragging=false;
  }
  var primary=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;var primaryWork=new Rect(primary.Left/dpi,primary.Top/dpi,primary.Width/dpi,primary.Height/dpi);
  Invoke(pet,"MovePetTo",primaryWork.Right-250,primaryWork.Bottom-50,primaryWork,false);
  Invoke(pet,"ApplySnapshot",controller.Snapshot);Check(pet.Left>=SystemParameters.WorkArea.Left&&pet.Top>=SystemParameters.WorkArea.Top&&pet.Left+pet.Width<=SystemParameters.WorkArea.Right+1,"panel inside primary work area");Render(pet,"preview.png");
  var list=(List<DashboardAccountTile>)Field(pet,"_dashboardAccountTiles");var retainedCard=list[0];
  controller.Snapshot.Accounts[0].CurrentConcurrency=2;controller.Snapshot.Accounts[0].ActivityUpdatedAt=DateTimeOffset.UtcNow;
  Invoke(pet,"ApplySnapshot",controller.Snapshot);
  Check(Object.ReferenceEquals(retainedCard,list[0]),"activity update preserves existing account tile");
  Check(retainedCard.Model.Status.Contains("当前占用 2"),"incremental activity updates account tooltip");
  var retainedBrush=retainedCard.Background;
  Invoke(pet,"ClockTick",null,EventArgs.Empty);
  Check(Object.ReferenceEquals(retainedBrush,retainedCard.Background)&&retainedBrush.IsFrozen,"clock reuses frozen tile brush");
  Invoke(pet,"ShowPanel",false);Check(!((DispatcherTimer)Field(pet,"_clockTimer")).IsEnabled,"collapsed panel stops display clock");
  var deferred=new PetSnapshot{Accounts=new List<AccountQuota>{new AccountQuota{Id=701,Name="延迟更新",CurrentConcurrency=0,ActivityUpdatedAt=DateTimeOffset.UtcNow}}};
  Invoke(pet,"ApplySnapshot",deferred);Check(list.Count==1&&list[0].Model.Id==701,"hidden refresh retains the latest account membership");
  deferred.Accounts[0].CurrentConcurrency=3;Invoke(pet,"ClockTick",null,EventArgs.Empty);
  Invoke(pet,"ShowPanel",true);pet.UpdateLayout();Check(!Object.ReferenceEquals(retainedCard,list[0])&&((DispatcherTimer)Field(pet,"_clockTimer")).IsEnabled,"reopen renders latest accounts and starts clock");
  Check(list[0].Model.Status.Contains("当前占用 3"),"reopen uses latest activity rather than hidden stale data");
  Invoke(pet,"ApplySnapshot",controller.Snapshot);
  pet.Hide();Invoke(pet,"TrimHiddenResources",null,EventArgs.Empty);
  Check(poses.Count==1&&((BitmapSource[])Field(pet,"_gazeFrames")).Length==0&&((PetAnimationPlayer)Field(pet,"_animation")).LoadedCount<=1,"hidden resource trim releases cold poses atlas and animation cache");
  Check(!((DispatcherTimer)Field(pet,"_trimTimer")).IsEnabled,"hidden trim timer is one shot");pet.Show();pet.OpenPanelForTest();((DispatcherTimer)Field(pet,"_floatTimer")).Stop();
  Check(!((DispatcherTimer)Field(pet,"_trimTimer")).IsEnabled,"show cancels delayed resource trim");
  motion.Tick(((System.Diagnostics.Stopwatch)Field(pet,"_motionClock")).Elapsed.TotalSeconds+6,false);motion.FollowCursor=true;
  var unavailable=(HashSet<string>)Field(Field(pet,"_animation"),"_failed");unavailable.Add("look");Invoke(pet,"UpdatePetPose");
  Check(((BitmapSource[])Field(pet,"_gazeFrames")).Length==120&&Array.IndexOf((BitmapSource[])Field(pet,"_gazeFrames"),art.Source)>=0,"confirmed missing look animation lazily enables atlas fallback even with old bitmap");
  unavailable.Remove("look");motion.FollowCursor=false;pet.Hide();Invoke(pet,"TrimHiddenResources",null,EventArgs.Empty);pet.Show();pet.OpenPanelForTest();((DispatcherTimer)Field(pet,"_floatTimer")).Stop();
  Check(((BitmapSource[])Field(pet,"_gazeFrames")).Length==0,"hidden trim also releases a loaded fallback atlas");
  var activity=new AccountQuota{Id=99,Name="使用标记测试",CurrentConcurrency=1,Concurrency=10,ActivityUpdatedAt=DateTimeOffset.UtcNow};
  var card=(FrameworkElement)pet.GetType().GetMethod("BuildAccount",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(pet,new object[]{activity});card.Measure(new Size(320,500));card.Arrange(new Rect(0,0,320,500));
  Check(System.Linq.Enumerable.Any(Descendants<TextBlock>(card),t=>t.Text=="● 使用中 1 / 10"),"active badge shows server concurrency");
  Check(!System.Linq.Enumerable.Any(Descendants<TextBlock>(card),t=>t.Text=="#99"),"account card hides numeric ID label");
  Check(System.Linq.Enumerable.Any(Descendants<TextBlock>(card),t=>t.Text=="使用标记测试")&&activity.Id==99,"card keeps nickname and underlying account ID");
  activity.CurrentConcurrency=0;Invoke(pet,"ClockTick",null,EventArgs.Empty);Check(System.Linq.Enumerable.Any(Descendants<TextBlock>(card),t=>t.Text=="空闲"),"zero concurrency shows idle");
  activity.CurrentConcurrency=null;Invoke(pet,"ClockTick",null,EventArgs.Empty);Check(System.Linq.Enumerable.Any(Descendants<TextBlock>(card),t=>t.Text=="状态未知"),"missing activity is unknown not idle");
  activity.CurrentConcurrency=1;activity.ActivityUpdatedAt=DateTimeOffset.UtcNow.AddMinutes(-1);Invoke(pet,"ClockTick",null,EventArgs.Empty);Check(System.Linq.Enumerable.Any(Descendants<TextBlock>(card),t=>t.Text=="状态未知"),"expired activity cannot remain active");
  var bubble=(Border)Field(pet,"_bubble");Check(bubble.Child is StackPanel,"compact header and tile grid use a single panel surface");
  Check(bubble.Width<500&&bubble.DesiredSize.Height<390,"four accounts fit a compact grid without a scrolling drawer");
  var resetBar=(Button)Field(pet,"_resetBar");var resetTitle=(TextBlock)Field(pet,"_resetTitle");
  Check(resetBar!=null&&resetTitle.Text.Contains("演示")&&Field(pet,"_resetService")==null,"isolated dashboard retains labelled reset fixture without network service");
  Check(!System.Linq.Enumerable.Any(Descendants<TextBlock>(bubble),t=>t.Text.StartsWith("百分比为已用量")||t.Text.StartsWith("单击展开 /")),"old footer instructions removed");
  Invoke(pet,"ShowPanel",false);Check(!((DispatcherTimer)Field(pet,"_resetClock")).IsEnabled,"hidden panel stops reset display clock");
  pet.OpenPanelForTest();Check(((DispatcherTimer)Field(pet,"_resetClock")).Interval==TimeSpan.FromMinutes(1)&&((DispatcherTimer)Field(pet,"_resetClock")).IsEnabled,"visible reset clock refreshes once per minute");
  pet.UpdateLayout();Check(resetBar.Parent!=null&&((Grid)resetBar.Content).Width<=bubble.Width/2,"reset reminder is attached to the right dashboard pane with bounded width");
  Invoke(pet,"ApplySnapshot",controller.Snapshot);pet.OpenPanelForTest();Render(pet,"reset-reminder-preview.png");
  var resetDemo=(ResetSnapshot)pet.GetType().GetMethod("CreateResetDemo",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{true});
  Set(pet,"_resetSnapshot",resetDemo);Set(pet,"_resetDisplayMinute",null);Invoke(pet,"UpdateResetReminderBar");
  Check(((TextBlock)Field(pet,"_resetSubtitle")).Text.StartsWith("预计还有"),"explicit preview renders local countdown without AI");Render(pet,"reset-reminder-countdown-preview.png");
  resetDemo.Preview.Kind=ResetPreviewKind.DateOnly;resetDemo.Preview.StartUtc=null;resetDemo.Preview.DateOnly=DateTime.Today.AddDays(1);Set(pet,"_resetDisplayMinute",null);Invoke(pet,"UpdateResetReminderBar");
  Check(((TextBlock)Field(pet,"_resetSubtitle")).Text.Contains("具体时间未公布"),"date-only preview never invents minute");
  resetDemo.Preview.Kind=ResetPreviewKind.Expired;Set(pet,"_resetDisplayMinute",null);Invoke(pet,"UpdateResetReminderBar");
  Check(((TextBlock)Field(pet,"_resetTitle")).Text.Contains("待确认")&&((TextBlock)Field(pet,"_resetSubtitle")).Text.Contains("尚未确认"),"expired preview never claims completion");
  resetDemo.Preview=null;resetDemo.HasError=true;Set(pet,"_resetDisplayMinute",null);Invoke(pet,"UpdateResetReminderBar");
  Check(((TextBlock)Field(pet,"_resetSubtitle")).Text.StartsWith("已过去")&&((TextBlock)Field(pet,"_resetIndicator")).Text=="!","failure retains elapsed clock and marks warning");
  Set(pet,"_resetSnapshot",pet.GetType().GetMethod("CreateResetDemo",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{false}));Set(pet,"_resetDisplayMinute",null);Invoke(pet,"UpdateResetReminderBar");
  var actualCase=new ResetSnapshot{HasData=true,LastConfirmedDirectReset=new ResetEntry{Id="old-confirmed",Kind=ResetKind.Regular,Provenance=ResetProvenance.XPost,Confidence=ResetConfidence.Confirmed,PublishedAtUtc=new DateTimeOffset(2026,9,12,8,9,17,TimeSpan.Zero)},LatestUpdate=new ResetEntry{Id="latest-record",Kind=ResetKind.Regular,Provenance=ResetProvenance.XPost,Confidence=ResetConfidence.Reported,PublishedAtUtc=new DateTimeOffset(2026,10,28,6,29,38,TimeSpan.Zero),SourceExcerpt="And it's done. https://t.co/example"}};
  Set(pet,"_resetSnapshot",actualCase);Set(pet,"_resetDisplayMinute",null);Invoke(pet,"UpdateResetReminderBar");
  Check(((TextBlock)Field(pet,"_resetTitle")).Text.Contains("第三方")&&!((TextBlock)Field(pet,"_resetSubtitle")).Text.Contains("47天"),"actual reported October28 record replaces stale September12 timer without claiming official confirmation");
  Render(pet,"reset-latest-record-preview.png");
  var localSummaryMethod=pet.GetType().GetMethod("ResetLocalTimeSummary",BindingFlags.Static|BindingFlags.NonPublic);
  var fixedNow=new DateTimeOffset(2026,10,30,3,28,0,TimeSpan.Zero);
  var timeSnapshot=new ResetSnapshot{LastConfirmedDirectReset=new ResetEntry{Kind=ResetKind.Regular,Provenance=ResetProvenance.XPost,Confidence=ResetConfidence.Confirmed,PublishedAtUtc=new DateTimeOffset(2026,9,12,8,9,0,TimeSpan.Zero)}};
  var plus8=TimeZoneInfo.CreateCustomTimeZone("Test+08",TimeSpan.FromHours(8),"Test+08","Test+08");
  var timeSummary=(string)localSummaryMethod.Invoke(null,new object[]{timeSnapshot,fixedNow,plus8});
  Check(timeSummary.Contains("当前本机时间：2026-10-30 11:28 +08:00")&&timeSummary.Contains("系统时区：Test+08"),"current local clock uses injected current instant and system zone");
  Check(timeSummary.Contains("公告 · 北京时间：2026-09-12 16:09 +08:00")&&timeSummary.Contains("公告 · 本地时间：2026-09-12 16:09 +08:00"),"same offset correctly gives same announcement conversion with unambiguous labels");
  var minus5=TimeZoneInfo.CreateCustomTimeZone("Test-05",TimeSpan.FromHours(-5),"Test-05","Test-05");
  timeSummary=(string)localSummaryMethod.Invoke(null,new object[]{timeSnapshot,fixedNow,minus5});
  Check(timeSummary.Contains("当前本机时间：2026-10-29 22:28 -05:00")&&timeSummary.Contains("公告 · 本地时间：2026-09-12 03:09 -05:00"),"different local timezone converts clock and announcement independently across date boundary");
  Check(timeSummary.Contains("非当前时间")&&timeSummary.Contains("非网络校时"),"time summary discloses meaning and system-clock basis");
  timeSummary=(string)localSummaryMethod.Invoke(null,new object[]{new ResetSnapshot(),fixedNow,plus8});
  Check(timeSummary.Contains("当前本机时间")&&!timeSummary.Contains("公告 ·"),"current local time shown even without historical reset");
  var dstZone=TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
  var winterNow=new DateTimeOffset(2026,1,15,12,0,0,TimeSpan.Zero);
  timeSummary=(string)localSummaryMethod.Invoke(null,new object[]{timeSnapshot,winterNow,dstZone});
  Check(timeSummary.Contains("当前本机时间：2026-01-15 04:00 -08:00")&&timeSummary.Contains("公告 · 本地时间：2026-09-12 01:09 -07:00"),"historical timezone conversion honors each date's daylight saving offset");
  var detailTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
  detailTimer.Tick+=delegate{detailTimer.Stop();var details=(Window)Field(pet,"_resetDialog");Check(details!=null&&(bool)Field(pet,"_settingsOpen"),"reset detail dialog defers panel auto close");Set(pet,"_panelPinned",false);Invoke(pet,"HideTimerTick",null,EventArgs.Empty);Check((bool)Field(pet,"_panelShown"),"hover hide defers while reset dialog is open");var detailText=(TextBox)Field(pet,"_resetDetails");Check(detailText.Text.Contains("演示数据")&&detailText.Text.Contains("公告"),"detail discloses demo data and publication evidence");Check(detailText.Text.Contains("2026-10-28")&&!detailText.Text.Contains("2026-09-12")&&!detailText.Text.Contains("scheduled")&&!detailText.Text.Contains("statistics"),"default summary uses latest record without stale marker or diagnostic dump");Check(detailText.Text.Contains("And it's done.")&&!detailText.Text.Contains("https://t.co"),"summary preserves excerpt but removes tracking URLs");var tabs=System.Linq.Enumerable.First(Descendants<TabControl>(details));Check(tabs.SelectedIndex==0&&tabs.Items.Count==2&&((TextBox)Field(pet,"_resetDiagnostics")).Text.Contains("2026-09-12"),"full diagnostics preserved on separate unselected tab");Render(details,"reset-reminder-details-preview.png");details.Close();};
  detailTimer.Start();Invoke(pet,"OpenResetDetails");Check(Field(pet,"_resetDialog")==null&&!(bool)Field(pet,"_settingsOpen"),"closing reset detail restores dialog state");
  Set(pet,"_resetSnapshot",pet.GetType().GetMethod("CreateResetDemo",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{false}));Set(pet,"_resetDisplayMinute",null);Invoke(pet,"UpdateResetReminderBar");
  using(var offlineController=new PetController(false)){var offlineWindow=new PetWindow(offlineController);Check(Field(offlineWindow,"_resetService")==null,"non-demo UI tests never instantiate live reset service");offlineWindow.Close();}
  controller.Config.PanelAutoCloseSeconds=15;pet.OpenPanelForTest();Invoke(pet,"AutoCloseTick",null,EventArgs.Empty);Check((bool)Field(pet,"_panelShown"),"panel remains before fixed deadline");
  Set(pet,"_panelOpenedAt",-1000.0);
  pet.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseMoveEvent});
  pet.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,120){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});
  pet.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseDownEvent});
  pet.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(pet),0,System.Windows.Input.Key.A){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
  Invoke(pet,"ApplySnapshot",controller.Snapshot);Invoke(pet,"ShowPanel",true);Check((double)Field(pet,"_panelOpenedAt")==-1000,"mouse scroll click keyboard refresh and repeated show do not reset deadline");
  Set(pet,"_settingsOpen",true);Invoke(pet,"AutoCloseTick",null,EventArgs.Empty);Check((bool)Field(pet,"_panelShown")&&(double)Field(pet,"_panelOpenedAt")==-1000,"settings defers close without resetting deadline");Set(pet,"_settingsOpen",false);
  controller.Config.PanelAutoCloseSeconds=0;Invoke(pet,"AutoCloseTick",null,EventArgs.Empty);Check((bool)Field(pet,"_panelShown"),"zero disables auto close");controller.Config.PanelAutoCloseSeconds=15;
  Invoke(pet,"AutoCloseTick",null,EventArgs.Empty);Check(!(bool)Field(pet,"_panelShown")&&!(bool)Field(pet,"_panelPinned"),"fixed timeout closes pinned panel");Check(!((DispatcherTimer)Field(pet,"_activityTimer")).IsEnabled&&!((DispatcherTimer)Field(pet,"_autoCloseTimer")).IsEnabled&&!((DispatcherTimer)Field(pet,"_clockTimer")).IsEnabled,"collapse stops polling deadline and display timers");
  bool stableClose=true;for(int i=0;i<12;i++){
   pet.OpenPanelForTest();var bounds=new Rect(pet.Left,pet.Top,pet.Width,pet.Height);var at=host.PointToScreen(new Point(0,0));var source=art.Source;var clip=Field(pet,"_animationClip");int sizes=0;SizeChangedEventHandler resized=delegate{sizes++;};pet.SizeChanged+=resized;
   Invoke(pet,"ShowPanel",false);pet.UpdateLayout();pet.Dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate{}));pet.SizeChanged-=resized;
   stableClose &= sizes==0&&bounds==new Rect(pet.Left,pet.Top,pet.Width,pet.Height)&&at==host.PointToScreen(new Point(0,0))&&art.Source==source&&Object.Equals(clip,Field(pet,"_animationClip"))&&art.Opacity==1;
  }Check(stableClose,"12 panel closes preserve backing bounds pet screen position frame and opacity with no resize");Check(bubble.Visibility==Visibility.Hidden&&((Grid)Field(pet,"_root")).Background==null,"closed panel removes input surface while preserving measured geometry");
  pet.OpenPanelForTest();pet.UpdateLayout();pet.Dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate{}));
  var panelPoint=bubble.PointToScreen(new Point(bubble.ActualWidth/2,50));var nativePoint=new System.Drawing.Point((int)panelPoint.X,(int)panelPoint.Y);var handle=new System.Windows.Interop.WindowInteropHelper(pet).Handle;
  CommitDesktop();Console.WriteLine("Native hit at "+nativePoint+": "+WindowFromPoint(nativePoint)+" pet="+handle);
  Check(WindowFromPoint(nativePoint)==handle,"visible panel receives native mouse hit tests");
  Invoke(pet,"ShowPanel",false);pet.UpdateLayout();pet.Dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate{}));
  CommitDesktop();Check(WindowFromPoint(nativePoint)!=handle,"hidden retained panel space passes native clicks through");
  Set(pet,"_suppressHover",true);Invoke(pet,"ShowTimerTick",null,EventArgs.Empty);Check(!(bool)Field(pet,"_panelShown"),"timeout does not instantly reopen on hover");pet.OpenPanelForTest();Check(((DispatcherTimer)Field(pet,"_activityTimer")).IsEnabled,"explicit reopen resumes activity timer");
  Invoke(pet,"ShowPanel",false);var petBounds=new Rect(pet.Left,pet.Top,pet.Width,pet.Height);var petAnchor=host.PointToScreen(new Point(0,0));
  Invoke(pet,"QueueSpeech",new UsageNotice{AccountId=7,Name="GPT · 演示",Started=true,CurrentQuota="当前已用\n5h 42%\n7d 66%"});
  var speech=(UsageBubbleWindow)Field(pet,"_speech");speech.UpdateLayout();
  Check(speech.IsVisible&&speech.Owner==pet&&!speech.ShowActivated&&!speech.ShowInTaskbar,"usage bubble is an owned non-activating window");
  Check(petBounds==new Rect(pet.Left,pet.Top,pet.Width,pet.Height)&&host.PointToScreen(new Point(0,0))==petAnchor&&!(bool)Field(pet,"_panelShown"),"usage bubble appears without opening panel or moving pet");
  Check(speech.CurrentLayout.AccountName=="GPT · 演示","bubble shows configured account name");
  Check(Math.Abs(speech.Width-270)<1&&Math.Abs(speech.Height-129.6)<1,"B reminder uses compact 270x129.6 tile layout");
  Check(speech.CurrentLayout.FiveHour=="58%"&&speech.CurrentLayout.SevenDay=="34%"&&speech.CurrentLayout.CurrentValueFontSize*(speech.Width/UsageBubbleWindow.CanvasWidth)>=24,"start reminder shows remaining quotas prominently");
  Check(!speech.CurrentLayout.HasDetail&&!speech.CurrentLayout.IsVisible("detailLabel"),"begin has no filler/detail row");
  Check(speech.CurrentLayout.CurrentValueFontSize>speech.CurrentLayout.TitleFontSize,"start quota keeps visual priority over status");
  Check(speech.CurrentLayout.NameFontSize>speech.CurrentLayout.TitleFontSize&&speech.CurrentLayout.NameFontSize>=14,"account header remains readable above smaller status size");
  CheckBubbleTypography(speech);
  Invoke(pet,"MovePetTo",primaryWork.Right-650,primaryWork.Bottom-50,primaryWork,false);Invoke(pet,"SetPetPose","idle");pet.UpdateLayout();Set(pet,"_speechTopInset",Double.PositiveInfinity);Invoke(pet,"PositionSpeech");
  var visiblePet=(Rect)pet.GetType().GetMethod("SpeechPetBounds",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(pet,null);
  double closeGap=visiblePet.Top-speech.Top-speech.Height;
  Check(visiblePet.Top>(double)Field(pet,"_petBottom")-210+35&&closeGap>=4&&closeGap<=12,"alpha-aware placement removes transparent head padding with small safe gap");
  double firstInset=(double)Field(pet,"_speechTopInset");Invoke(pet,"PositionSpeech");Check((double)Field(pet,"_speechTopInset")<=firstInset,"visible bounds safety envelope never moves toward later taller frames");
  var closeVisual=new DrawingVisual();double closeX=Math.Min((double)Field(pet,"_petLeft"),speech.Left)-8,closeY=Math.Min((double)Field(pet,"_petBottom")-210,speech.Top)-8;int closeW=(int)Math.Ceiling(Math.Max((double)Field(pet,"_petLeft")+210,speech.Left+speech.Width)-closeX+8),closeH=(int)Math.Ceiling((double)Field(pet,"_petBottom")-closeY+8);
  using(var dc=closeVisual.RenderOpen()){dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x25,0x2D,0x38)),null,new Rect(0,0,closeW,closeH));dc.DrawRectangle(new VisualBrush(pet),null,new Rect(pet.Left-closeX,pet.Top-closeY,pet.ActualWidth,pet.ActualHeight));dc.DrawRectangle(new VisualBrush(speech.Content as Visual),null,new Rect(speech.Left-closeX,speech.Top-closeY,speech.Width,speech.Height));}var closeBitmap=new RenderTargetBitmap(closeW,closeH,96,96,PixelFormats.Pbgra32);closeBitmap.Render(closeVisual);var closeEncoder=new PngBitmapEncoder();closeEncoder.Frames.Add(BitmapFrame.Create(closeBitmap));using(var f=File.Create("close-bubble-pet-preview.png"))closeEncoder.Save(f);
  Render(speech,"usage-bubble-start-preview.png");
  foreach(var screen in System.Windows.Forms.Screen.AllScreens){var a=screen.WorkingArea;var work=new Rect(a.Left/dpi,a.Top/dpi,a.Width/dpi,a.Height/dpi);foreach(var edge in new[]{work.Left,work.Right-210}){Invoke(pet,"MovePetTo",edge,work.Top+210,work,false);Invoke(pet,"PositionSpeech");Check(speech.Left>=work.Left&&speech.Top>=work.Top&&speech.Left+speech.Width<=work.Right+1&&speech.Top+speech.Height<=work.Bottom+1,"bubble clamped inside selected monitor "+screen.DeviceName);}}
  var portraitWork=new Rect(0,0,580,1080);Invoke(pet,"MovePetTo",370.0,1030.0,portraitWork,false);pet.OpenPanelForTest();pet.UpdateLayout();
  var quotaAt=bubble.TranslatePoint(new Point(),pet);var quotaScreen=new Rect(pet.Left+quotaAt.X,pet.Top+quotaAt.Y,bubble.ActualWidth,bubble.ActualHeight);
  Check(speech.IsVisible&&!quotaScreen.IntersectsWith(new Rect(speech.Left,speech.Top,speech.Width,speech.Height)),"portrait panel and reminder no longer cover each other");
  CommitDesktop();var quotaHit=bubble.PointToScreen(new Point(bubble.ActualWidth-20,Math.Min(180,bubble.ActualHeight/2)));
  Check(WindowFromPoint(new System.Drawing.Point((int)quotaHit.X,(int)quotaHit.Y))==new System.Windows.Interop.WindowInteropHelper(pet).Handle,"quota panel still receives native clicks while speech is visible");
  var screenshot=new DrawingVisual();double originX=Math.Min(pet.Left,speech.Left),originY=Math.Min(pet.Top,speech.Top);using(var dc=screenshot.RenderOpen()){dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x25,0x2D,0x38)),null,new Rect(0,0,600,1100));dc.DrawRectangle(new VisualBrush(pet),null,new Rect(pet.Left-originX,pet.Top-originY,pet.ActualWidth,pet.ActualHeight));dc.DrawRectangle(new VisualBrush(speech.Content as Visual),null,new Rect(speech.Left-originX,speech.Top-originY,speech.Width,speech.Height));}var overlapPreview=new RenderTargetBitmap(600,1100,96,96,PixelFormats.Pbgra32);overlapPreview.Render(screenshot);var overlapPng=new PngBitmapEncoder();overlapPng.Frames.Add(BitmapFrame.Create(overlapPreview));using(var stream=File.Create("panel-speech-layout-preview.png"))overlapPng.Save(stream);
  Invoke(pet,"MovePetTo",370.0,450.0,new Rect(0,0,580,500),false);pet.OpenPanelForTest();pet.UpdateLayout();Invoke(pet,"PositionSpeech");
  Check(!speech.IsVisible&&(bool)Field(pet,"_speechDeferred")&&!((DispatcherTimer)Field(pet,"_speechTimer")).IsEnabled,"cramped screen defers bubble and pauses its display timer");
  var beforeCollapse=new Rect(pet.Left,pet.Top,pet.Width,pet.Height);Invoke(pet,"ShowPanel",false);pet.UpdateLayout();
  Check(speech.IsVisible&&!(bool)Field(pet,"_speechDeferred")&&((DispatcherTimer)Field(pet,"_speechTimer")).IsEnabled,"closing panel resumes deferred bubble");
  Check(beforeCollapse==new Rect(pet.Left,pet.Top,pet.Width,pet.Height),"speech avoidance preserves retained panel bounds on close");
  Invoke(pet,"MovePetTo",primaryWork.Right-250,primaryWork.Bottom-50,primaryWork,false);
  Invoke(pet,"QueueSpeech",new UsageNotice{AccountId=7,Name="GPT · 演示",CurrentQuota="当前已用\n5h 43.25%\n7d 66.35%",Detail="本次约用\n5h +1.25%\n7d +0.35%"});speech.UpdateLayout();
  Check(speech.CurrentLayout.Title=="已完成"&&((UsageNotice)Field(pet,"_currentSpeech")).Started==false,"same account updates immediately from using to finished without waiting in queue");
  Check(speech.CurrentLayout.FiveHour=="56.75%"&&speech.CurrentLayout.SevenDay=="33.65%"&&speech.CurrentLayout.DetailFiveHour=="+1.25%"&&speech.CurrentLayout.DetailSevenDay=="+0.35%","finish preserves remaining and original session evidence separately");
  Check(speech.CurrentLayout.TextIs("detailFiveHourValue","↓1.25")&&speech.CurrentLayout.TextIs("detailSevenDayValue","↓0.35"),"finish shows compact observed-consumption deltas");
  Check(speech.CurrentLayout.CurrentValueFontSize*(speech.Width/UsageBubbleWindow.CanvasWidth)>=20&&speech.CurrentLayout.CurrentValueFontSize>speech.CurrentLayout.TitleFontSize,"finish quota prioritised above status");
  Check(speech.CurrentLayout.NameFontSize>speech.CurrentLayout.TitleFontSize,"finish name larger than status");
  CheckBubbleTypography(speech);
  var endNotice=(UsageNotice)Field(pet,"_currentSpeech");
  speech.SetNotice(new UsageNotice{Name="长账号昵称测试_ABCDEFGHIJKLMNOPQRSTUVWXYZ",CurrentQuota="当前已用\n5h 未知\n7d 100%",Detail="本次约用\n5h 周期未知\n7d 周期未知"});speech.UpdateLayout();
  Check(speech.CurrentLayout.NameTrimmed&&speech.CurrentLayout.AccountName.Contains("ABCDEFGHIJKLMNOPQRSTUVWXYZ"),"long name trims and retains full source text");
  Check(speech.CurrentLayout.DetailFiveHour=="周期未知"&&speech.CurrentLayout.DetailSevenDay=="周期未知","unknown per-cycle reasons retained");
  CheckBubbleTypography(speech);
  speech.SetNotice(new UsageNotice{Name="大数值测试",CurrentQuota="当前已用\n5h 1234567.89%\n7d 1234567.89%",Detail="本次约用\n5h +123456.78%\n7d +123456.78%"});speech.UpdateLayout();
  Check(speech.CurrentLayout.FiveHour=="0%"&&speech.CurrentLayout.DetailFiveHour=="+123456.78%","over-limit usage clamps remaining at zero without losing delta evidence");CheckBubbleTypography(speech);
  speech.SetNotice(endNotice);speech.UpdateLayout();
  Render(speech,"usage-bubble-end-preview.png");
  var cycleNow=DateTimeOffset.UtcNow;var cycleBefore=new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=28.75,ResetsAt=cycleNow.AddHours(2)},SevenDay=new QuotaWindow{UsedPercent=34.65,ResetsAt=cycleNow.AddDays(6)}};
  var cycleAfter=new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=30,ResetsAt=cycleNow.AddHours(2).AddSeconds(7)},SevenDay=new QuotaWindow{UsedPercent=35,ResetsAt=cycleNow.AddDays(6).AddSeconds(7)}};
  var cycleSession=new UsageSession{Began=cycleNow,Ended=cycleNow.AddSeconds(5),Baseline=cycleBefore};
  speech.SetNotice(new UsageNotice{Name="GPT3",CurrentQuota=UsageSessionTracker.Current(cycleAfter,cycleSession.Ended),Detail=UsageSessionTracker.Summary(cycleSession,cycleAfter)});speech.UpdateLayout();
  Check(speech.CurrentLayout.DetailLabel=="额度净增（估算）"&&speech.CurrentLayout.DetailFiveHour=="+1.25%"&&speech.CurrentLayout.DetailSevenDay=="+0.35%","rolling timestamp bubble preserves estimation qualifier and increments");
  CheckBubbleTypography(speech);
  Render(speech,"usage-cycle-fix-preview.png");
  speech.SetNotice(new UsageNotice{Name="GPT4",CurrentQuota="当前已用\n5h 未知\n7d 0%",Detail="额度净增（估算）\n5h 跨周期\n7d 未增"});speech.UpdateLayout();
  CheckBubbleTypography(speech);Render(speech,"usage-bubble-labels-preview.png");
  cycleBefore.FiveHour.ResetsAt=cycleNow.AddSeconds(1);cycleBefore.SevenDay.ResetsAt=cycleNow.AddSeconds(2);
  speech.SetNotice(new UsageNotice{Name="GPT3",CurrentQuota=UsageSessionTracker.Current(cycleAfter,cycleSession.Ended),Detail=UsageSessionTracker.Summary(cycleSession,cycleAfter)});speech.UpdateLayout();
  Check(speech.CurrentLayout.DetailLabel=="本次用量未知"&&speech.CurrentLayout.FiveHour=="70%"&&speech.CurrentLayout.DetailFiveHour=="跨周期"&&!speech.CurrentLayout.IsVisible("detailFiveHourValue"),"cross-cycle unknown hides untrustworthy delta and retains remaining");CheckBubbleTypography(speech);
  Render(speech,"usage-cycle-unknown-preview.png");speech.SetNotice(endNotice);speech.UpdateLayout();
  var usageVisual=new DrawingVisual();using(var dc=usageVisual.RenderOpen()){dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x25,0x2D,0x38)),null,new Rect(0,0,480,490));dc.DrawRectangle(new VisualBrush(speech.Content as Visual),null,new Rect(100,10,speech.Width,speech.Height));dc.DrawRectangle(new VisualBrush(host),null,new Rect(135,275,210,210));}var composite=new RenderTargetBitmap(480,490,96,96,PixelFormats.Pbgra32);composite.Render(usageVisual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(composite));using(var stream=File.Create("usage-bubble-preview.png"))png.Save(stream);
  Invoke(pet,"ClearSpeech");
  Invoke(pet,"QueueSpeech",new UsageNotice{AccountId=1,Name="A",Started=true});
  Invoke(pet,"QueueSpeech",new UsageNotice{AccountId=2,Name="B",Started=true});
  Invoke(pet,"QueueSpeech",new UsageNotice{AccountId=2,Name="B",Detail="本次用量未知\n采样不足"});
  var waiting=(Queue<UsageNotice>)Field(pet,"_speechQueue");Check(waiting.Count==1&&!waiting.Peek().Started,"waiting account coalesces start and finish without stale start notice");
  Invoke(pet,"SpeechTimerTick",null,EventArgs.Empty);Check(((UsageNotice)Field(pet,"_currentSpeech")).AccountId==2&&speech.CurrentLayout.Title=="已完成","coalesced account retains queue order and final status");
  for(int i=0;i<15;i++)Invoke(pet,"QueueSpeech",new UsageNotice{Name="并发账号 "+i,Started=true,Detail="开始使用"});Check(((System.Collections.ICollection)Field(pet,"_speechQueue")).Count<=8,"bubble queue bounded during many simultaneous accounts");
  Invoke(pet,"ClearSpeech");Invoke(pet,"QueueSpeech",new UsageNotice{Name="expired",Revision=999,Detail="不应显示"});Check(!speech.IsVisible,"stale revision bubble ignored");
  controller.Config.Muted=true;Invoke(pet,"QueueSpeech",new UsageNotice{Name="静音",Detail="不应显示"});Check(!speech.IsVisible,"mute suppresses local bubble");controller.Config.Muted=false;
  controller.Config.UsageNotifications=false;Invoke(pet,"QueueSpeech",new UsageNotice{Name="关闭",Detail="不应显示"});Check(!speech.IsVisible,"disabled bubble preference suppresses local bubble");controller.Config.UsageNotifications=true;
  Invoke(pet,"QueueSpeech",new UsageNotice{Name="隐藏检查",Detail="测试"});pet.Hide();Check(!speech.IsVisible&&!((DispatcherTimer)Field(pet,"_speechTimer")).IsEnabled,"hide dismisses speech and stops its timer");pet.Show();pet.OpenPanelForTest();((DispatcherTimer)Field(pet,"_floatTimer")).Stop();
  var many=new PetSnapshot{Accounts=new List<AccountQuota>()};for(int i=1;i<=25;i++) many.Accounts.Add(new AccountQuota{Id=i,Name="测试账号 "+i,FiveHour=new QuotaWindow{UsedPercent=i},SevenDay=new QuotaWindow{UsedPercent=103}});
  Invoke(pet,"ApplySnapshot",many);pet.UpdateLayout();Check(((List<DashboardAccountTile>)Field(pet,"_dashboardAccountTiles")).Count==25,"renders all 25 account tiles simultaneously");
  Check(pet.Height<=SystemParameters.WorkArea.Height,"larger account grid fits inside monitor bounds");
  for(int i=26;i<=250;i++)many.Accounts.Add(new AccountQuota{Id=i,Name="测试账号 "+i});Invoke(pet,"ApplySnapshot",many);pet.UpdateLayout();
  Check(((List<DashboardAccountTile>)Field(pet,"_dashboardAccountTiles")).Count==250,"all accounts remain present without the old 200-card limit");pet.Close();
  var settings=new SettingsWindow(controller);settings.Show();settings.UpdateLayout();Check(settings.Icon!=null&&settings.Icon.IsFrozen,"settings window uses embedded dragon icon");var saveButton=(Button)Field(settings,"_saveButton");var saveAt=saveButton.TranslatePoint(new Point(0,0),settings);Check(saveAt.Y>=0&&saveAt.Y+saveButton.ActualHeight<settings.ActualHeight,"save button stays visible outside scrollable form");Check(Rows(settings).Count==1,"new configuration starts with one editable account");Invoke(settings,"AddAccountEditor",2,"第二账号",true);Invoke(settings,"AddAccountEditor",3,"第三账号",false);Check(Rows(settings).Count==3,"dynamic rows support more than two accounts");Render(settings,"settings-preview.png");Check(!((CheckBox)Field(settings,"_startup")).IsEnabled&&((TextBlock)Field(settings,"_startupHint")).Text.Contains("隔离"),"demo startup disabled without system access");Check(((TextBox)Field(settings,"_autoClose")).Text=="15","fixed auto close setting defaults to 15 seconds");Check(((PasswordBox)Field(settings,"_key")).Password=="","demo never loads a real key");Check(((CheckBox)Field(settings,"_usageNotifications")).IsChecked==true,"usage notifications default enabled in settings");((TextBox)Field(settings,"_url")).Text="http://127.0.0.1:1";((PasswordBox)Field(settings,"_key")).Password="fake-ui-only-key";((CheckBox)Field(settings,"_httpAgree")).IsChecked=false;Call(settings,"ListAccountsClick");Check(((TextBlock)Field(settings,"_message")).Text.Contains("HTTP")&&!(bool)Field(settings,"_busy"),"HTTP account-list transfer blocked before consent");
  Id(Rows(settings)[0]).Text="1";Id(Rows(settings)[1]).Text="1";Call(settings,"SaveClick");Check(((TextBlock)Field(settings,"_message")).Text.Contains("不同"),"duplicate account IDs blocked");Id(Rows(settings)[1]).Text="2";Call(settings,"SaveClick");Check(((TextBlock)Field(settings,"_message")).Text.Contains("HTTP"),"HTTP save blocked before consent");((CheckBox)Field(settings,"_httpAgree")).IsChecked=true;((TextBox)Field(settings,"_size")).Text="NaN";Call(settings,"SaveClick");Check(((TextBlock)Field(settings,"_message")).Text.Contains("角色尺寸"),"NaN size blocked in form");((TextBox)Field(settings,"_size")).Text="210";((TextBox)Field(settings,"_autoClose")).Text="-1";Call(settings,"SaveClick");Check(((TextBlock)Field(settings,"_message")).Text.Contains("自动收起"),"invalid auto close rejected in form");((TextBox)Field(settings,"_autoClose")).Text="15";((PasswordBox)Field(settings,"_key")).Password="";settings.GetType().GetField("_keyPresent",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(settings,true);Call(settings,"ListAccountsClick");Check(((TextBlock)Field(settings,"_message")).Text.Contains("站点地址已变更")&&!(bool)Field(settings,"_busy"),"changed site cannot reuse stored admin key");Call(settings,"ClearKeyClick");Check(((PasswordBox)Field(settings,"_key")).Password=="","clear credentials does not require complete configuration");
  Invoke(settings,"FillChoices",new List<AccountChoice>{new AccountChoice{Id=2,Name="existing"},new AccountChoice{Id=4,Name="new"}});Invoke(settings,"ImportChoices");Check(Rows(settings).Count==4,"bulk add skips existing IDs");Invoke(settings,"ImportChoices");Check(Rows(settings).Count==4,"bulk add is idempotent");Check(!Directory.Exists(temp),"isolated UI tests wrote no real configuration");settings.Close();
 }
 Check(!File.Exists(Path.Combine(temp,"position.json")),"demo windows never persist desktop position");
 // Persist only to the isolated directory, using an invented key and no network.
 Store.Save(new PetConfig{BaseUrl="https://example.invalid",AccountIds=new[]{11,12},AccountNames=new[]{"旧 A","旧 B"}},"ui-fake-key");using(var real=new PetController()) {
  var settings=new SettingsWindow(real);Check(Rows(settings).Count==2&&Id(Rows(settings)[1]).Text=="12","old two-account configuration loads intact");Check(((CheckBox)Field(Rows(settings)[1],"Enabled")).IsChecked==true,"missing enabled array defaults to on");Invoke(settings,"AddAccountEditor",13,"新账号",false);
  ((CheckBox)Field(settings,"_usageNotifications")).IsChecked=false;
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};timer.Tick+=delegate{timer.Stop();Call(settings,"SaveClick");if(settings.IsVisible)settings.Close();};timer.Start();settings.ShowDialog();Check(real.Config.AccountIds.Length==3&&real.Config.AccountIds[2]==13&&!real.Config.AccountEnabled[2],"three-row form saves IDs names and enabled flags");Check(real.Config.AccountNames[0]=="旧 A","old nicknames preserved on save");Check(real.Config.PanelAutoCloseSeconds==15,"form saves default auto close preference");Check(!real.Config.UsageNotifications,"settings persists explicit bubble disable");
  var memory=new StartupMemory();var manager=new StartupManager(memory,System.Windows.Forms.Application.ExecutablePath);var startupSettings=new SettingsWindow(real,manager);
  Check(((CheckBox)Field(startupSettings,"_startup")).IsChecked==false&&memory.Writes==0,"startup UI reads disabled status without enabling");
  ((CheckBox)Field(startupSettings,"_startup")).IsChecked=true;Call(startupSettings,"StartupClick");Check(memory.Value==manager.Command&&((CheckBox)Field(startupSettings,"_startup")).IsChecked==true,"startup UI enables immediately without account save");startupSettings.Close();Check(memory.Value==manager.Command,"closing settings does not undo explicit immediate startup action");
  startupSettings=new SettingsWindow(real,manager);Check(((CheckBox)Field(startupSettings,"_startup")).IsChecked==true,"startup UI reads existing state");memory.Value="old executable";Invoke(startupSettings,"LoadStartupState");Check(((Button)Field(startupSettings,"_startupUpdate")).Visibility==Visibility.Visible,"startup UI offers old path repair");Invoke(startupSettings,"ApplyStartup",true);Check(memory.Value==manager.Command,"startup UI repair writes current path");
  memory.Fail=true;Invoke(startupSettings,"ApplyStartup",false);Check(!((CheckBox)Field(startupSettings,"_startup")).IsEnabled&&((TextBlock)Field(startupSettings,"_message")).Text.Contains("自启动"),"startup UI reports denied changes without success");memory.Fail=false;Invoke(startupSettings,"LoadStartupState");Invoke(startupSettings,"ApplyStartup",false);Check(memory.Value==null&&((CheckBox)Field(startupSettings,"_startup")).IsChecked==false,"startup UI disables and verifies removal");startupSettings.Close();
  var loaded=Store.Load();Check(loaded.AccountIds.Length==3&&!loaded.AccountEnabled[2],"multi-account configuration survives reload");
 }
 // Real persistence path redirected to the isolated test directory: no real key/network or startup access.
 using(var positionController=new PetController()){
  positionController.Config.AccountEnabled=new bool[positionController.Config.AccountIds.Length];
  var originalSettings=File.ReadAllBytes(Path.Combine(temp,"settings.json"));var originalKey=File.ReadAllBytes(Path.Combine(temp,"credential.bin"));
  var positionPet=new PetWindow(positionController);positionPet.Show();positionPet.UpdateLayout();((DispatcherTimer)Field(positionPet,"_floatTimer")).Stop();
  var screen=System.Windows.Forms.Screen.AllScreens[System.Windows.Forms.Screen.AllScreens.Length-1];double scale=(double)Field(positionPet,"_scale");var area=screen.WorkingArea;var work=new Rect(area.Left/scale,area.Top/scale,area.Width/scale,area.Height/scale);
  Invoke(positionPet,"MovePetTo",work.Left+155,work.Bottom-123,work,false);
  Set(positionPet,"_dragArmed",true);Set(positionPet,"_dragged",true);
  Invoke(positionPet,"PetMouseUp",Field(positionPet,"_imageHost"),new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});
  var afterDrag=Store.LoadPosition();Check(afterDrag!=null&&afterDrag.Screen==screen.DeviceName,"drag release persists selected monitor immediately");
  double expectedLeft=(double)Field(positionPet,"_petLeft"),expectedBottom=(double)Field(positionPet,"_petBottom");
  positionPet.OpenPanelForTest();Invoke(positionPet,"RememberPosition");positionPet.Close();
  var restarted=new PetWindow(positionController);restarted.Show();restarted.UpdateLayout();((DispatcherTimer)Field(restarted,"_floatTimer")).Stop();
  Check(Math.Abs((double)Field(restarted,"_petLeft")-expectedLeft)<.01&&Math.Abs((double)Field(restarted,"_petBottom")-expectedBottom)<.01,"new pet window restores last character anchor not expanded window bounds");
  Check(!(bool)Field(restarted,"_panelShown"),"restored position keeps quota panel collapsed");restarted.Close();
  Store.SavePosition(new PetPosition{Version=1,Screen="unplugged-monitor",X=1,Y=1});var fallback=new PetWindow(positionController);fallback.Show();fallback.UpdateLayout();var primary=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;scale=(double)Field(fallback,"_scale");
  Check(Math.Abs((double)Field(fallback,"_petLeft")-(primary.Right/scale-210))<.1&&Math.Abs((double)Field(fallback,"_petBottom")-primary.Bottom/scale)<.1,"missing monitor recovers inside primary screen");fallback.Close();
  var savedForLogin=new PetPosition{Version=1,Screen=screen.DeviceName,X=.24,Y=.63};Store.SavePosition(savedForLogin);
  PositionDisplay[] readyDisplays=new PositionDisplay[0];Func<PositionDisplay[]> enumerate=()=>readyDisplays;
  var startupPet=new PetWindow(positionController,true,enumerate);startupPet.Show();startupPet.UpdateLayout();((DispatcherTimer)Field(startupPet,"_floatTimer")).Stop();
  Check(((DispatcherTimer)Field(startupPet,"_positionRestoreTimer")).IsEnabled,"startup keeps bounded reconciliation active while display is unavailable");
  var savedBeforeFallback=File.ReadAllText(Path.Combine(temp,"position.json"));Invoke(startupPet,"RememberPosition");
  Check(savedBeforeFallback==File.ReadAllText(Path.Combine(temp,"position.json")),"temporary login fallback never overwrites last saved monitor");
  readyDisplays=new[]{new PositionDisplay{Name=screen.DeviceName,Work=work}};Invoke(startupPet,"PositionRestoreTick",null,EventArgs.Empty);startupPet.UpdateLayout();
  var loginAnchor=PetPlacement.RestoreAnchor(work,210,.24,.63);
  Check(Math.Abs((double)Field(startupPet,"_petLeft")-loginAnchor.Left)<.01&&Math.Abs((double)Field(startupPet,"_petBottom")-loginAnchor.Bottom)<.01,"late login display arrival restores saved character position");
  var settledWork=new Rect(work.Left,work.Top,work.Width,work.Height-36);readyDisplays=new[]{new PositionDisplay{Name=screen.DeviceName,Work=settledWork}};Invoke(startupPet,"PositionRestoreTick",null,EventArgs.Empty);
  var settledAnchor=PetPlacement.RestoreAnchor(settledWork,210,.24,.63);
  Check(Math.Abs((double)Field(startupPet,"_petBottom")-settledAnchor.Bottom)<.01,"late taskbar work-area update reapplies saved normalized anchor");
  for(int i=0;i<61;i++)Invoke(startupPet,"PositionRestoreTick",null,EventArgs.Empty);
  Check(!((DispatcherTimer)Field(startupPet,"_positionRestoreTimer")).IsEnabled,"startup monitor retries stop at bounded deadline");
  startupPet.Hide();startupPet.Show();startupPet.UpdateLayout();Check(Math.Abs((double)Field(startupPet,"_petBottom")-settledAnchor.Bottom)<.01,"show hide does not rerun initial placement");startupPet.Close();
  Check(savedBeforeFallback==File.ReadAllText(Path.Combine(temp,"position.json")),"closing unmodified startup window preserves last user position");
  Store.SavePosition(savedForLogin);readyDisplays=new PositionDisplay[0];var draggingStartup=new PetWindow(positionController,true,enumerate);draggingStartup.Show();draggingStartup.UpdateLayout();((DispatcherTimer)Field(draggingStartup,"_floatTimer")).Stop();
  Invoke(draggingStartup,"MovePetTo",primary.Left/scale+300,primary.Bottom/scale-100,new Rect(primary.Left/scale,primary.Top/scale,primary.Width/scale,primary.Height/scale),false);Invoke(draggingStartup,"PositionChangedByUser");
  Check(!((DispatcherTimer)Field(draggingStartup,"_positionRestoreTimer")).IsEnabled,"user movement cancels delayed restore to avoid snapping back");
  Invoke(draggingStartup,"PositionSaveTick",null,EventArgs.Empty);var dragSaved=Store.LoadPosition();Check(dragSaved!=null&&dragSaved.X!=.24,"debounced drag progress persists before mouse release");
  double userLeft=(double)Field(draggingStartup,"_petLeft"),userBottom=(double)Field(draggingStartup,"_petBottom");readyDisplays=new[]{new PositionDisplay{Name=screen.DeviceName,Work=work}};Invoke(draggingStartup,"PositionRestoreTick",null,EventArgs.Empty);
  Check((double)Field(draggingStartup,"_petLeft")==userLeft&&(double)Field(draggingStartup,"_petBottom")==userBottom,"display arrival cannot override user drag");
  Invoke(draggingStartup,"MovePetTo",userLeft+30,userBottom,new Rect(primary.Left/scale,primary.Top/scale,primary.Width/scale,primary.Height/scale),false);Invoke(draggingStartup,"PositionChangedByUser");
  Invoke(draggingStartup,"OnSessionEnding",null,null);Check(Store.LoadPosition().X!=dragSaved.X,"Windows session ending flushes latest moved position");draggingStartup.Close();
  File.Delete(Path.Combine(temp,"position.json"));readyDisplays=new[]{new PositionDisplay{Name=screen.DeviceName,Work=work}};var delayedFile=new PetWindow(positionController,true,enumerate);delayedFile.Show();delayedFile.UpdateLayout();
  Store.SavePosition(savedForLogin);Invoke(delayedFile,"PositionRestoreTick",null,EventArgs.Empty);Check(Math.Abs((double)Field(delayedFile,"_petLeft")-loginAnchor.Left)<.01,"startup retries position file if temporarily unavailable at Loaded");delayedFile.Close();
  File.Delete(Path.Combine(temp,"position.json"));var emptyStartup=new PetWindow(positionController,true,enumerate);emptyStartup.Show();emptyStartup.UpdateLayout();emptyStartup.Close();Check(!File.Exists(Path.Combine(temp,"position.json")),"startup without readable position never saves temporary default on close");
  File.WriteAllText(Path.Combine(temp,"position.json"),"bad json");var corruptPosition=new PetWindow(positionController);corruptPosition.Show();corruptPosition.UpdateLayout();
  Check((double)Field(corruptPosition,"_petLeft")>=primary.Left/scale&&(double)Field(corruptPosition,"_petBottom")<=primary.Bottom/scale,"corrupt position starts at safe default without breaking pet");corruptPosition.Close();
  Check(Convert.ToBase64String(originalSettings)==Convert.ToBase64String(File.ReadAllBytes(Path.Combine(temp,"settings.json")))&&Convert.ToBase64String(originalKey)==Convert.ToBase64String(File.ReadAllBytes(Path.Combine(temp,"credential.bin"))),"drag save and restart never rewrite account settings or encrypted key");
 }
 app.Shutdown();Console.WriteLine("TOTAL UI: "+count+" passed");return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}finally{Store.TestDirectory=null;Store.LoadError=null;if(Directory.Exists(temp))Directory.Delete(temp,true);}}
}
