using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Linq;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace QuotaPet {
 // Shared soft mint/lavender styling; all controls remain native WPF and keyboard accessible.
 public static class PetTheme {
  public static SolidColorBrush Ink = CreateFrozen(255,0x39,0x33,0x42);
  public static SolidColorBrush Accent = CreateFrozen(255,0x7D,0x6A,0x91);
  static readonly Dictionary<Color,SolidColorBrush> SharedBrushes=new Dictionary<Color,SolidColorBrush>();
  static SolidColorBrush CreateFrozen(byte a,byte r,byte g,byte b) {
   var brush=new SolidColorBrush(Color.FromArgb(a,r,g,b));brush.Freeze();return brush;
  }
  public static SolidColorBrush Brush(byte r,byte g,byte b) { return Brush(255,r,g,b); }
  public static SolidColorBrush Brush(byte a,byte r,byte g,byte b) {
   var color=Color.FromArgb(a,r,g,b);SolidColorBrush brush;
   if(!SharedBrushes.TryGetValue(color,out brush)){brush=new SolidColorBrush(color);brush.Freeze();SharedBrushes.Add(color,brush);}
   return brush;
  }
  public static void Apply(Window window) {
   using(var stream=typeof(PetTheme).Assembly.GetManifestResourceStream("QuotaPet.Icon")) {
    if(stream!=null) {
     var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
     frame.Freeze();window.Icon=frame;
    }
   }
   PetFonts.Apply(window);
   window.Foreground = Ink;
   PetChrome.ApplyResources(window);
  }
 }
 // Pure-code WPF pet window: transparent character plus a hover bubble panel.
 // All controller events are marshalled onto the WPF dispatcher before touching UI.
 public partial class PetWindow : Window {
  const double PanelWidth = 560;
  readonly PetController _controller;
  readonly DispatcherTimer _floatTimer;
  readonly DispatcherTimer _clockTimer;
  readonly DispatcherTimer _showTimer;
  readonly DispatcherTimer _hideTimer;
  readonly DispatcherTimer _autoCloseTimer;
  readonly DispatcherTimer _activityTimer;
  readonly DispatcherTimer _trimTimer;
  readonly DispatcherTimer _speechTimer;
  readonly Queue<UsageNotice> _speechQueue=new Queue<UsageNotice>();
  UsageBubbleWindow _speech;
  UsageNotice _currentSpeech;
  bool _speechDeferred;
  byte[] _speechPixels;
  double _lastSpeechBoundsTick=-1;
  double _speechTopInset;
  bool _positionReady;
  bool _positionErrorShown;
  bool _positionUserMoved;
  bool _positionDirty;
  bool _loadedOnce;
  PetPosition _restorePosition;
  int _restoreTicks;
  readonly bool _startupLaunch;
  readonly Func<PositionDisplay[]> _positionDisplays;
  readonly DispatcherTimer _positionRestoreTimer;
  readonly DispatcherTimer _positionSaveTimer;
  int _snapshotQueued;
  bool _gazeFallbackAttempted;
  double _panelOpenedAt;
  bool _panelSurfaceReady;
  bool _suppressHover;
  readonly List<Action> _activityViews = new List<Action>();
  readonly List<CycleView> _cycles = new List<CycleView>();
  Forms.NotifyIcon _tray;
  ContextMenu _petMenu;
  bool _renderAttached;
  Image _petImage;
  readonly Dictionary<string,BitmapSource> _petPoses = new Dictionary<string,BitmapSource>();
  string _petPose = "idle";
  string _statusPose = "idle";
  readonly PetMotion _motion = new PetMotion();
  readonly System.Diagnostics.Stopwatch _motionClock = System.Diagnostics.Stopwatch.StartNew();
  BitmapSource[] _gazeFrames = new BitmapSource[0];
  RotateTransform _motionRotate;
  int _gazeFrame = -1;
  readonly PetAnimationPlayer _animation = new PetAnimationPlayer(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"art","motion60"));
  string _animationClip;
  double _animationStarted;
  double _lastAnimationTick=-1;
  Drawing.Point? _lastMotionCursor;
  Drawing.Point? _lastSampleCursor;
  double _samplePetLeft,_samplePetBottom,_samplePetSize;
  bool _randomActionsEnabled;
  TextBlock _artFallback;
  TranslateTransform _float;
  Border _bubble;
  TextBlock _demoText;
  TextBlock _lastSuccessText;
  TextBlock _errorText;
  TextBlock _badgeText;
  TextBlock _summaryText;
  Canvas _stage;
  Rect _activeWork;
  Button _refreshButton;
  ScaleTransform _pressScale;
  List<AccountQuota> _shownAccounts = new List<AccountQuota>();
  TextBlock _noteText;
  DispatcherTimer _noteTimer;
  ColumnDefinition _panelColumn;
  ColumnDefinition _column;
  Grid _imageHost;
  Grid _root;
  bool _panelLeft;
  double _actualPanelWidth = PanelWidth;
  int _lastDragX;
  double _petLeft;
  double _petBottom;
  double _petSize = 210;
  bool _panelPinned;
  bool _panelShown;
  bool _dragArmed;
  bool _dragged;
  bool _settingsOpen;
  bool _shutdown;
  double _scale = 1;
  Drawing.Point _cursorStart;
  double _leftStart;
  double _topStart;

  public PetWindow(PetController controller):this(controller,false,null){}
  public PetWindow(PetController controller,bool startupLaunch,Func<PositionDisplay[]> positionDisplays) {
   _startupLaunch=startupLaunch;_positionDisplays=positionDisplays;
   if(controller == null) throw new ArgumentNullException("controller");
   _controller = controller;
   _randomActionsEnabled=controller.Config.RandomActions;
   PetTheme.Apply(this);
   WindowStyle = WindowStyle.None;
   AllowsTransparency = true;
   Background = Brushes.Transparent;
   ShowInTaskbar = false;
   ResizeMode = ResizeMode.NoResize;
   WindowStartupLocation = WindowStartupLocation.Manual;
   Title = "小龙娘额度桌宠";
   Topmost = controller.Config.AlwaysOnTop;
   UseLayoutRounding = true;
   SnapsToDevicePixels = true;
   Focusable = true;
   _petSize = Clamp(controller.Config.PetSize, 100, 400);
   BuildLayout();
   // A low-frequency watchdog also services reduced motion; normal frames are render-synchronised.
   _floatTimer = NewTimer(TimeSpan.FromMilliseconds(100), AnimationWatchdog, false);
   _clockTimer = NewTimer(TimeSpan.FromSeconds(5), ClockTick, false);
   _showTimer = NewTimer(TimeSpan.FromMilliseconds(500), ShowTimerTick, false);
   _hideTimer = NewTimer(TimeSpan.FromMilliseconds(400), HideTimerTick, false);
   _noteTimer = NewTimer(TimeSpan.FromSeconds(6), NoteTimerTick, false);
   _autoCloseTimer = NewTimer(TimeSpan.FromSeconds(1), AutoCloseTick, false);
   _activityTimer = NewTimer(TimeSpan.FromSeconds(5), ActivityTick, false);
   _trimTimer = NewTimer(TimeSpan.FromSeconds(30), TrimHiddenResources, false);
   _speechTimer=NewTimer(TimeSpan.FromSeconds(10),SpeechTimerTick,false);
   _positionRestoreTimer=NewTimer(TimeSpan.FromSeconds(1),PositionRestoreTick,false);
   _positionSaveTimer=NewTimer(TimeSpan.FromMilliseconds(350),PositionSaveTick,false);
   if(Application.Current!=null)Application.Current.SessionEnding+=OnSessionEnding;
   Loaded += OnLoaded;
   Closing += OnClosing;
   PreviewKeyDown += OnPreviewKeyDown;
   IsVisibleChanged += delegate {
    if(_floatTimer==null)return;
    if(IsVisible){_trimTimer.Stop();_motion.Touch(_motionClock.Elapsed.TotalSeconds);_lastAnimationTick=-1;_floatTimer.Start();UpdateRenderSubscription();}
    else {_floatTimer.Stop();UpdateRenderSubscription();if(_petMenu!=null)_petMenu.IsOpen=false;ShowPanel(false);ClearSpeech();if(!_shutdown)_trimTimer.Start();}
   };  
   _controller.Changed += OnControllerChanged;
   _controller.AlertRaised += OnAlertRaised;
   _controller.UsageNoticeRaised += OnUsageNotice;
   LocationChanged+=delegate{PositionSpeech();};
   SizeChanged+=delegate{PositionSpeech();};
   InitializeResetReminder();
   ApplySnapshot(_controller.Snapshot);
  }

  static DispatcherTimer NewTimer(TimeSpan span, EventHandler handler, bool start) {
   var timer = new DispatcherTimer();
   timer.Interval = span;
   timer.Tick += handler;
   if(start) timer.Start();
   return timer;
  }

  // Restore only the character anchor (not the retained panel HWND bounds).
  void OnLoaded(object sender, RoutedEventArgs e) {
   if(_loadedOnce)return;_loadedOnce=true;
   var source = PresentationSource.FromVisual(this);
   if(source != null && source.CompositionTarget != null) _scale = source.CompositionTarget.TransformToDevice.M11;
   if(_scale <= 0) _scale = 1;
   _restorePosition=_controller.IsIsolated?null:Store.LoadPosition();
   _activeWork=ScreenWork(Forms.Screen.PrimaryScreen);
   _petLeft=_activeWork.Right-40-_petSize;_petBottom=_activeWork.Bottom-50;
   if(_restorePosition!=null){
    RestoreSavedPosition();
    // The shell/taskbar and additional displays may settle after Loaded.
    // Reconcile only while the user has not dragged; never persist fallback.
    if(_startupLaunch||!SavedDisplayAvailable())_positionRestoreTimer.Start();
   } else if(_startupLaunch&&!_controller.IsIsolated)_positionRestoreTimer.Start();
   ArrangeSize();_positionReady=true;
   InitTray();
   StartResetReminder();
   if(_controller.Snapshot != null) ApplySnapshot(_controller.Snapshot);
   // Panel stays hidden until hover/click, including first launch.
  }

  void OnClosing(object sender, System.ComponentModel.CancelEventArgs e) {
   RememberPosition();
   _shutdown = true;
   StopResetReminder();
   if(_noticeToast!=null)_noticeToast.Close();
   _positionRestoreTimer.Stop();_positionSaveTimer.Stop();
   if(Application.Current!=null)Application.Current.SessionEnding-=OnSessionEnding;
   UpdateRenderSubscription();
   if(_petMenu!=null){_petMenu.IsOpen=false;_petMenu=null;}
   _floatTimer.Stop();
   _clockTimer.Stop();
   _showTimer.Stop();
   _hideTimer.Stop();
   _autoCloseTimer.Stop();
   _activityTimer.Stop();
   _trimTimer.Stop();
   _noteTimer.Stop();
   ClearSpeech();if(_speech!=null){_speech.Close();_speech=null;}
   try {_controller.UsageNoticeRaised-=OnUsageNotice;}catch{}
   try { _controller.Changed -= OnControllerChanged; } catch { }
   try { _controller.AlertRaised -= OnAlertRaised; } catch { }
   DisposeTray();
  }

  void OnPreviewKeyDown(object sender, KeyEventArgs e) {
   if(e.Key == Key.Escape) { _panelPinned = false; ShowPanel(false); e.Handled = true; }
  }
  // ----- tray icon: exit / settings / show-hide keep the pet findable -----
  void InitTray() {
   if(_tray != null) return;
   try {
    _tray = new Forms.NotifyIcon();
    _tray.Text = "小龙娘额度桌宠";
    _tray.Icon = LoadTrayIcon();
    // Use the same WPF menu as the character, including when the pet is hidden.
    _tray.MouseUp += delegate(object sender,Forms.MouseEventArgs e) { if(e.Button==Forms.MouseButtons.Right)OnUi(OpenPetMenu); };
    _tray.DoubleClick += delegate { OnUi(delegate { ToggleVisible(); }); };
    _tray.Visible = true;
    UpdateTrayState();
   } catch {
    // A missing tray is not fatal: the right-click menu on the pet still offers exit.
    _tray = null;
   }
  }

  static Drawing.Icon LoadTrayIcon() {
   try {
    using(var stream=typeof(PetTheme).Assembly.GetManifestResourceStream("QuotaPet.Icon")) {
     if(stream!=null) using(var icon=new Drawing.Icon(stream,Forms.SystemInformation.SmallIconSize))
      return (Drawing.Icon)icon.Clone();
    }
    Assembly asm = Assembly.GetEntryAssembly();
    if(asm != null && !String.IsNullOrEmpty(asm.Location)) {
     var icon = Drawing.Icon.ExtractAssociatedIcon(asm.Location);
     if(icon != null) return icon;
    }
   } catch { }
   return Drawing.SystemIcons.Application;
  }

  void UpdateTrayState() {
   if(_tray == null) return;
   try {
    _tray.Text = _controller.Snapshot != null && _controller.Snapshot.Busy ? "小龙娘额度桌宠（刷新中）" : "小龙娘额度桌宠";
   } catch { }
  }

  void DisposeTray() {
   if(_tray == null) return;
   try { _tray.Visible = false; _tray.Dispose(); } catch { }
   _tray = null;
  }

  void OnUi(Action action) {
   if(_shutdown) return;
   if(Dispatcher.CheckAccess()) action();
   else Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
  }

  void ToggleVisible() {
   if(IsVisible) {
    _panelPinned = false;
    ShowPanel(false);
    Hide();
   } else {
    Show();
    ShowPanel(true);
    Activate();
   }
  }

  void Quit() {
   _panelPinned = false;
   try { Close(); } catch { }
   try { Application.Current.Shutdown(); } catch { }
  }
  // ----- layout: transparent character column plus collapsed bubble column -----
  void BuildLayout() {
   var root = new Grid();
   _root = root;
   // Empty retained panel space must not form an input surface.
   root.Background = null;
   var petColumn = new ColumnDefinition();
   petColumn.Width = new GridLength(_petSize);
   _column = petColumn;
   _panelColumn = new ColumnDefinition();
   _panelColumn.Width = new GridLength(0);
   root.ColumnDefinitions.Add(petColumn);
   root.ColumnDefinitions.Add(_panelColumn);
   var row = new RowDefinition();
   row.Height = new GridLength(1, GridUnitType.Star);
   root.RowDefinitions.Add(row);
   _stage=new Canvas();
   Grid.SetColumnSpan(_stage,2);
   root.Children.Add(_stage);

   var petHost = new Grid();
   _imageHost = petHost;
   petHost.Width = _petSize;
   petHost.Height = _petSize;
   petHost.VerticalAlignment = VerticalAlignment.Bottom;
   petHost.HorizontalAlignment = HorizontalAlignment.Left;
   petHost.Background = Brushes.Transparent;
   petHost.Cursor = Cursors.Hand;
   petHost.ToolTip = "左键展开 / 收起面板，拖动可移动，右键打开菜单";
   _float = new TranslateTransform(0, 0);
   // Animate only the character; keep its status label still and below the feet.
   _petImage = new Image();
   _petImage.Stretch = Stretch.Uniform;
   _petImage.Margin = new Thickness(8, 17, 8, 8);
   _petImage.SnapsToDevicePixels = true;
   RenderOptions.SetBitmapScalingMode(_petImage, BitmapScalingMode.HighQuality);
   _petImage.IsHitTestVisible = false;
   // Only the base image is needed at startup. Backups are loaded on demand.
   _petPoses["idle"] = CreatePetImage("pet.png");
   _petImage.Source = _petPoses["idle"]; 
   _pressScale = new ScaleTransform(1,1);
   _petImage.RenderTransformOrigin = new Point(0.5,1);
   var artTransform = new TransformGroup();
   artTransform.Children.Add(_pressScale);
   _motionRotate=new RotateTransform();
   artTransform.Children.Add(_motionRotate);
   artTransform.Children.Add(_float);
   _petImage.RenderTransform = artTransform;
   petHost.Children.Add(_petImage);
   _artFallback = new TextBlock();
   _artFallback.Text = "缺少 pet.png\n请与程序放在同一目录";
   _artFallback.TextAlignment = TextAlignment.Center;
   _artFallback.VerticalAlignment = VerticalAlignment.Center;
   _artFallback.HorizontalAlignment = HorizontalAlignment.Center;
   _artFallback.FontSize = 12;
   _artFallback.Foreground = PetTheme.Brush(0x88, 0x55, 0x33);
   _artFallback.Visibility = _petImage.Source == null ? Visibility.Visible : Visibility.Collapsed;
   petHost.Children.Add(_artFallback);
   petHost.MouseLeftButtonDown += PetMouseDown;
   petHost.MouseMove += PetMouseMove;
   petHost.MouseLeftButtonUp += PetMouseUp;
   petHost.LostMouseCapture += delegate { if(_dragArmed){if(_dragged)RememberPosition();_dragArmed=false;_dragged=false;_motion.Dragging=false;ResetPress();} }; 
   petHost.MouseRightButtonUp += PetMouseRightUp;
   _stage.Children.Add(petHost);

   _bubble = BuildBubble();
   _bubble.Margin=new Thickness(0);
   _stage.Children.Add(_bubble);


   Content = root;
   Background = Brushes.Transparent;
   MouseEnter += delegate { _hideTimer.Stop(); if(!_panelShown&&!_suppressHover) _showTimer.Start(); };
   MouseLeave += delegate { _suppressHover=false; _showTimer.Stop(); if(!_panelPinned) _hideTimer.Start(); };
   MouseRightButtonUp += PetMouseRightUp;
  }

  Border BuildBubble() { return BuildAccountDashboard(); }

  static TextBlock NoteText(string text, Color color) {
   var block = new TextBlock();
   block.Text = text;
   block.FontSize = 11;
   block.TextWrapping = TextWrapping.Wrap;
   block.Margin = new Thickness(0, 4, 0, 0);
   block.Foreground = PetTheme.Brush(color.A, color.R, color.G, color.B);
   return block;
  }

  static double Clamp(double value, double min, double max) {
   if(value < min) return min;
   if(value > max) return max;
   return value;
  }

  static BitmapSource CreatePetImage(string relativePath) {
   try {
    string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relativePath);
    if(!File.Exists(path)) return null;
    return PetArt.Load(path);
   } catch { return null; }
  }

  void UpdatePetPose() {
   double now=_motionClock.Elapsed.TotalSeconds;
   _motion.Status=_statusPose;
   string pose=_motion.Tick(now,!_panelShown&&!_settingsOpen);
   string clip=pose=="look-demo"?"look":pose=="greeting"?"wave":pose=="attention"?"emotion-serious":pose=="cheerful"?"emotion-cheerful":pose=="shy"?"emotion-shy":pose=="sleep"?"sleep-loop":pose=="drag-left"?"move-left":pose=="drag-right"?"move-right":pose;
   if(clip!=_animationClip){_animationClip=clip;_animationStarted=now;}
   _gazeFrame=pose=="look"?_motion.GazeFrame:-1;
   int sourceGaze=pose=="look"?30+(int)Math.Round(PetMotion.Wrap(_motion.Angle)/360*240)%240:-1;
   var animated=_animation.Draw(clip,now-_animationStarted,sourceGaze,_motion.ReducedMotion);
   if(animated!=null&&!_animation.IsUnavailable(clip)){
    _petPose=pose;
    if(!Object.ReferenceEquals(_petImage.Source,animated))_petImage.Source=animated;
    if(_float.X!=0)_float.X=0;if(_float.Y!=0)_float.Y=0;if(_motionRotate.Angle!=0)_motionRotate.Angle=0;
   }
   else {
    if(pose=="look"&&_animation.IsUnavailable(clip))EnsureGazeFallback();
    if(pose=="look"&&_gazeFrames.Length==120){_petPose="look";var gf=_gazeFrames[_gazeFrame];if(!Object.ReferenceEquals(_petImage.Source,gf))_petImage.Source=gf;}
    else if(_animation.IsUnavailable(clip)) {SetPetPose(pose=="look"?_statusPose:pose);if(pose=="look")_petPose=pose;}
    else {_petPose=pose;var idleImg=_petPoses["idle"];if(!Object.ReferenceEquals(_petImage.Source,idleImg))_petImage.Source=idleImg;}
    if(_float.X!=0)_float.X=0;if(_float.Y!=0)_float.Y=0;if(_motionRotate.Angle!=0)_motionRotate.Angle=0;
   }
  }

  void SampleCursor() { SampleCursorAt(Forms.Cursor.Position); }

  void SampleCursorAt(Drawing.Point cursor) {
   try {
    // Stationary pointer does not need PointFromScreen and coordinate math every frame.
    if(_lastSampleCursor.HasValue&&_lastSampleCursor.Value==cursor&&_samplePetLeft==_petLeft&&_samplePetBottom==_petBottom&&_samplePetSize==_petSize)return;
    _lastSampleCursor=cursor;_samplePetLeft=_petLeft;_samplePetBottom=_petBottom;_samplePetSize=_petSize;
    // Handles physical pixels, per-window DPI transforms and negative monitor origins.
    Point local=_petImage.PointFromScreen(new Point(cursor.X,cursor.Y));
    double w=_petImage.ActualWidth,h=_petImage.ActualHeight;
    var source=_petImage.Source as BitmapSource;if(source==null||w<=0||h<=0)return;
    double scale=Math.Min(w/source.PixelWidth,h/source.PixelHeight);
    double drawnW=source.PixelWidth*scale,drawnH=source.PixelHeight*scale;
    double eyeX=(w-drawnW)/2+drawnW*(280.0/576),eyeY=(h-drawnH)/2+drawnH*0.55;
    bool moved=_lastMotionCursor.HasValue&&(Math.Abs(cursor.X-_lastMotionCursor.Value.X)>1||Math.Abs(cursor.Y-_lastMotionCursor.Value.Y)>1);
    _lastMotionCursor=cursor;
    _motion.Cursor(local.X-eyeX,local.Y-eyeY,_motionClock.Elapsed.TotalSeconds,moved);
   }catch(InvalidOperationException) { }
  }

  void PlayPetAction(string action) {
   _lastMotionCursor=Forms.Cursor.Position;
   if(_motion.Play(action,_motionClock.Elapsed.TotalSeconds)){UpdatePetPose();UpdateRenderSubscription();}
  }

  void ResetPress() {
   _pressScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);_pressScale.ScaleX=1;
   _pressScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);_pressScale.ScaleY=1;
  }

  void EnsureGazeFallback() {
   if(_gazeFallbackAttempted)return;
   _gazeFallbackAttempted=true;
   try {_gazeFrames=PetArt.LoadGaze(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"art","gaze-atlas.png"));}catch{_gazeFrames=new BitmapSource[0];}
  }

  void TrimHiddenResources(object sender,EventArgs e) {
   _trimTimer.Stop();
   if(IsVisible||_shutdown)return;
   _animation.TrimCache();
   _speechPixels=null;
   var idle=_petPoses["idle"];
   _petPoses.Clear();_petPoses["idle"]=idle;
   _gazeFrames=new BitmapSource[0];_gazeFallbackAttempted=false;
   // Release a previously displayed atlas crop too; the retained HWND is untouched.
   _petImage.Source=idle;
  }

  void SetPetPose(string pose) {
   BitmapSource image;
   if(!_petPoses.TryGetValue(pose,out image)) {
    image=pose=="idle"?_petPoses["idle"]:CreatePetImage(Path.Combine("art",pose+".png"));
    _petPoses[pose]=image;
   }
   if(image == null) { pose="idle"; image=_petPoses["idle"]; }
   if(_petPose == pose && _petImage.Source == image) return;
   _petPose=pose;
   _petImage.Source=image;
  }

  Rect ScreenWork(Forms.Screen screen) {
   var a=screen.WorkingArea;
   return new Rect(a.Left/_scale,a.Top/_scale,a.Width/_scale,a.Height/_scale);
  }

  void ArrangeSize() {
   var work=_activeWork.IsEmpty||_activeWork.Width<=0?ScreenWork(Forms.Screen.PrimaryScreen):_activeWork;
   var anchor=PetPlacement.Calculate(work,_petLeft,_petBottom,_petSize,0,0,false,false).Pet;
   _petLeft=anchor.Left;_petBottom=anchor.Bottom;
   double panelWidth=Math.Min(LayoutDashboardTiles(work),Math.Max(180,work.Width-16));_actualPanelWidth=panelWidth;
   _bubble.Width=panelWidth;_bubble.MaxHeight=Math.Max(180,work.Height-16);
   Rect panel=Rect.Empty;
   if(_panelSurfaceReady){
    _bubble.Measure(new Size(panelWidth,Double.PositiveInfinity));double h=Math.Min(work.Height-16,_bubble.DesiredSize.Height);
    double x=Clamp(anchor.Left+(anchor.Width-panelWidth)/2,work.Left+4,work.Right-panelWidth-4);
    double y=anchor.Top+PetPlacement.VisibleTopInset(_petSize)-h-10;
    if(y<work.Top+4){
     if(anchor.Bottom+10+h<=work.Bottom-4)y=anchor.Bottom+10;
     else if(anchor.Left-work.Left>=panelWidth+12){x=anchor.Left-panelWidth-10;y=Clamp(anchor.Bottom-h,work.Top+4,work.Bottom-h-4);}
     else if(work.Right-anchor.Right>=panelWidth+12){x=anchor.Right+10;y=Clamp(anchor.Bottom-h,work.Top+4,work.Bottom-h-4);}
     else y=Clamp(y,work.Top+4,work.Bottom-h-4);
    }
    panel=new Rect(x,y,panelWidth,h);
   }
   var bounds=anchor;if(!panel.IsEmpty)bounds=Rect.Union(bounds,panel);
   _panelLeft=!panel.IsEmpty&&panel.Left<anchor.Left;
   _column.Width=new GridLength(1,GridUnitType.Star);_panelColumn.Width=new GridLength(0);
   Width=bounds.Width;Height=bounds.Height;_stage.Width=Width;_stage.Height=Height;
   Canvas.SetLeft(_imageHost,anchor.Left-bounds.Left);Canvas.SetTop(_imageHost,anchor.Top-bounds.Top);
   if(!panel.IsEmpty){Canvas.SetLeft(_bubble,panel.Left-bounds.Left);Canvas.SetTop(_bubble,panel.Top-bounds.Top);}
   Left=bounds.Left;Top=bounds.Top;PositionSpeech();
  }
  void KeepAnchor() { ArrangeSize(); }
  void ClampToWorkArea() { ArrangeSize(); }

  PositionDisplay[] GetPositionDisplays(){
   if(_positionDisplays!=null)return _positionDisplays()??new PositionDisplay[0];
   return Forms.Screen.AllScreens.Select(s=>new PositionDisplay{Name=s.DeviceName,Work=ScreenWork(s)}).ToArray();
  }
  bool SavedDisplayAvailable(){return _restorePosition!=null&&GetPositionDisplays().Any(d=>d!=null&&d.IsValid&&String.Equals(d.Name,_restorePosition.Screen,StringComparison.OrdinalIgnoreCase));}
  void RestoreSavedPosition(){
   if(_restorePosition==null||_positionUserMoved||_shutdown)return;
   var source=PresentationSource.FromVisual(this);
   if(source!=null&&source.CompositionTarget!=null){double scale=source.CompositionTarget.TransformToDevice.M11;if(scale>0)_scale=scale;}
   var displays=GetPositionDisplays();
   var display=displays.FirstOrDefault(d=>d!=null&&d.IsValid&&String.Equals(d.Name,_restorePosition.Screen,StringComparison.OrdinalIgnoreCase));
   var work=display!=null?display.Work:ScreenWork(Forms.Screen.PrimaryScreen);
   var anchor=PetPlacement.RestoreAnchor(work,_petSize,_restorePosition.X,_restorePosition.Y);
   if(_activeWork==work&&Math.Abs(_petLeft-anchor.Left)<.01&&Math.Abs(_petBottom-anchor.Bottom)<.01)return;
   _activeWork=work;_petLeft=anchor.Left;_petBottom=anchor.Bottom;ArrangeSize();
  }
  void PositionRestoreTick(object sender,EventArgs e){
   if(_shutdown||_positionUserMoved){_positionRestoreTimer.Stop();return;}
   if(_restorePosition==null&&!_controller.IsIsolated)_restorePosition=Store.LoadPosition();
   RestoreSavedPosition();
   if(++_restoreTicks>=(_startupLaunch?60:15))_positionRestoreTimer.Stop();
  }
  void PositionChangedByUser(){
   _positionUserMoved=true;_positionDirty=true;_positionRestoreTimer.Stop();
   _positionSaveTimer.Stop();_positionSaveTimer.Start();
  }
  void PositionSaveTick(object sender,EventArgs e){_positionSaveTimer.Stop();if(_positionDirty)RememberPosition();}
  void OnSessionEnding(object sender,SessionEndingCancelEventArgs e){RememberPosition();}
  void RememberPosition(){
   if(!_positionReady||_controller.IsIsolated||((_startupLaunch||_restorePosition!=null)&&!_positionUserMoved))return;
   var screen=Forms.Screen.FromPoint(new Drawing.Point((int)Math.Round((_petLeft+_petSize*.5)*_scale),(int)Math.Round((_petBottom-_petSize*.5)*_scale)));
   var work=ScreenWork(screen);double size=Math.Min(_petSize,Math.Min(work.Width,work.Height));
   var position=new PetPosition{Version=1,Screen=screen.DeviceName,X=work.Width>size?Clamp((_petLeft-work.Left)/(work.Width-size),0,1):0,Y=work.Height>size?Clamp((_petBottom-size-work.Top)/(work.Height-size),0,1):0};
   if(Store.SavePosition(position))_positionDirty=false;
   else if(!_positionErrorShown){_positionErrorShown=true;ShowNote("桌宠位置保存失败，本次移动不会在下次启动恢复。");}
  }

  void MovePetTo(double left,double bottom,Rect work,bool snap) {
   _activeWork=work;
   var p=PetPlacement.Calculate(work,left,bottom,_petSize,0,0,false,snap);
   _petLeft=p.Pet.Left;_petBottom=p.Pet.Bottom;
   ArrangeSize();
  }

  void AutoCloseTick(object sender,EventArgs e) {
   int seconds=_controller.Config.PanelAutoCloseSeconds;
   // Fixed deadline from opening; interactions and refreshes never extend it.
   // Defer unsafe closure during settings/drag/menu, but keep the original deadline.
   if(!_panelShown||seconds==0||_settingsOpen||_dragArmed||_petMenu!=null&&_petMenu.IsOpen)return;
   if(_motionClock.Elapsed.TotalSeconds-_panelOpenedAt<seconds)return;
   _suppressHover=IsMouseOver;
   ShowPanel(false);
  }

  async void ActivityTick(object sender,EventArgs e) {
   if(!_panelShown||!IsVisible||_shutdown||_controller.ActivityMonitorRunning)return;
   await _controller.RefreshActivityAsync();
  }

  void ShowPanel(bool show) {
   bool opening=show&&!_panelShown;
   _panelShown = show;
   if(show){
    if(opening){_panelOpenedAt=_motionClock.Elapsed.TotalSeconds;_dashboard.ShowPane(false);RefreshDashboardTokens();}
    _panelSurfaceReady=true;
    _autoCloseTimer.Start();_activityTimer.Start();
    UpdateAccountViews();
    UpdateResetReminderBar();
    UpdateDashboard();
    _clockTimer.Start();
    _bubble.Visibility=Visibility.Visible;
    ArrangeSize();
    if(opening)AnimateDashboardOpen();
    if(opening)ActivityTick(null,EventArgs.Empty);
   } else {
    _panelPinned=false;_showTimer.Stop();_hideTimer.Stop();_autoCloseTimer.Stop();_activityTimer.Stop();_clockTimer.Stop();
    if(_resetClock!=null)_resetClock.Stop();
    if(_bubble.IsKeyboardFocusWithin)Keyboard.ClearFocus();
    ResetDashboardMotion();
    // Hidden keeps measurement valid. No HWND bounds, pet source, opacity or position changes.
    _bubble.Visibility=_panelSurfaceReady?Visibility.Hidden:Visibility.Collapsed;
    PositionSpeech();
   }
  }

  void ShowTimerTick(object sender, EventArgs e) {
   _showTimer.Stop();
   if(_shutdown || !IsVisible || _suppressHover) return;
   ShowPanel(true);
  }

  void HideTimerTick(object sender, EventArgs e) {
   _hideTimer.Stop();
   if(_panelPinned || _dragged || _settingsOpen || IsMouseOver) return;
   ShowPanel(false);
  }

  // ----- drag versus click: a move beyond a small threshold never toggles the pin -----
  void PetMouseDown(object sender, MouseButtonEventArgs e) {
   if(e.ChangedButton != MouseButton.Left) return;
   _dragArmed = true;
   PlayPetAction("greeting");
   if(!_motion.ReducedMotion){
    _pressScale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(1.04,TimeSpan.FromMilliseconds(100)));
    _pressScale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(0.94,TimeSpan.FromMilliseconds(100)));
   }
   _dragged = false;
   _cursorStart = Forms.Cursor.Position;
   _lastDragX=_cursorStart.X;
   _leftStart = _petLeft;
   _topStart = _petBottom;
   try { Activate(); } catch { }
   try {
    var element = sender as UIElement;
    if(element != null) element.CaptureMouse();
   } catch { }
   e.Handled = true;
  }

  void PetMouseMove(object sender, MouseEventArgs e) {
   if(!_dragArmed || e.LeftButton != MouseButtonState.Pressed) return;
   DragPetAt(Forms.Cursor.Position);
   e.Handled = true;
  }

  void DragPetAt(Drawing.Point now) {
   int dx = now.X - _cursorStart.X;
   int dy = now.Y - _cursorStart.Y;
   if(!_dragged) {
    if(Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
    _dragged = true;
    ResetPress();
   }
   _motion.Dragging=true;
   if(Math.Abs(now.X-_lastDragX)>1)_motion.DragDirection=now.X<_lastDragX?-1:1;
   _lastDragX=now.X;
   _motion.Touch(_motionClock.Elapsed.TotalSeconds);
   UpdatePetPose();
   double left = _leftStart + dx / _scale;
   double bottom = _topStart + dy / _scale;
   MovePetTo(left,bottom,ScreenWork(Forms.Screen.FromPoint(now)),false);
   PositionChangedByUser();
  }

  void PetMouseUp(object sender, MouseButtonEventArgs e) {
   if(e.ChangedButton != MouseButton.Left) return;
   bool armed = _dragArmed;
   _dragArmed = false;
   _motion.Dragging=false;
   _motion.Touch(_motionClock.Elapsed.TotalSeconds);
   if(_motion.ReducedMotion)ResetPress();
   else {
    _pressScale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(1,TimeSpan.FromMilliseconds(200)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
    _pressScale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(1,TimeSpan.FromMilliseconds(200)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
   }
   try {
    var element = sender as UIElement;
    if(element != null) element.ReleaseMouseCapture();
   } catch { }
   if(!armed) return;
   if(_dragged) {
    MovePetTo(_petLeft,_petBottom,_activeWork,true);
    PositionChangedByUser();RememberPosition();
    _dragged = false;
    PlayPetAction("jump");
    e.Handled = true;
    return;
   }
   _panelPinned = !_panelPinned;
   if(_panelPinned) {
    _showTimer.Stop();
    _hideTimer.Stop();
    ShowPanel(true);
   } else {
    ShowPanel(false);
   }
   e.Handled = true;
  }

  void UpdateRenderSubscription() {
   bool settledGaze=_petPose=="look"&&_motion.FollowCursor&&_motion.GazeSettled&&_motion.Action==null&&!_motion.Dragging&&_statusPose!="working"&&_animation.DisplayedClip=="look"&&_animation.IsSettled;
   bool staticFallback=_animationClip!=null&&_animation.IsUnavailable(_animationClip)&&_petPose!="look"&&_motion.Action==null&&!_motion.Dragging;
   bool active=IsVisible&&!_shutdown&&!_motion.ReducedMotion&&!settledGaze&&!staticFallback;
   if(active==_renderAttached)return;
   if(active)CompositionTarget.Rendering+=FloatTick;else CompositionTarget.Rendering-=FloatTick;
   _renderAttached=active;
  }
  void AnimationWatchdog(object sender,EventArgs e) {
   if(!IsVisible||_shutdown)return;
   if(!_renderAttached)FloatTick(sender,e);
   UpdateRenderSubscription();
  }
  // One display-synchronised driver; hidden windows have no rendering subscription.
  void FloatTick(object sender, EventArgs e) {
   if(!IsVisible || _shutdown || _float == null || _floatTimer==null || !_floatTimer.IsEnabled) return;
   double now=_motionClock.Elapsed.TotalSeconds;
   // Quantise absolute time, not time since the last callback: a 144Hz display
   // must not fall into a repeating 3-refresh (48fps) cadence.
   if(_lastAnimationTick>=0&&Math.Floor(now*60)==Math.Floor(_lastAnimationTick*60))return;
   _lastAnimationTick=now;
   SampleCursor();
   _motion.TryRandom(now,_randomActionsEnabled&&!_settingsOpen&&!_panelShown&&!_dragArmed&&(_petMenu==null||!_petMenu.IsOpen));
   UpdatePetPose();
   UpdateRenderSubscription();
   if(_currentSpeech!=null&&now-_lastSpeechBoundsTick>=.2){_lastSpeechBoundsTick=now;PositionSpeech();}
  }
  void PetMouseRightUp(object sender, MouseButtonEventArgs e) {
   e.Handled = true;
   OpenPetMenu();
  }
  ContextMenu BuildPetMenu() {
   var menu = new ContextMenu{Tag="小龙娘",MinWidth=250,FontSize=12,Padding=new Thickness(8)};
   var actions=new MenuItem{Header="陪伴动作",Icon=PetDesign.Icon("spark",16)};
   foreach(var pair in new[]{new[]{"挥手招呼","greeting"},new[]{"开心摇摆","cheerful"},new[]{"害羞","shy"},new[]{"跳一跳","jump"},new[]{"睡一会儿","sleep"},new[]{"醒来","wake"}}){string action=pair[1];actions.Items.Add(SimpleItem(pair[0],delegate{PlayPetAction(action);}));}
   var more=new MenuItem{Header="更多表情与动作",Icon=PetDesign.Icon("grid",16)};
   foreach(var pair in new[]{new[]{"生气","emotion-angry"},new[]{"困惑","emotion-confused"},new[]{"无奈","emotion-exasperated"},new[]{"受惊","emotion-frightened"},new[]{"认真","emotion-serious"},new[]{"星星眼","emotion-starry"},new[]{"失落","fail"},new[]{"审查中","reviewing"},new[]{"等待","waiting"},new[]{"工作","working"},new[]{"环视一周","look-demo"},new[]{"入睡","sleep-enter"},new[]{"起飞展示","throw-start"},new[]{"飞行展示","throw-loop"},new[]{"落稳展示","land-recover"}}){string action=pair[1];more.Items.Add(SimpleItem(pair[0],delegate{PlayPetAction(action);}));}
   actions.Items.Add(more);
   menu.Items.Add(actions);
   var follow=SimpleItem("鼠标视线跟随（本次运行）",delegate{_motion.FollowCursor=!_motion.FollowCursor;UpdatePetPose();});follow.IsCheckable=true;follow.IsChecked=_motion.FollowCursor;menu.Items.Add(follow);
   var random=SimpleItem("随机陪伴动作（本次运行）",delegate{_randomActionsEnabled=!_randomActionsEnabled;});random.IsCheckable=true;random.IsChecked=_randomActionsEnabled;menu.Items.Add(random);
   var reduced=SimpleItem("减少动态效果（本次运行）",delegate{_motion.ReducedMotion=!_motion.ReducedMotion;UpdateRenderSubscription();if(_speech!=null)_speech.ReducedMotion=_motion.ReducedMotion;UpdatePetPose();});reduced.IsCheckable=true;reduced.IsChecked=_motion.ReducedMotion;menu.Items.Add(reduced);
   menu.Items.Add(new Separator());
   menu.Items.Add(SimpleItem("刷新额度", delegate { RefreshSafely(true); }));
   menu.Items.Add(SimpleItem("显示 / 隐藏面板", delegate {
    _panelPinned = !_panelPinned;
    ShowPanel(_panelPinned);
   }));
   menu.Items.Add(SimpleItem("设置…", delegate { OpenSettings(); }));
   menu.Items.Add(SimpleItem("公告详情…", delegate { OpenResetDetails(); }));
   menu.Items.Add(SimpleItem(IsVisible?"隐藏桌宠":"显示桌宠",delegate { ToggleVisible(); }));
   menu.Items.Add(SimpleItem("预览使用磁贴（虚构数据）",delegate {
    var sampleTime=DateTimeOffset.UtcNow;
    var sample=new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=12,ResetsAt=sampleTime.AddHours(3).AddMinutes(14)},SevenDay=new QuotaWindow{UsedPercent=22,ResetsAt=sampleTime.AddDays(5)}};
    QueueSpeech(new UsageNotice{Name="演示账号",Started=true,CurrentSample=sample,SampleBoundary=sampleTime,Revision=_controller.NoticeRevision});
    var endSample=new AccountQuota{FiveHour=new QuotaWindow{UsedPercent=14,ResetsAt=sample.FiveHour.ResetsAt},SevenDay=new QuotaWindow{UsedPercent=23,ResetsAt=sample.SevenDay.ResetsAt}};
    QueueSpeech(new UsageNotice{Name="演示账号",CurrentSample=endSample,SampleBoundary=sampleTime,Detail="本次约用\n5h +2%\n7d +1%",Revision=_controller.NoticeRevision});
   }));
   var mute = SimpleItem(_controller.Config.Muted ? "取消静音提醒" : "静音提醒", delegate { ToggleMute(); });
   menu.Items.Add(mute);
   var top = SimpleItem(_controller.Config.AlwaysOnTop ? "取消窗口置顶" : "窗口置顶", delegate { ToggleTopmost(); });
   menu.Items.Add(top);
   menu.Items.Add(new Separator());
   menu.Items.Add(SimpleItem("退出", delegate { Quit(); }));
   return menu;
  }

  void OpenPetMenu() {
   if(_petMenu!=null)_petMenu.IsOpen=false;
   var menu=BuildPetMenu();PetChrome.ApplyResources(menu);
   _petMenu=menu;
   menu.PlacementTarget=this;
   menu.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;
   menu.Closed+=delegate{AutoCloseTick(null,EventArgs.Empty);};
   menu.IsOpen=true;
  }

  MenuItem SimpleItem(string text, Action action) {
   var item = new MenuItem();
   item.Header = text;
   item.Icon=PetDesign.Icon(text.Contains("刷新")?"refresh":text.Contains("设置")?"grid":text.Contains("公告")?"bell":text.Contains("退出")?"exit":"spark",15);
   item.Click += delegate { action(); };
   return item;
  }

  // ----- controller bridge: no unobserved tasks, always dispatcher-bound -----
  void RefreshSafely(bool manual) {
   try {
    if(_controller.IsRefreshing) { ShowNote("正在查询账号，请稍候；本次不会重复发送请求。");return; }
    Task task = _controller.RefreshAsync(manual);
    if(task == null) return;
    task.ContinueWith(delegate(Task t) {
     if(t.IsFaulted) {
      Exception ex = t.Exception == null ? null : t.Exception.GetBaseException();
      string message = PetController.SafeError(ex);
      OnUi(delegate { ShowError(message); });
     }
    }, TaskScheduler.Default);
   } catch(Exception ex) {
    ShowError(PetController.SafeError(ex));
   }
  }

  void ShowError(string message) {
   if(String.IsNullOrEmpty(message)) return;
   _errorText.Text = message;
   _errorText.Visibility = Visibility.Visible;
  }

  void ShowNote(string message) {
   if(String.IsNullOrEmpty(message)) return;
   _noteText.Text = message;
   _noteText.Visibility = Visibility.Visible;
   _noteTimer.Stop();
   _noteTimer.Start();
  }

  void NoteTimerTick(object sender, EventArgs e) {
   _noteTimer.Stop();
   _noteText.Visibility = Visibility.Collapsed;
  }

  void OnControllerChanged(object sender, EventArgs e) {
   // BeginInvoke only: Core may still hold its lock while raising Changed.
   // Coalesce a burst of Busy/data/activity notifications into the latest state.
   if(System.Threading.Interlocked.Exchange(ref _snapshotQueued,1)!=0)return;
   Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate {
    System.Threading.Interlocked.Exchange(ref _snapshotQueued,0);
    if(!_shutdown)ApplySnapshot(_controller.Snapshot);
   });
  }

  void OnUsageNotice(object sender,UsageNotice notice){
   Dispatcher.BeginInvoke(DispatcherPriority.Background,(Action)delegate{QueueSpeech(notice);});
  }
  void QueueSpeech(UsageNotice notice){
   if(!_controller.IsCurrentNotice(notice)||_shutdown||!IsVisible||_controller.Config.Muted||!_controller.Config.UsageNotifications)return;
   // Replace an account's old state in place, including fast sessions whose
   // start notification has not yet left the queue. ID-less previews keep their
   // intentional start/finish sequence.
   if(notice.AccountId>0&&_currentSpeech!=null&&_currentSpeech.AccountId==notice.AccountId){
    _speechTimer.Stop();_currentSpeech=notice;_speech.SetNotice(notice);PositionSpeech();return;
   }
   if(notice.AccountId>0&&_speechQueue.Count>0){
    var waiting=_speechQueue.ToArray();_speechQueue.Clear();bool replaced=false;
    foreach(var item in waiting){if(item.AccountId==notice.AccountId){if(!replaced)_speechQueue.Enqueue(notice);replaced=true;}else _speechQueue.Enqueue(item);}
    if(replaced)return;
   }
   if(_speechQueue.Count>=8)_speechQueue.Dequeue();
   _speechQueue.Enqueue(notice);
   if(_currentSpeech==null)NextSpeech();
  }
  void NextSpeech(){
   _speechTimer.Stop();
   if(_shutdown||!IsVisible||_controller.Config.Muted||!_controller.Config.UsageNotifications){ClearSpeech();return;}
   while(_speechQueue.Count>0&&!_controller.IsCurrentNotice(_speechQueue.Peek()))_speechQueue.Dequeue();
   if(_speechQueue.Count==0){_currentSpeech=null;if(_speech!=null)_speech.Hide();return;}
   _currentSpeech=_speechQueue.Dequeue();_speechTopInset=Double.PositiveInfinity;
   if(_speech==null){_speech=new UsageBubbleWindow{Owner=this};_speech.Dismissed+=delegate{NextSpeech();};}
   _speech.Topmost=Topmost;_speech.ReducedMotion=_motion.ReducedMotion;_speech.SetNotice(_currentSpeech);PositionSpeech();
  }
  void SpeechTimerTick(object sender,EventArgs e){NextSpeech();}
  void ClearSpeech(){_speechTimer.Stop();_speechQueue.Clear();_currentSpeech=null;_speechDeferred=false;_speechPixels=null;if(_speech!=null)_speech.Hide();}
  Rect SpeechPetBounds(){
   double top=_petBottom-_petSize;
   var fallback=new Rect(_petLeft,top,_petSize,_petSize);
   var source=_petImage.Source as BitmapSource;
   if(source==null||source.PixelWidth!=240||source.PixelHeight!=300||_petImage.ActualWidth<=0||_petImage.ActualHeight<=0){_speechTopInset=0;return fallback;}
   try{
    // Sample only while a notice exists (at most 5Hz), allocate buffer lazily and release on clear.
    if(_speechPixels==null)_speechPixels=new byte[240*300*4];
    source.CopyPixels(_speechPixels,240*4,0);
    int first=-1;
    for(int y=0;y<300&&first<0;y++)for(int x=0;x<240;x++)if(_speechPixels[(y*240+x)*4+3]>8){first=y;break;}
    if(first<0){_speechTopInset=0;return fallback;}
    double scale=Math.Min(_petImage.ActualWidth/240,_petImage.ActualHeight/300);
    double localTop=(_petImage.ActualHeight-300*scale)*.5+first*scale;
    var p=_petImage.TranslatePoint(new Point(0,localTop),this);
    double inset=Clamp(Top+p.Y-top-10,0,_petSize*.48);
    // Follow the tallest silhouette seen during this notice, never oscillate
    // on per-frame hair/hand movement. The 10px buffer protects soft edges.
    _speechTopInset=Math.Min(_speechTopInset,inset);
    return new Rect(_petLeft,top+_speechTopInset,_petSize,_petSize-_speechTopInset);
   }catch(InvalidOperationException){_speechTopInset=0;return fallback;}catch(ArgumentException){_speechTopInset=0;return fallback;}
  }
  void PositionSpeech(){
   if(_speech==null||_currentSpeech==null)return;
   var work=_activeWork.IsEmpty?ScreenWork(Forms.Screen.PrimaryScreen):_activeWork;
   // Screen-space panel bounds are set by ArrangeSize, not stale ActualWidth.
   Rect panel=Rect.Empty;
   if(_panelShown){double x=Canvas.GetLeft(_bubble),y=Canvas.GetTop(_bubble);if(!Double.IsNaN(x)&&!Double.IsNaN(y)){double h=_bubble.DesiredSize.Height;if(h<=0)h=_bubble.ActualHeight;panel=new Rect(Left+x,Top+y,_actualPanelWidth,Math.Min(work.Height,h));}}
   var pet=SpeechPetBounds();
   var placement=PetPlacement.PlaceSpeech(work,pet,new Size(_speech.Width,_speech.Height),panel);
   if(placement.IsEmpty){_speechDeferred=true;_speechTimer.Stop();_speech.Hide();return;}
   bool resume=_speechDeferred||!_speech.IsVisible;
   _speechDeferred=false;_speech.Left=placement.Left;_speech.Top=placement.Top;
   if(IsVisible&&!_shutdown){if(!_speech.IsVisible)_speech.Show();if(resume||!_speechTimer.IsEnabled)_speechTimer.Start();}
  }

  void OnAlertRaised(object sender, AlertEventArgs e) {
   string text = e == null ? null : e.Text;
   if(String.IsNullOrEmpty(text)) return;
   Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate { ShowBalloon(text); });
  }

  void ShowBalloon(string text) {
   // Muted is enforced by Core; the UI only displays what it is given.
   if(_controller.Config.Muted) return;
   try { ShowNoticeToast("额度提醒",text); } catch { }
  }

  void ApplySnapshot(PetSnapshot snapshot) {
   if(snapshot == null) return;
   bool demo = snapshot.IsDemo || _controller.IsDemo;
   _demoText.Visibility = demo ? Visibility.Visible : Visibility.Collapsed;
   if(demo) _demoText.Text = "演示模式 · 虚构数据，未连接任何站点。填入 Key 并保存后才会查询。";
   _badgeText.Text = snapshot.Busy ? "● 刷新中" : (demo ? "● 演示" : snapshot.Accounts!=null && snapshot.Accounts.Count>0 ? "● 已查询" : "● 待查询");
   _refreshButton.IsEnabled = !snapshot.Busy && !_controller.IsRefreshing;
   _refreshButton.ToolTip = snapshot.Busy ? "正在查询额度…" : "刷新额度与 Token";
   int count = snapshot.Accounts == null ? 0 : snapshot.Accounts.Count;
   int warnings = snapshot.Accounts == null ? 0 : snapshot.Accounts.Count(a => a.Stale || !String.IsNullOrEmpty(a.Error) || (a.FiveHour!=null && a.FiveHour.UsedPercent>=80) || (a.SevenDay!=null && a.SevenDay.UsedPercent>=80));
   _statusPose = snapshot.Busy ? "working" : warnings>0 || !String.IsNullOrEmpty(snapshot.Error) ? "attention" : "idle";
   if(IsVisible)UpdatePetPose();
   _summaryText.Text = count + " 个账号" + (warnings>0 ? "  ·  "+warnings+" 个需留意" : "  ·  陪你安心使用每一份额度");
   _lastSuccessText.Text = snapshot.LastSuccess.HasValue
    ? "最近成功更新：" + snapshot.LastSuccess.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture) + "（本机时间）"
    : "最近成功更新：暂无";
   string topError = snapshot.Error;
   if(!String.IsNullOrEmpty(topError)) {
    if(_errorText.Text!=topError)_errorText.Text = topError;
    _errorText.Visibility = Visibility.Visible;
    _errorText.Foreground = demo ? PetTheme.Brush(0x8A, 0x96, 0xA3) : PetTheme.Brush(0xB0, 0x30, 0x30);
   } else {
    _errorText.Visibility = Visibility.Collapsed;
   }
   _shownAccounts = snapshot.Accounts ?? new List<AccountQuota>();_dashboardSnapshot=snapshot;
   UpdateDashboard();
   if(_panelShown&&IsVisible)UpdateAccountViews();
   ApplyConfigIfChanged();
   if(_panelShown)ArrangeSize();
   UpdateTrayState();
  }

  // Quota and activity refreshes update the existing account tiles in place.
  // UpdateDashboard already refreshes _dashboardAccountTiles; avoid doing it twice.
  void UpdateAccountViews() {
   foreach(var update in _activityViews)update();
   foreach(var cycle in _cycles)cycle.Update();
  }

  FrameworkElement BuildAccount(AccountQuota account) {
   var stack = new StackPanel();
   var header = new Grid();
   header.ColumnDefinitions.Add(new ColumnDefinition());
   var idColumn = new ColumnDefinition();
   idColumn.Width = GridLength.Auto;
   header.ColumnDefinitions.Add(idColumn);
   var name = new TextBlock();
   name.Text = String.IsNullOrEmpty(account.Name) ? ("账号 " + account.Id.ToString(CultureInfo.CurrentCulture)) : account.Name;
   name.FontSize = 12;
   name.FontWeight = FontWeights.SemiBold;
   name.TextTrimming = TextTrimming.CharacterEllipsis;
   name.Foreground = PetTheme.Brush(0x1F, 0x2C, 0x3A);
   header.Children.Add(name);
   var right = new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
   var activityText=new TextBlock { FontSize=10, VerticalAlignment=VerticalAlignment.Center };
   var activityBadge=new Border { Child=activityText, CornerRadius=new CornerRadius(6), Padding=new Thickness(6,2,6,2), Margin=new Thickness(6,0,0,0) };
   string lastActivityText=null;DateTimeOffset? lastSample=null;bool lastKnown=false;
   Action updateActivity=delegate {
    bool known=account.CurrentConcurrency.HasValue&&account.ActivityUpdatedAt.HasValue&&DateTimeOffset.UtcNow-account.ActivityUpdatedAt.Value<TimeSpan.FromSeconds(20);
    bool active=known&&account.CurrentConcurrency.Value>0;
    string text=!known?"状态未知":active?"● 使用中 "+account.CurrentConcurrency.Value+(account.Concurrency.HasValue?" / "+account.Concurrency.Value:""):"空闲";
    if(text!=lastActivityText) {
     activityText.Text=text;lastActivityText=text;
     activityText.Foreground=active?PetTheme.Brush(0x9A,0x65,0x00):PetTheme.Brush(0x77,0x88,0x99);
     activityBadge.Background=active?PetTheme.Brush(0xFF,0xF0,0xC2):PetTheme.Brush(0xF0,0xF4,0xF6);
    }
    if(activityBadge.ToolTip==null||known!=lastKnown||account.ActivityUpdatedAt!=lastSample) {
     activityBadge.ToolTip="服务端并发占用快照；开启气泡时后台采样，否则仅面板展开时采样；约5秒间隔，失败退避，非实时推送。"+(known?"\n采样："+account.ActivityUpdatedAt.Value.ToLocalTime().ToString("HH:mm:ss"):"\n未提供、查询失败或采样已过期；不视为空闲。");
     lastKnown=known;lastSample=account.ActivityUpdatedAt;
    }
   };
   _activityViews.Add(updateActivity);updateActivity();
   right.Children.Add(activityBadge);
   Grid.SetColumn(right,1);
   header.Children.Add(right);
   stack.Children.Add(header);

   bool stale = account.Stale;
   if(!stale && account.FiveHour != null && account.FiveHour.UpdatedAt.HasValue
    && DateTimeOffset.UtcNow - account.FiveHour.UpdatedAt.Value > TimeSpan.FromMinutes(20)) stale = true;
   stack.Children.Add(BuildBar("5小时", account.FiveHour, account.Id, "5h", stale));
   stack.Children.Add(BuildBar("7天", account.SevenDay, account.Id, "7d", stale));

   if(!String.IsNullOrEmpty(account.Error)) stack.Children.Add(NoteText("⚠ " + account.Error, Color.FromRgb(0xB0, 0x30, 0x30)));
   return new Border { Child=stack, Padding=new Thickness(10,7,10,8), Margin=new Thickness(0,0,0,6), CornerRadius=new CornerRadius(12), Background=PetTheme.Brush(230,255,255,255), BorderBrush=PetTheme.Brush(0xE3,0xEA,0xEE), BorderThickness=new Thickness(1) };
  }

  FrameworkElement BuildBar(string label, QuotaWindow window, int accountId, string cycleKey, bool stale) {
   var grid = new Grid();
   grid.Margin = new Thickness(0, 5, 0, 0);
   grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
   var middle = new ColumnDefinition();
   middle.Width = new GridLength(1, GridUnitType.Star);
   grid.ColumnDefinitions.Add(middle);
   var right = new ColumnDefinition();
   right.Width = GridLength.Auto;
   grid.ColumnDefinitions.Add(right);

   var tag = new TextBlock();
   tag.Text = label;
   tag.FontSize = 11;
   tag.VerticalAlignment = VerticalAlignment.Center;
   tag.Foreground = PetTheme.Brush(0x55, 0x64, 0x73);
   grid.Children.Add(tag);

   var barStack = new StackPanel();
   barStack.VerticalAlignment = VerticalAlignment.Center;
   var track = new Border();
   track.Height = 8;
   track.CornerRadius = new CornerRadius(4);
   track.Background = PetTheme.Brush(0xE4, 0xE9, 0xEE);
   var fillGrid = new Grid();
   track.Child = fillGrid;
   var fillColumn = new ColumnDefinition();
   fillColumn.Width = new GridLength(0, GridUnitType.Star);
   var restColumn = new ColumnDefinition();
   restColumn.Width = new GridLength(1, GridUnitType.Star);
   fillGrid.ColumnDefinitions.Add(fillColumn);
   fillGrid.ColumnDefinitions.Add(restColumn);
   var fill = new Border();
   fill.CornerRadius = new CornerRadius(4);
   fill.HorizontalAlignment = HorizontalAlignment.Stretch;
   fill.Background = PetTheme.Brush(0x41, 0xB3, 0x7A);
   fillGrid.Children.Add(fill);
   barStack.Children.Add(track);
   var countdown = new TextBlock();
   countdown.FontSize = 10;
   countdown.Margin = new Thickness(0, 2, 0, 0);
   countdown.Foreground = PetTheme.Brush(0x8A, 0x96, 0xA3);
   countdown.TextTrimming = TextTrimming.CharacterEllipsis;
   barStack.Children.Add(countdown);
   Grid.SetColumn(barStack, 1);
   grid.Children.Add(barStack);

   var percent = new TextBlock();
   percent.FontSize = 11;
   percent.MinWidth = 44;
   percent.Margin = new Thickness(8, 0, 0, 0);
   percent.TextAlignment = TextAlignment.Right;
   percent.VerticalAlignment = VerticalAlignment.Center;
   percent.Foreground = PetTheme.Brush(0x22, 0x33, 0x44);
   Grid.SetColumn(percent, 2);
   grid.Children.Add(percent);

   var view = new CycleView();
   view.AccountId = accountId;
   view.CycleKey = cycleKey;
   view.Window = window;
   view.Fill = fill;
   view.FillColumn = fillColumn;
   view.RestColumn = restColumn;
   view.PercentText = percent;
   view.CountdownText = countdown;
   view.Stale = stale;
   _cycles.Add(view);
   view.Update();
   return grid;
  }

  void ClockTick(object sender, EventArgs e) {
   if(_shutdown||!_panelShown||!IsVisible) return;
   UpdateResetReminderBar();
   OnDashboardTick();
   foreach(var update in _activityViews)update();
   for(int i = 0; i < _cycles.Count; i++) {
    try { _cycles[i].Update(); } catch { }
   }
  }
  // ----- simple toggles reuse SaveConfig so the setting persists -----
  // Persist preferences without resetting snapshots or triggering a query.
  bool TryPersist(PetConfig cfg, out string error) {
   error = null;
   int[] ids = cfg.AccountIds;
   if(ids == null || ids.Length == 0 || ids.Any(id=>id<=0) || ids.Distinct().Count()!=ids.Length) {
    error = "尚未配置账号，此次修改只在本次运行内生效。";
    return false;
   }
   string key;
   try { key = _controller.ReadKey(); }
   catch(Exception ex) { error = PetController.SafeError(ex); return false; }
   if(key == null) key = "";
   try { _controller.UpdatePreferences(cfg.AlwaysOnTop, cfg.Muted); }
   catch(Exception ex) { error = PetController.SafeError(ex); return false; }
   key = null;
   return true;
  }

  void ToggleMute() {
   var cfg = _controller.Config;
   cfg.Muted = !cfg.Muted;
   string error;
   try {
    if(!TryPersist(cfg, out error)) ShowNote("静音设置：" + error);
   } catch(Exception ex) {
    cfg.Muted = !cfg.Muted;
    ShowError("无法保存静音设置：" + PetController.SafeError(ex));
   }
   if(cfg.Muted)ClearSpeech();
   UpdateTrayState();
  }

  void ToggleTopmost() {
   var cfg = _controller.Config;
   cfg.AlwaysOnTop = !cfg.AlwaysOnTop;
   string error;
   try {
    if(!TryPersist(cfg, out error)) ShowNote("置顶设置：" + error);
   } catch(Exception ex) {
    cfg.AlwaysOnTop = !cfg.AlwaysOnTop;
    ShowError("无法保存置顶设置：" + PetController.SafeError(ex));
   }
   Topmost = _controller.Config.AlwaysOnTop;
   if(_speech!=null)_speech.Topmost=Topmost;
   UpdateTrayState();
  }

  void ApplyConfigIfChanged() {
   PetConfig cfg = _controller.Config;
   if(cfg == null) return;
   Topmost = cfg.AlwaysOnTop;
   if(_speech!=null)_speech.Topmost=Topmost;
   if(cfg.Muted||!cfg.UsageNotifications||(_currentSpeech!=null&&!_controller.IsCurrentNotice(_currentSpeech)))ClearSpeech();
   double size = Clamp(cfg.PetSize, 100, 400);
   if(Math.Abs(size - _petSize) > 0.01) {
    _petSize = size;
    if(_column != null) _column.Width = new GridLength(_petSize);
    if(_imageHost != null) { _imageHost.Width = _petSize; _imageHost.Height = _petSize; }
    ArrangeSize();
   }
  }

  // ----- settings dialog -----
  void OpenSettings() {
   if(_settingsOpen) return;
   _settingsOpen = true;
   try {
    var dialog = new SettingsWindow(_controller);
    dialog.Owner = this;
    dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    bool? saved = dialog.ShowDialog();
    if(saved == true) {
     _randomActionsEnabled=_controller.Config.RandomActions;
     _hideTimer.Stop();
     if(!_panelPinned) _hideTimer.Start();
    }
    ApplyConfigIfChanged();
    UpdateTrayState();
   } catch(Exception ex) {
    ShowError("设置窗口打开失败：" + PetController.SafeError(ex));
   } finally {
    _settingsOpen = false;
    AutoCloseTick(null,EventArgs.Empty);
   }
  }

  // ----- test hooks used by --smoke-test (no site is contacted) -----
  public void OpenPanelForTest() {
   var snapshot = _controller.Snapshot;
   if(snapshot != null) ApplySnapshot(snapshot);
   _panelPinned = true;
   ShowPanel(true);
   _bubble.BeginAnimation(UIElement.OpacityProperty,null);
   _bubble.Opacity=1;
   // Force a synchronous layout pass so ActualWidth/Height are valid for RenderTargetBitmap.
   UpdateLayout();
  }

  public void SettingsForTest() { OpenSettings(); }

  // One bar per account and cycle; countdown refreshes on the clock timer.
  class CycleView {
   public int AccountId;
   public string CycleKey;
   public QuotaWindow Window;
   public Border Fill;
   public ColumnDefinition FillColumn;
   public ColumnDefinition RestColumn;
   public TextBlock PercentText;
   public TextBlock CountdownText;
   public bool Stale;
   bool _initialized;
   double? _lastUsed;
   string _lastCountdown;

   public void Update() {
    double? used = Window == null ? null : Window.UsedPercent;
    if(!_initialized||!Nullable.Equals(used,_lastUsed)) {
    _lastUsed=used;_initialized=true;
    if(used.HasValue && !Double.IsNaN(used.Value) && !Double.IsInfinity(used.Value)) {
     double shown = used.Value;
     double ratio = shown / 100.0;
     if(ratio < 0) ratio = 0;
     if(ratio > 1) ratio = 1;
     FillColumn.Width = new GridLength(ratio, GridUnitType.Star);
     RestColumn.Width = new GridLength(1 - ratio, GridUnitType.Star);
     Fill.Background = BrushFor(shown);
     // Text is never clamped down: 103.2% stays visible even though the bar is full.
     PercentText.Text = shown.ToString("0.#", CultureInfo.CurrentCulture) + "%";
     PercentText.Foreground = shown >= 100
      ? PetTheme.Brush(0xC0, 0x2A, 0x2A)
      : PetTheme.Brush(0x22, 0x33, 0x44);
    } else {
     FillColumn.Width = new GridLength(0, GridUnitType.Star);
     RestColumn.Width = new GridLength(1, GridUnitType.Star);
     Fill.Background = PetTheme.Brush(0xC5, 0xCD, 0xD5);
     PercentText.Text = "未知";
     PercentText.Foreground = PetTheme.Brush(0x8A, 0x96, 0xA3);
    }
    }
    string countdown=Countdown() + (Stale ? " · 旧数据" : "");
    if(countdown!=_lastCountdown) {
     _lastCountdown=countdown;CountdownText.Text=countdown;
     CountdownText.Foreground=Stale?PetTheme.Brush(0xB0,0x6A,0x00):PetTheme.Brush(0x8A,0x96,0xA3);
    }
   }

   string Countdown() {
    if(Window == null || !Window.ResetsAt.HasValue) return "重置：未知";
    DateTimeOffset reset = Window.ResetsAt.Value;
    TimeSpan left = reset - DateTimeOffset.UtcNow;
    if(left.TotalSeconds <= 0) return "重置：已到重置时间（等待新采样）";
    int days = (int)left.TotalDays;
    if(days >= 1) return "重置：" + days.ToString(CultureInfo.CurrentCulture) + " 天 " + left.Hours.ToString(CultureInfo.CurrentCulture) + " 小时";
    if(left.TotalHours >= 1) return "重置：" + ((int)left.TotalHours).ToString(CultureInfo.CurrentCulture) + " 小时 " + left.Minutes.ToString(CultureInfo.CurrentCulture) + " 分";
    int minutes = (int)Math.Ceiling(left.TotalMinutes);
    if(minutes < 1) minutes = 1;
    return "重置：约 " + minutes.ToString(CultureInfo.CurrentCulture) + " 分";
   }

   static Brush BrushFor(double percent) {
    if(percent >= 100) return PetTheme.Brush(0xD4, 0x3F, 0x3F);
    if(percent >= 95) return PetTheme.Brush(0xE2, 0x7A, 0x2E);
    if(percent >= 80) return PetTheme.Brush(0xE8, 0xB0, 0x33);
    return PetTheme.Brush(0x41, 0xB3, 0x7A);
   }
  }
 }

 // Settings dialog: no XAML, no key logging, HTTP consent checked before any key transmission.
 public partial class SettingsWindow : Window {
  readonly PetController _controller;
  readonly TextBox _url = new TextBox();
  readonly PasswordBox _key = new PasswordBox();
  readonly StackPanel _accountRows = new StackPanel();
  readonly List<AccountEditor> _editors = new List<AccountEditor>();
  readonly TextBlock _accountCount = new TextBlock();
  class AccountEditor {
   public ComboBox Combo=new ComboBox();
   public TextBox Id=new TextBox();
   public TextBox Name=new TextBox();
   public CheckBox Enabled=new CheckBox { Content="监测", IsChecked=true, VerticalAlignment=VerticalAlignment.Center };
   public FrameworkElement View;
  }
  readonly TextBox _autoClose = new TextBox();
  readonly TextBox _refresh = new TextBox();
  readonly TextBox _size = new TextBox();
  readonly CheckBox _startup = new CheckBox();
  readonly TextBlock _startupHint = new TextBlock();
  readonly Button _startupUpdate = new Button();
  readonly StartupManager _startupManager;
  readonly CheckBox _top = new CheckBox();
  readonly CheckBox _mute = new CheckBox();
  readonly CheckBox _usageNotifications=new CheckBox();
  readonly CheckBox _randomActions=new CheckBox();
  readonly CheckBox _httpAgree = new CheckBox();
  readonly TextBlock _message = new TextBlock();
  readonly Button _listButton = new Button();
  readonly Button _saveButton = new Button();
  readonly Button _clearButton = new Button();
  List<AccountChoice> _choices = new List<AccountChoice>();
  const int MinRefreshSeconds = 60;
  const int MaxRefreshSeconds = 3600;
  bool _busy;

  bool _keyPresent;

  public SettingsWindow(PetController controller):this(controller,controller!=null&&!controller.IsIsolated&&Store.TestDirectory==null?new StartupManager(new RegistryStartupStore(),Forms.Application.ExecutablePath):null){}
  // Injectable store keeps UI tests and isolated demos away from real login settings.
  public SettingsWindow(PetController controller,StartupManager startupManager) {
   if(controller == null) throw new ArgumentNullException("controller");
   _controller = controller;
   _startupManager=startupManager;
   PetTheme.Apply(this);
   Title = "小龙娘 · 账号与外观";
   Width = Math.Min(920,SystemParameters.WorkArea.Width-24);
   Height = Math.Min(780,SystemParameters.WorkArea.Height-40);
   MinWidth = Math.Min(720,Width);
   MinHeight = Math.Min(520,Height);
   ResizeMode = ResizeMode.CanResize;
   WindowStyle = WindowStyle.SingleBorderWindow;
   ShowInTaskbar = false;
   Background = DashboardTheme.Brush(DashboardTheme.CardBg);
   BuildUi();
   LoadConfigIntoForm();
   PetChrome.WrapWindow(this);
  }

  static TextBlock Label(string text) {
   var block = new TextBlock();
   block.Text = text;
   block.FontSize = 12;
   block.Margin = new Thickness(0, 10, 0, 3);
   block.Foreground = PetTheme.Ink;
   return block;
  }

  static TextBlock Hint(string text, Color color) {
   var block = new TextBlock();
   block.Text = text;
   block.FontSize = 11;
   block.TextWrapping = TextWrapping.Wrap;
   block.Margin = new Thickness(0, 6, 0, 0);
   block.Foreground = color==Color.FromRgb(0x66,0x77,0x88)?PetTheme.Accent:PetTheme.Brush(color.A,color.R,color.G,color.B);
   return block;
  }

  static Button MakeButton(string text, RoutedEventHandler handler) {
   var button = new Button();
   button.Content = text;
   button.Padding = new Thickness(12, 4, 12, 4);
   button.Margin = new Thickness(0, 0, 8, 0);
   button.MinWidth = 88;
   if(handler != null) button.Click += handler;
   return button;
  }

  void UpdateAccountCount() {
   _accountCount.Text="账号池 · "+_editors.Count+" 项 / "+_editors.Count(e=>e.Enabled.IsChecked==true)+" 启用";
  }

  void ImportChoices() {
   if(_choices.Count==0) { ShowProblem("请先点击“查询账号列表”，或使用“添加账号”手填 ID。");return; }
   var ids=new HashSet<int>();
   foreach(var editor in _editors) { int id;if(Int32.TryParse(editor.Id.Text,out id)) ids.Add(id); }
   // Replace only untouched placeholder rows, never discard an edited nickname.
   foreach(var blank in _editors.Where(e=>String.IsNullOrWhiteSpace(e.Id.Text)&&String.IsNullOrWhiteSpace(e.Name.Text)).ToArray()) {
    _editors.Remove(blank);_accountRows.Children.Remove(blank.View);
   }
   int newCount=_choices.Count(c=>!ids.Contains(c.Id));
   bool bulk=newCount>50;
   if(bulk && PetChrome.ShowMessage(this,"将添加 "+newCount+" 个候选账号。为避免立即产生大量请求，这批新增项默认停用；添加后请只勾选实际需要监测的账号。继续吗？","批量添加账号",MessageBoxButton.OKCancel)!=MessageBoxResult.OK) { UpdateAccountCount();return; }
   int added=0;
   foreach(var choice in _choices) if(ids.Add(choice.Id)) { AddAccountEditor(choice.Id,choice.Name,!bulk);added++; }
   UpdateAccountCount();SetBusy(false,"已添加 "+added+" 个新账号；已有 ID 自动跳过。"+(bulk?"本批新增项默认停用，请勾选所需账号。":"保存后才开始监测。"));
  }

  void LoadConfigIntoForm() {
   PetConfig cfg = _controller.Config;
   _url.Text = cfg != null && !String.IsNullOrEmpty(cfg.BaseUrl) ? cfg.BaseUrl : "http://82.158.91.85:8080";
   if(cfg!=null && cfg.AccountIds!=null) for(int i=0;i<cfg.AccountIds.Length;i++) {
    AddAccountEditor(cfg.AccountIds[i],cfg.AccountNames!=null && i<cfg.AccountNames.Length?cfg.AccountNames[i]:"",cfg.AccountEnabled==null || i>=cfg.AccountEnabled.Length || cfg.AccountEnabled[i]);
   }
   if(_editors.Count==0) AddAccountEditor(0,"",true);
   int seconds = cfg == null ? 120 : cfg.RefreshSeconds;
   if(seconds < MinRefreshSeconds) seconds = MinRefreshSeconds;
   if(seconds > MaxRefreshSeconds) seconds = MaxRefreshSeconds;
   _refresh.Text = seconds.ToString(CultureInfo.InvariantCulture);
    _autoClose.Text = (cfg==null?15:cfg.PanelAutoCloseSeconds).ToString(CultureInfo.InvariantCulture);
   double size = cfg == null ? 210 : cfg.PetSize;
   if(size < 100) size = 100;
   if(size > 400) size = 400;
   _size.Text = size.ToString("0", CultureInfo.InvariantCulture);
   _top.IsChecked = cfg == null || cfg.AlwaysOnTop;
   _mute.IsChecked = cfg != null && cfg.Muted;
   _usageNotifications.IsChecked=cfg==null||cfg.UsageNotifications;
   _randomActions.IsChecked=cfg==null||cfg.RandomActions;
   _activeQuotaSampling.IsChecked=cfg==null||cfg.ActiveQuotaSampling;
   LoadStartupState();
   try {
    string stored = _controller.ReadKey();
    _keyPresent = !String.IsNullOrWhiteSpace(stored);
    _authMode.SelectedIndex=AdminSessionCredential.IsSession(stored)?1:0;
    if(_authMode.SelectedIndex==1)_loginStatus.Text="已保存管理员会话；保留当前登录可直接保存。会话到期时使用刷新令牌自动续期。";
    stored = null;
   } catch(Exception ex) {
    // A corrupted or site-mismatched credential must not crash the dialog.
    _keyPresent = false;
    _message.Text = "已保存的 Key 无法读取：" + PetController.SafeError(ex) + " 请重新输入。";
   }
   _key.Password = "";
   UpdateHttpAgreeState();
   _url.TextChanged += delegate { UpdateHttpAgreeState(); };
  }

  void LoadStartupState() {
   _startupUpdate.Visibility=Visibility.Collapsed;
   _startup.IsEnabled=_startupManager!=null;
   if(_startupManager==null){_startup.IsChecked=false;_startupHint.Text="隔离演示 / 测试模式：自启动不可用，不读取或修改系统启动项。";return;}
   try{
    string command=_startupManager.Read();bool enabled=command!=null;
    _startup.IsChecked=enabled;
    _startupHint.Text=(enabled?"已开启":"未开启")+" · 此开关立即生效，不受下方保存 / 取消影响。无需管理员权限。\n当前程序："+_startupManager.Executable+"\n请保留完整资源目录；移动 / 升级后可在此更新启动路径。";
    if(enabled&&!_startupManager.Matches(command)){
     _startupHint.Text+="\n已有启动项指向其他路径或使用旧参数，可点击下方按钮更新；取消勾选将移除本程序启动项。";
     _startupUpdate.Visibility=Visibility.Visible;
    }
   }catch(Exception ex){_startup.IsChecked=false;_startup.IsEnabled=false;_startupHint.Text=PetController.SafeError(ex);}
  }

  void StartupClick(object sender,RoutedEventArgs e){ApplyStartup(_startup.IsChecked==true);}
  void ApplyStartup(bool enabled){
   if(_startupManager==null)return;
   try{_startupManager.SetEnabled(enabled);LoadStartupState();}
   catch(Exception ex){LoadStartupState();ShowProblem(PetController.SafeError(ex));}
  }

  void UpdateHttpAgreeState() {
   bool http = IsPlainHttp(_url.Text);
   _httpAgree.IsEnabled = http;
   if(!http) _httpAgree.IsChecked = false;
  }

  static bool IsPlainHttp(string url) {
   Uri uri;
   if(!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out uri)) return false;
   return uri.Scheme == Uri.UriSchemeHttp;
  }

  string KeyForTransfer(out string problem) {
   problem = null;
   if(_authMode.SelectedIndex==1)return SessionForTransfer(out problem);
   string typed = _key.Password;
   if(!String.IsNullOrWhiteSpace(typed)) return typed.Trim();
   if(_keyPresent) {
    try{if(Sub2Client.NormalizeBase(_url.Text)!=Sub2Client.NormalizeBase(_controller.Config.BaseUrl)){problem="站点地址已变更，请重新输入目标站点的 Key，避免把原密钥发送给其他站点。";return null;}}catch(Exception ex){problem=PetController.SafeError(ex);return null;}
    try {
     string stored = _controller.ReadKey();
     if(AdminSessionCredential.IsSession(stored)){problem="已保存的是管理员登录会话，请切换至管理员登录，或填写新的 API Key。";return null;}
     if(!String.IsNullOrWhiteSpace(stored)) return stored;
     _keyPresent = false;
    } catch(Exception ex) {
     problem = "已保存的 Key 无法读取：" + PetController.SafeError(ex);
     return null;
    }
   }
   problem = "请先填写管理员 API Key。";
   return null;
  }

  void ListAccountsClick(object sender, RoutedEventArgs e) {
   if(_busy) return;
   _message.Text = "";
   if(IsPlainHttp(_url.Text) && _httpAgree.IsChecked != true) {
    _message.Text = "使用 HTTP 前必须勾选同意：Key 会以明文经过网络传输。";
    return;
   }
   string problem;
   string key = KeyForTransfer(out problem);
   if(key == null) {
    _message.Text = String.IsNullOrEmpty(problem) ? "请先填写管理员 API Key。" : problem;
    return;
   }
   string url = _url.Text;
   SetBusy(true, "正在查询账号列表…");
   Task<List<AccountChoice>> task;
   try {
    task = _controller.ListAccountsAsync(url, key);
   } catch(Exception ex) {
    SetBusy(false, null);
    ShowProblem(PickListError(PetController.SafeError(ex)));
    return;
   }
   task.ContinueWith(delegate(Task<List<AccountChoice>> t) {
    Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate {
     if(t.IsFaulted) {
      Exception ex = t.Exception == null ? null : t.Exception.GetBaseException();
      SetBusy(false, null);
      ShowProblem(PickListError(PetController.SafeError(ex)));
      return;
     }
     if(t.IsCanceled) { SetBusy(false, null); ShowProblem("账号列表查询已取消。"); return; }
     FillChoices(t.Result);
     SetBusy(false, "已读取 " + (_choices.Count).ToString(CultureInfo.CurrentCulture) + " 个账号，可在下拉框选择。");
    });
   }, TaskScheduler.Default);
  }

  static string PickListError(string message) {
   return "未读取到账号列表：" + (String.IsNullOrEmpty(message) ? "请检查地址与 Key。" : message) + " 可直接手动填写账号 ID。";
  }

  void FillChoices(List<AccountChoice> choices) {
   _choices = choices == null ? new List<AccountChoice>() : choices;
   foreach(var editor in _editors) { editor.Combo.ItemsSource=_choices;editor.Combo.SelectedIndex=-1; }
  }

  void PickChoice(ComboBox combo, TextBox id, TextBox name) {
   var choice = combo.SelectedItem as AccountChoice;
   if(choice == null) return;
   id.Text = choice.Id.ToString(CultureInfo.InvariantCulture);
   name.Text = choice.Name;
  }

  void SetBusy(bool busy, string message) {
   _busy = busy;
   _listButton.IsEnabled = !busy;
   _saveButton.IsEnabled = !busy;
   _clearButton.IsEnabled = !busy;
   UpdateLoginBusy(busy);
   if(!String.IsNullOrEmpty(message)) {
    _message.Text = message;
    _message.Foreground = busy ? PetTheme.Brush(0x55, 0x66, 0x77) : PetTheme.Brush(0x33, 0x55, 0x33);
   }
  }

  void ShowProblem(string text) {
   _message.Text = text;
   _message.Foreground = PetTheme.Brush(0xB0, 0x30, 0x30);
  }

  void ClearKeyClick(object sender, RoutedEventArgs e) {
   if(_busy) return;
   try {
    _controller.ClearCredentials();
    _key.Password = "";
    _draftSession=null;_pendingLoginToken=null;_sessionReplacementPending=false;_adminPassword.Clear();_sessionImport.Clear();_loginStatus.Text="本机登录会话已清除。";
    _keyPresent = false;
    SetBusy(false, "已清除本机保存的凭据，请重新输入 Key 或登录。");
   } catch(Exception ex) {
    ShowProblem("无法清除 Key：" + PetController.SafeError(ex));
   }
  }

  void SaveClick(object sender, RoutedEventArgs e) {
   if(_busy) return;
   try {
    string url = (_url.Text ?? "").Trim();
    if(url.Length == 0) { ShowProblem("请填写站点地址。"); return; }
    if(_editors.Count==0) { ShowProblem("请至少添加一个账号；暂时不查询可取消全部“监测”勾选。");return; }
    var ids=new List<int>();var names=new List<string>();var enabled=new List<bool>();
    for(int i=0;i<_editors.Count;i++) {
     var editor=_editors[i];int id;
     if(!Int32.TryParse((editor.Id.Text??"").Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out id)||id<=0) { ShowProblem("第 "+(i+1)+" 项的账号 ID 必须是正整数。");return; }
     if(ids.Contains(id)) { ShowProblem("账号 ID 必须不同，重复 ID："+id);return; }
     ids.Add(id);string name=(editor.Name.Text??"").Trim();names.Add(name.Length==0?"账号 "+id:name);enabled.Add(editor.Enabled.IsChecked==true);
    }
    int seconds;
    if(!Int32.TryParse((_refresh.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds) || seconds < MinRefreshSeconds || seconds > MaxRefreshSeconds) {
     ShowProblem("刷新间隔必须是 " + MinRefreshSeconds + " ~ " + MaxRefreshSeconds + " 之间的整数秒。"); return;
    }
    int autoClose;
    if(!Int32.TryParse((_autoClose.Text??"").Trim(),out autoClose)||(autoClose!=0&&(autoClose<5||autoClose>3600))){ShowProblem("面板自动收起必须为 0 或 5 ~ 3600 之间的整数秒。");return;}
    double size;
    if(!Double.TryParse((_size.Text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out size)
     && !Double.TryParse((_size.Text ?? "").Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out size)) {
     ShowProblem("角色尺寸必须是数字。"); return;
    }
    if(Double.IsNaN(size) || Double.IsInfinity(size) || size < 100 || size > 400) { ShowProblem("角色尺寸必须在 100 ~ 400 像素之间。"); return; }
    if(IsPlainHttp(url) && _httpAgree.IsChecked != true) {
     ShowProblem("使用 HTTP 地址保存前，必须勾选同意明文传输风险；建议改用 https。"); return;
    }
    string problem;
    string key = KeyForTransfer(out problem);
    if(key == null) {
     // Require a valid typed key or a safe same-site stored credential.
     ShowProblem(String.IsNullOrEmpty(problem)?"请填写管理员 API Key。":problem);return;
    }
    var config = new PetConfig();
    config.BaseUrl = url;
    config.AccountIds = ids.ToArray();
    config.AccountNames = names.ToArray();
    config.AccountEnabled = enabled.ToArray();
    config.RefreshSeconds = seconds;
     config.PanelAutoCloseSeconds = autoClose;
    config.PetSize = size;
    config.AlwaysOnTop = _top.IsChecked == true;
    config.Muted = _mute.IsChecked == true;
    config.UsageNotifications=_usageNotifications.IsChecked==true;
    config.RandomActions=_randomActions.IsChecked==true;
    config.ActiveQuotaSampling=_activeQuotaSampling.IsChecked==true;
    _controller.SaveConfig(config, key);
    key = null;
    DialogResult = true;
   } catch(Exception ex) {
    ShowProblem("保存失败：" + PetController.SafeError(ex));
   }
  }
 }
}
