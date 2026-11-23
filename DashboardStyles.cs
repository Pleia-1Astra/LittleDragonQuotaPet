using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace QuotaPet {
 // 统一浅紫前端皮肤（DashboardStyles.cs）。不引用 PetTheme 的旧默认样式；
 // 仅选用项目已有的 PetFonts（字体），必须在同一编译单元中（build 已包含 PetFonts.cs）。
 //
 // 公共接口（调用方只需这三个）：
 //   PetChrome.ApplyResources(FrameworkElement owner)   在构造窗口/菜单时调用一次，注入统一控件样式
 //   PetChrome.WrapWindow(Window window)                内容构建完成后调用一次，套用圆角标题栏外壳
 //                                                      （仅普通窗口；透明桌宠本体不要调用）
 //   PetChrome.ShowMessage(Window owner, string message, string title = null, MessageBoxButton button = OK)
 //                                                      主题化提示框；参数/返回值语义与 MessageBox.Show 一致
 //                                                      （返回 OK / Cancel），OKCancel 保留取消与 Esc
 //                                                      布尔便捷版：PetChrome.Confirm(owner, message, title)
 //
 // 说明：
 //  - 只使用纯 C# + .NET Framework 4.8 内置 WPF 类型，无外部包、无第三方 DLL。
 //  - 样式由内联 ResourceDictionary 字符串解析（XamlReader.Parse），不依赖 XAML 文件与打包资源。
 //  - WrapWindow 必须在 window.Show() 之前调用（AllowsTransparency 需在创建窗口句柄前设置）。
 //  - 统一主题同时写入 Application.Current.Resources，使 TextBox/ScrollViewer 内部滚动条、菜单与
 //    提示框等模板内元素也能取到样式；不覆盖调用方自定义的同名资源以外的任何东西。
 //  - 无循环动画、无阴影特效；仅颜色/边框状态切换，开销可忽略。

 // 外壳可拖拽缩放的方位（WrapWindow 内部使用，公开便于自定义把手）。
 [Flags]
 public enum PetChromeEdge {
  None = 0,
  Left = 1,
  Right = 2,
  Top = 4,
  Bottom = 8,
  TopLeft = Top | Left,
  TopRight = Top | Right,
  BottomLeft = Bottom | Left,
  BottomRight = Bottom | Right
 }

 public static class PetChrome {
  // ---- 配色（图2 风格）：面板底 / 磁贴 / 边框 / 正文 / 副文 ----
  public static readonly Color PanelColor = Color.FromRgb(0xFC, 0xFA, 0xFF);
  public static readonly Color TileColor = Color.FromRgb(0xF3, 0xF0, 0xF7);
  public static readonly Color BorderColor = Color.FromRgb(0xDF, 0xD9, 0xE6);
  public static readonly Color TextColor = Color.FromRgb(0x39, 0x33, 0x42);
  public static readonly Color SubTextColor = Color.FromRgb(0x7D, 0x6A, 0x91);
  public static readonly Color AccentColor = Color.FromRgb(0x7D, 0x6A, 0x91);
  public static readonly Color AccentSoftColor = Color.FromRgb(0xEA, 0xE3, 0xF3);

  public static readonly SolidColorBrush PanelBrush = MakeBrush(PanelColor);
  public static readonly SolidColorBrush TileBrush = MakeBrush(TileColor);
  public static readonly SolidColorBrush BorderBrush = MakeBrush(BorderColor);
  public static readonly SolidColorBrush TextBrush = MakeBrush(TextColor);
  public static readonly SolidColorBrush SubTextBrush = MakeBrush(SubTextColor);
  public static readonly SolidColorBrush AccentBrush = MakeBrush(AccentColor);
  public static readonly SolidColorBrush AccentSoftBrush = MakeBrush(AccentSoftColor);
  public static readonly SolidColorBrush HeaderBrush = MakeBrush(0xF7, 0xF4, 0xFB);
  public static readonly SolidColorBrush TileHoverBrush = MakeBrush(0xED, 0xE8, 0xF4);
  public static readonly SolidColorBrush OnAccentBrush = Brushes.White;

  // 圆角与尺寸常量：改动这里即可整体调整视觉密度。
  public const double FrameCornerRadius = 20;
  public const double ButtonCornerRadius = 8;
  public const double FieldCornerRadius = 7;
  public const double MenuCornerRadius = 12;
  public const double HeaderHeight = 40;
  public const double ResizeGripThickness = 6;
  public const double ResizeGripCorner = 12;

  static ResourceDictionary theme;
  static readonly object themeLock = new object();
  static bool applicationResourcesApplied;

  // 解析后的完整主题字典；键含 typeof(Button) 之类的隐式样式键与 Pet.* 画笔键。
  public static ResourceDictionary Theme {
   get {
    lock(themeLock) {
     if(theme == null) {
      object parsedObject;
      try {
       parsedObject = XamlReader.Parse(XamlSource);
      } catch(Exception error) {
       throw new InvalidOperationException("PetChrome 主题字典解析失败：".Trim() + DescribeException(error), error);
      }
      var parsed = parsedObject as ResourceDictionary;
      if(parsed == null) throw new InvalidOperationException("PetChrome 主题字典解析失败：根节点不是 ResourceDictionary。");
      foreach(object key in parsed.Keys) {
       var brush = parsed[key] as SolidColorBrush;
       if(brush != null && brush.CanFreeze) brush.Freeze();
      }
      theme = parsed;
     }
     return theme;
    }
   }
  }

  // ---- 1. 样式注入 ----
  // 在窗口/菜单构造阶段调用。会覆盖同键旧样式（例如遗留的默认灰样式），重复调用是幂等的。
  public static void ApplyResources(FrameworkElement owner) {
   if(owner == null) return;
   var source = Theme;
   foreach(object key in source.Keys) owner.Resources[key] = source[key];
   // 提示框、下拉、右键菜单等弹出层元素在独立可视树中，需要应用程序级兜底。
   EnsureApplicationResources();
   var control = owner as Control;
   if(control != null && !(owner is Window)) control.Foreground = TextBrush;
   var window = owner as Window;
   if(window != null) {
    window.Foreground = TextBrush;
    // 窗口级字体（Chakra Petch + Noto Sans SC，缺失时回退系统字体）；
    // 与 PetTheme.Apply 重复调用也安全，样式对象可重复写入。
    try { PetFonts.Apply(window); } catch { }
   }
  }

  // 把主题写入 Application.Current.Resources（幂等，只做一次）。
  public static void ApplyApplicationResources() {
   EnsureApplicationResources();
  }

  static void EnsureApplicationResources() {
   if(applicationResourcesApplied) return;
   var app = Application.Current;
   if(app == null) return;
   var source = Theme;
   foreach(object key in source.Keys) app.Resources[key] = source[key];
   applicationResourcesApplied = true;
  }

  // ---- 2. 窗口外壳（圆角 + 标题栏 + 拖动 + 缩放 + 关闭）----
  // 内容构建完成后、window.Show() 之前调用。透明度窗口方案，无需 WindowChrome。
  public static PetChromeShell WrapWindow(Window window) {
   return PetChromeShell.Attach(window, null, true);
  }

  public static PetChromeShell WrapWindow(Window window, string title) {
   return PetChromeShell.Attach(window, title, true);
  }

  public static PetChromeShell WrapWindow(Window window, string title, bool allowResize) {
   return PetChromeShell.Attach(window, title, allowResize);
  }

  public static PetChromeShell WrapWindow(Window window, bool allowResize) {
   return PetChromeShell.Attach(window, null, allowResize);
  }

  // ---- 3. 主题提示框 ----
  // 参数顺序与 MessageBox.Show(owner, messageBoxText, caption, button) 完全一致；
  // 返回值也一致：OK / Cancel（OKCancel 下点取消或按 Esc）/ None（窗口被关闭）。
  // 键盘：Enter = 确定（IsDefault），Esc = 取消（IsCancel）。
  public static MessageBoxResult ShowMessage(Window owner, string message, string title = null, MessageBoxButton button = MessageBoxButton.OK) {
   var dialog = BuildMessageDialog(owner, message, title, button);
   try {
    dialog.ShowDialog();
   } catch {
    // Never treat a failed dialog as user confirmation.
    return MessageBoxResult.Cancel;
   }
   if(dialog.DialogResult == true) return MessageBoxResult.OK;
   if(button == MessageBoxButton.OK) return MessageBoxResult.OK;
   return MessageBoxResult.Cancel;
  }

  // 布尔便捷版（名字与 ShowMessage 区分，避免重载歧义）：确定 true，取消 false。
  public static bool Confirm(Window owner, string message, string title = null) {
   return ShowMessage(owner, message, title, MessageBoxButton.OKCancel) == MessageBoxResult.OK;
  }

  // 供主题测试使用：构造但不显示。
  internal static Window BuildMessageDialog(Window owner, string message, string title, MessageBoxButton button) {
   var dialog = new Window {
    Title = String.IsNullOrEmpty(title) ? "提示" : title,
    Width = 440,
    SizeToContent = SizeToContent.Height,
    ResizeMode = ResizeMode.NoResize,
    ShowInTaskbar = false,
    WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
   };
   if(owner != null) {
    try { dialog.Owner = owner; } catch { }
    dialog.Topmost = owner.Topmost;
   }
   ApplyResources(dialog);

   var panel = new StackPanel { Margin = new Thickness(28, 14, 28, 26) };
   panel.Children.Add(new TextBlock { Text=String.IsNullOrEmpty(title)?"请确认":title, FontSize=21, FontWeight=FontWeights.SemiBold, Foreground=TextBrush, Margin=new Thickness(0,0,0,14) });
   panel.Children.Add(new TextBlock {
    Text = message == null ? String.Empty : message,
    TextWrapping = TextWrapping.Wrap,
    FontSize = 13,
    LineHeight = 22,
    Foreground = TextBrush
   });

   var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
   var ok = new Button { Content = "确定", MinWidth = 76, IsDefault = true };
   ok.SetResourceReference(FrameworkElement.StyleProperty, PrimaryStyleKey);
   ok.Click += delegate { try { dialog.DialogResult = true; } catch { dialog.Close(); } };
   row.Children.Add(ok);

   if(button == MessageBoxButton.OKCancel) {
    var cancel = new Button { Content = "取消", MinWidth = 76, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
    cancel.SetResourceReference(FrameworkElement.StyleProperty, typeof(Button));
    cancel.Click += delegate { try { dialog.DialogResult = false; } catch { dialog.Close(); } };
    row.Children.Add(cancel);
   }

   panel.Children.Add(row);
   dialog.Content = panel;
   WrapWindow(dialog, null, false);
   return dialog;
  }

  // 主按钮样式的资源键（"Pet.PrimaryButton"）。
  public const string PrimaryStyleKey = "Pet.PrimaryButton";

  public static Style PrimaryButtonStyle {
   get { return Theme[PrimaryStyleKey] as Style; }
  }

  static SolidColorBrush MakeBrush(byte r, byte g, byte b) {
   return MakeBrush(Color.FromRgb(r, g, b));
  }

  static SolidColorBrush MakeBrush(Color color) {
   var brush = new SolidColorBrush(color);
   brush.Freeze();
   return brush;
  }

  // ---------------------------------------------------------------- 主题字典
  // 全部属性值使用单引号，避免 C# 逐字字符串转义。
  // 解析异常链 (含行内 XAML 错误详情)，方便定位笔误。
  static string DescribeException(Exception error) {
   var text = new System.Text.StringBuilder();
   for(var current = error; current != null; current = current.InnerException) {
    if(text.Length > 0) text.Append(" <- ");
    text.Append(current.GetType().Name).Append(": ").Append(current.Message);
   }
   return text.ToString();
  }

  // 主题字典文本（static readonly 以便诊断时反射读取）。
  static readonly string XamlSource = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>

 <SolidColorBrush x:Key='Pet.Panel' Color='#FCFAFF'/>
 <SolidColorBrush x:Key='Pet.PanelAlt' Color='#F7F4FB'/>
 <SolidColorBrush x:Key='Pet.Tile' Color='#F3F0F7'/>
 <SolidColorBrush x:Key='Pet.TileHover' Color='#EDE8F4'/>
 <SolidColorBrush x:Key='Pet.TilePressed' Color='#E3DCEF'/>
 <SolidColorBrush x:Key='Pet.Border' Color='#DFD9E6'/>
 <SolidColorBrush x:Key='Pet.BorderStrong' Color='#CEC3DC'/>
 <SolidColorBrush x:Key='Pet.Text' Color='#393342'/>
 <SolidColorBrush x:Key='Pet.SubText' Color='#7D6A91'/>
 <SolidColorBrush x:Key='Pet.HintText' Color='#86798F'/>
 <SolidColorBrush x:Key='Pet.Accent' Color='#7D6A91'/>
 <SolidColorBrush x:Key='Pet.AccentSoft' Color='#EAE3F3'/>
 <SolidColorBrush x:Key='Pet.AccentStrong' Color='#6E6A8F'/>
 <SolidColorBrush x:Key='Pet.OnAccent' Color='#FFFFFF'/>
 <SolidColorBrush x:Key='Pet.DisabledText' Color='#B4AABC'/>
 <SolidColorBrush x:Key='Pet.DisabledFill' Color='#F6F4FA'/>
 <SolidColorBrush x:Key='Pet.Track' Color='#EFECF4'/>
 <SolidColorBrush x:Key='Pet.Thumb' Color='#D6CEE2'/>
 <SolidColorBrush x:Key='Pet.ThumbHover' Color='#BBAECF'/>
 <SolidColorBrush x:Key='Pet.Selection' Color='#E4DCF1'/>

 <!-- 键盘焦点框：虚线过重，这里用 1px 浅紫实线包边，Tab 聚焦可见 -->
 <Style x:Key='Pet.FocusVisual'>
  <Setter Property='Control.Template'>
   <Setter.Value>
    <ControlTemplate>
     <Border Margin='1' CornerRadius='7' BorderThickness='1' BorderBrush='#9A83B4'/>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- 滚动容器不接收按钮禁用时转移的焦点；子控件仍可 Tab 导航。 -->
 <Style TargetType='{x:Type ScrollViewer}'>
  <Setter Property='Focusable' Value='False'/>
  <Setter Property='IsTabStop' Value='False'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
 </Style>

 <!-- 尺寸滑杆：保留键盘焦点提示，不使用系统虚线样式。 -->
 <Style TargetType='{x:Type Slider}'>
  <Setter Property='FocusVisualStyle' Value='{StaticResource Pet.FocusVisual}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type Slider}'>
     <Grid Margin='9,0' Background='Transparent'>
      <Border Height='5' CornerRadius='2.5' Background='{StaticResource Pet.Track}' VerticalAlignment='Center'/>
      <Track x:Name='PART_Track'>
       <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
       <Track.Thumb><Thumb Width='18' Height='18' Focusable='False'><Thumb.Template><ControlTemplate TargetType='Thumb'><Border x:Name='Knob' CornerRadius='9' Background='{StaticResource Pet.Accent}' BorderBrush='White' BorderThickness='2'/><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Knob' Property='Background' Value='{StaticResource Pet.AccentStrong}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
       <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
      </Track>
     </Grid>
     <ControlTemplate.Triggers><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- 滚动条零件 -->
 <Style x:Key='Pet.ScrollThumb' TargetType='{x:Type Thumb}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='IsTabStop' Value='False'/>
  <Setter Property='Focusable' Value='False'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type Thumb}'>
     <Border x:Name='T' CornerRadius='4' Margin='2' Background='{StaticResource Pet.Thumb}'/>
     <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='T' Property='Background' Value='{StaticResource Pet.ThumbHover}'/>
      </Trigger>
      <Trigger Property='IsDragging' Value='True'>
       <Setter TargetName='T' Property='Background' Value='{StaticResource Pet.Accent}'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <Style x:Key='Pet.ScrollPage' TargetType='{x:Type RepeatButton}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Focusable' Value='False'/>
  <Setter Property='IsTabStop' Value='False'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type RepeatButton}'>
     <Border Background='Transparent'/>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- ScrollBar：细窄紫色滑块，无系统灰色箭头。同时提供带键版本，
      供 TextBox/ComboBox 模板内部（模板作用域）引用，避免退回系统灰滚动条 -->
 <Style x:Key='Pet.ScrollBarStyle' TargetType='{x:Type ScrollBar}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type ScrollBar}'>
     <Grid x:Name='Root' Background='{TemplateBinding Background}' SnapsToDevicePixels='True'>
      <Track x:Name='PART_Track' IsDirectionReversed='True' Focusable='False' Orientation='{TemplateBinding Orientation}'>
       <Track.DecreaseRepeatButton>
        <RepeatButton x:Name='Decrease' Style='{StaticResource Pet.ScrollPage}' Command='{x:Static ScrollBar.PageUpCommand}' CommandTarget='{Binding RelativeSource={RelativeSource TemplatedParent}}'/>
       </Track.DecreaseRepeatButton>
       <Track.Thumb>
        <Thumb x:Name='Thumb' Style='{StaticResource Pet.ScrollThumb}'/>
       </Track.Thumb>
       <Track.IncreaseRepeatButton>
        <RepeatButton x:Name='Increase' Style='{StaticResource Pet.ScrollPage}' Command='{x:Static ScrollBar.PageDownCommand}' CommandTarget='{Binding RelativeSource={RelativeSource TemplatedParent}}'/>
       </Track.IncreaseRepeatButton>
      </Track>
     </Grid>
     <ControlTemplate.Triggers>
      <Trigger Property='Orientation' Value='Vertical'>
       <Setter TargetName='Root' Property='Width' Value='10'/>
       <Setter TargetName='Thumb' Property='MinHeight' Value='24'/>
      </Trigger>
      <Trigger Property='Orientation' Value='Horizontal'>
       <Setter TargetName='Root' Property='Height' Value='10'/>
       <Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/>
       <Setter TargetName='Thumb' Property='MinWidth' Value='24'/>
       <Setter TargetName='Decrease' Property='Command' Value='{x:Static ScrollBar.PageLeftCommand}'/>
       <Setter TargetName='Increase' Property='Command' Value='{x:Static ScrollBar.PageRightCommand}'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <Style TargetType='{x:Type ScrollBar}' BasedOn='{StaticResource Pet.ScrollBarStyle}'/>

 <Style TargetType='{x:Type Button}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Tile}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='12,6,12,6'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='HorizontalContentAlignment' Value='Center'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{StaticResource Pet.FocusVisual}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type Button}'>
     <Border x:Name='Bd' CornerRadius='8' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}'
             BorderBrush='{TemplateBinding BorderBrush}'
             BorderThickness='{TemplateBinding BorderThickness}'>
      <ContentPresenter x:Name='Cp' RecognizesAccessKey='True'
                        Margin='{TemplateBinding Padding}'
                        HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'
                        VerticalAlignment='{TemplateBinding VerticalContentAlignment}'
                        SnapsToDevicePixels='True'/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.TileHover}'/>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.BorderStrong}'/>
      </Trigger>
      <Trigger Property='IsPressed' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.TilePressed}'/>
      </Trigger>
      <Trigger Property='IsKeyboardFocused' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.DisabledFill}'/>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
       <Setter Property='Cursor' Value='Arrow'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- 主按钮（确定/主要动作） -->
 <Style x:Key='Pet.PrimaryButton' TargetType='{x:Type Button}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Accent}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.OnAccent}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='12,6,12,6'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='HorizontalContentAlignment' Value='Center'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{StaticResource Pet.FocusVisual}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type Button}'>
     <Border x:Name='Bd' CornerRadius='8' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}'
             BorderBrush='{TemplateBinding BorderBrush}'
             BorderThickness='{TemplateBinding BorderThickness}'>
      <ContentPresenter Margin='{TemplateBinding Padding}' RecognizesAccessKey='True'
                        HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'
                        VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.AccentStrong}'/>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.AccentStrong}'/>
      </Trigger>
      <Trigger Property='IsPressed' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='#5E5A7C'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.DisabledFill}'/>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
       <Setter Property='Cursor' Value='Arrow'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- TextBox -->
 <Style TargetType='{x:Type TextBox}'>
  <Setter Property='ContextMenu'><Setter.Value><ContextMenu>
   <MenuItem Header='撤销' Command='ApplicationCommands.Undo' CommandTarget='{Binding PlacementTarget, RelativeSource={RelativeSource AncestorType={x:Type ContextMenu}}}'/><Separator/>
   <MenuItem Header='剪切' Command='ApplicationCommands.Cut' CommandTarget='{Binding PlacementTarget, RelativeSource={RelativeSource AncestorType={x:Type ContextMenu}}}'/><MenuItem Header='复制' Command='ApplicationCommands.Copy' CommandTarget='{Binding PlacementTarget, RelativeSource={RelativeSource AncestorType={x:Type ContextMenu}}}'/><MenuItem Header='粘贴' Command='ApplicationCommands.Paste' CommandTarget='{Binding PlacementTarget, RelativeSource={RelativeSource AncestorType={x:Type ContextMenu}}}'/><Separator/><MenuItem Header='全选' Command='ApplicationCommands.SelectAll' CommandTarget='{Binding PlacementTarget, RelativeSource={RelativeSource AncestorType={x:Type ContextMenu}}}'/>
  </ContextMenu></Setter.Value></Setter>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Panel}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='8,5,8,5'/>
  <Setter Property='CaretBrush' Value='{StaticResource Pet.Accent}'/>
  <Setter Property='SelectionBrush' Value='{StaticResource Pet.Selection}'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type TextBox}'>
     <ControlTemplate.Resources>
      <Style TargetType='{x:Type ScrollBar}' BasedOn='{StaticResource Pet.ScrollBarStyle}'/>
     </ControlTemplate.Resources>
     <Border x:Name='Bd' CornerRadius='7' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}'
             BorderBrush='{TemplateBinding BorderBrush}'
             BorderThickness='{TemplateBinding BorderThickness}'>
      <ScrollViewer x:Name='PART_ContentHost' Focusable='False'
                    Margin='{TemplateBinding Padding}'
                    SnapsToDevicePixels='True'
                    HorizontalScrollBarVisibility='{Binding HorizontalScrollBarVisibility, RelativeSource={RelativeSource TemplatedParent}}'
                    VerticalScrollBarVisibility='{Binding VerticalScrollBarVisibility, RelativeSource={RelativeSource TemplatedParent}}'/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.BorderStrong}'/>
      </Trigger>
      <Trigger Property='IsKeyboardFocusWithin' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.DisabledFill}'/>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- PasswordBox：同样隐藏明文，仅模板换肤 -->
 <Style TargetType='{x:Type PasswordBox}'>
  <Setter Property='ContextMenu'><Setter.Value><ContextMenu><MenuItem Header='粘贴' Command='ApplicationCommands.Paste' CommandTarget='{Binding PlacementTarget, RelativeSource={RelativeSource AncestorType={x:Type ContextMenu}}}'/><MenuItem Header='全选' Command='ApplicationCommands.SelectAll' CommandTarget='{Binding PlacementTarget, RelativeSource={RelativeSource AncestorType={x:Type ContextMenu}}}'/></ContextMenu></Setter.Value></Setter>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Panel}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='8,5,8,5'/>
  <Setter Property='CaretBrush' Value='{StaticResource Pet.Accent}'/>
  <Setter Property='SelectionBrush' Value='{StaticResource Pet.Selection}'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type PasswordBox}'>
     <ControlTemplate.Resources>
      <Style TargetType='{x:Type ScrollBar}' BasedOn='{StaticResource Pet.ScrollBarStyle}'/>
     </ControlTemplate.Resources>
     <Border x:Name='Bd' CornerRadius='7' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}'
             BorderBrush='{TemplateBinding BorderBrush}'
             BorderThickness='{TemplateBinding BorderThickness}'>
      <ScrollViewer x:Name='PART_ContentHost' Focusable='False'
                    Margin='{TemplateBinding Padding}'
                    SnapsToDevicePixels='True'/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.BorderStrong}'/>
      </Trigger>
      <Trigger Property='IsKeyboardFocusWithin' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.DisabledFill}'/>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <Style x:Key='Pet.Switch' TargetType='{x:Type CheckBox}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{StaticResource Pet.FocusVisual}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type CheckBox}'>
   <Border x:Name='Track' Width='38' Height='22' CornerRadius='11' Background='#DED7E8' BorderBrush='Transparent' BorderThickness='1'><Ellipse x:Name='Knob' Width='16' Height='16' Fill='White' HorizontalAlignment='Left' Margin='2'/></Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsChecked' Value='True'><Setter TargetName='Track' Property='Background' Value='#8C75AD'/><Setter TargetName='Knob' Property='HorizontalAlignment' Value='Right'/></Trigger>
    <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Track' Property='BorderBrush' Value='#625077'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/><Setter Property='Cursor' Value='Arrow'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <!-- CheckBox：16px 圆角方框，支持选中/未选/三态与禁用 -->
 <Style TargetType='{x:Type CheckBox}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='Padding' Value='0'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{StaticResource Pet.FocusVisual}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type CheckBox}'>
     <Grid Background='Transparent' SnapsToDevicePixels='True'>
      <Grid.ColumnDefinitions>
       <ColumnDefinition Width='Auto'/>
       <ColumnDefinition Width='*'/>
      </Grid.ColumnDefinitions>
      <Grid Grid.Column='0' Width='16' Height='16' VerticalAlignment='Center'>
       <Border x:Name='Box' CornerRadius='5' BorderThickness='1'
               Background='{StaticResource Pet.Panel}'
               BorderBrush='{StaticResource Pet.BorderStrong}'/>
       <Path x:Name='Check' Data='M 3.6,8 L 6.4,10.8 L 12.4,4.4' Stroke='{StaticResource Pet.OnAccent}'
             StrokeThickness='1.9' StrokeStartLineCap='Round' StrokeEndLineCap='Round'
             Visibility='Collapsed' HorizontalAlignment='Center' VerticalAlignment='Center'/>
       <Border x:Name='Dash' Width='8' Height='2' CornerRadius='1'
               Background='{StaticResource Pet.OnAccent}' Visibility='Collapsed'
               HorizontalAlignment='Center' VerticalAlignment='Center'/>
      </Grid>
      <ContentPresenter x:Name='Content' Grid.Column='1' Margin='7,0,0,0' RecognizesAccessKey='True'
                        VerticalAlignment='{TemplateBinding VerticalContentAlignment}'
                        HorizontalAlignment='Left'/>
     </Grid>
     <ControlTemplate.Triggers>
      <Trigger Property='IsChecked' Value='True'>
       <Setter TargetName='Box' Property='Background' Value='{StaticResource Pet.Accent}'/>
       <Setter TargetName='Box' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
       <Setter TargetName='Check' Property='Visibility' Value='Visible'/>
      </Trigger>
      <Trigger Property='IsChecked' Value='{x:Null}'>
       <Setter TargetName='Box' Property='Background' Value='{StaticResource Pet.Accent}'/>
       <Setter TargetName='Box' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
       <Setter TargetName='Dash' Property='Visibility' Value='Visible'/>
      </Trigger>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Box' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
      </Trigger>
      <Trigger Property='IsKeyboardFocused' Value='True'>
       <Setter TargetName='Box' Property='BorderBrush' Value='{StaticResource Pet.AccentStrong}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
       <Setter Property='Cursor' Value='Arrow'/>
       <Setter TargetName='Box' Property='Background' Value='{StaticResource Pet.DisabledFill}'/>
       <Setter TargetName='Box' Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
       <Setter TargetName='Check' Property='Stroke' Value='{StaticResource Pet.DisabledText}'/>
       <Setter TargetName='Dash' Property='Background' Value='{StaticResource Pet.DisabledText}'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- ComboBoxItem -->
 <Style TargetType='{x:Type ComboBoxItem}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='Padding' Value='9,5,9,5'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='HorizontalContentAlignment' Value='Left'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type ComboBoxItem}'>
     <Border x:Name='Bd' CornerRadius='6' Margin='1,1,1,1' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}' BorderThickness='0'>
      <ContentPresenter Margin='{TemplateBinding Padding}' RecognizesAccessKey='True'
                        HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'
                        VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property='IsSelected' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.Selection}'/>
      </Trigger>
      <Trigger Property='IsHighlighted' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.AccentSoft}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- ComboBox -->
 <Style TargetType='{x:Type ComboBox}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Panel}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='9,4,4,4'/>
  <Setter Property='MinHeight' Value='28'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Disabled'/>
  <Setter Property='FocusVisualStyle' Value='{StaticResource Pet.FocusVisual}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type ComboBox}'>
     <ControlTemplate.Resources>
      <Style TargetType='{x:Type ScrollBar}' BasedOn='{StaticResource Pet.ScrollBarStyle}'/>
     </ControlTemplate.Resources>
     <Grid SnapsToDevicePixels='True'>
      <Border x:Name='Bd' CornerRadius='7'
              Background='{TemplateBinding Background}'
              BorderBrush='{TemplateBinding BorderBrush}'
              BorderThickness='{TemplateBinding BorderThickness}'/>
      <Grid Margin='1'>
       <Grid.ColumnDefinitions>
        <ColumnDefinition Width='*'/>
        <ColumnDefinition Width='18'/>
       </Grid.ColumnDefinitions>
       <ContentPresenter x:Name='ContentSite' Grid.Column='0' IsHitTestVisible='False'
                         Content='{TemplateBinding SelectionBoxItem}'
                         ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'
                         ContentStringFormat='{TemplateBinding SelectionBoxItemStringFormat}'
                         Margin='{TemplateBinding Padding}'
                         VerticalAlignment='Center' HorizontalAlignment='Left'/>
       <TextBox x:Name='PART_EditableTextBox' Grid.Column='0' Visibility='Collapsed'
                IsReadOnly='{TemplateBinding IsReadOnly}' Background='Transparent' BorderThickness='0'
                Margin='{TemplateBinding Padding}' VerticalContentAlignment='Center'/>
       <!-- 未选中时显示占位文字：置 ComboBox.Tag 可自定义，缺省为“请选择” -->
       <TextBlock x:Name='Placeholder' Grid.Column='0' Visibility='Collapsed' IsHitTestVisible='False'
                  Margin='{TemplateBinding Padding}' VerticalAlignment='Center'
                  Foreground='{StaticResource Pet.HintText}'
                  Text='{Binding Tag, RelativeSource={RelativeSource TemplatedParent}, TargetNullValue=请选择, FallbackValue=请选择}'/>
       <Path x:Name='Arrow' Grid.Column='1' Data='M 0,0 L 4,4 L 8,0'
             Stroke='{StaticResource Pet.SubText}' StrokeThickness='1.6'
             StrokeStartLineCap='Round' StrokeEndLineCap='Round'
             HorizontalAlignment='Center' VerticalAlignment='Center'/>
       <ToggleButton x:Name='Toggle' Grid.ColumnSpan='2' Focusable='False' ClickMode='Press'
                     IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
        <ToggleButton.Template>
         <ControlTemplate TargetType='{x:Type ToggleButton}'>
          <Border Background='Transparent'/>
         </ControlTemplate>
        </ToggleButton.Template>
       </ToggleButton>
      </Grid>
      <Popup x:Name='PART_Popup' Placement='Bottom' AllowsTransparency='True' Focusable='False'
             PopupAnimation='None' IsOpen='{TemplateBinding IsDropDownOpen}'>
       <Border Background='{StaticResource Pet.Panel}' BorderBrush='{StaticResource Pet.Border}'
               BorderThickness='1' CornerRadius='8' Padding='2' Margin='0,3,0,0'
               MinWidth='{TemplateBinding ActualWidth}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>
        <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' SnapsToDevicePixels='True'>
         <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
        </ScrollViewer>
       </Border>
      </Popup>
     </Grid>
     <ControlTemplate.Triggers>
      <Trigger Property='IsEditable' Value='True'>
       <Setter TargetName='PART_EditableTextBox' Property='Visibility' Value='Visible'/>
       <Setter TargetName='ContentSite' Property='Visibility' Value='Hidden'/>
       <Setter TargetName='Placeholder' Property='Visibility' Value='Collapsed'/>
      </Trigger>
      <Trigger Property='SelectedIndex' Value='-1'>
       <Setter TargetName='Placeholder' Property='Visibility' Value='Visible'/>
      </Trigger>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.BorderStrong}'/>
      </Trigger>
      <Trigger Property='IsKeyboardFocusWithin' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.DisabledFill}'/>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
       <Setter Property='Cursor' Value='Arrow'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- 菜单容器 -->
 <Style TargetType='{x:Type Menu}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type Menu}'>
     <Border Background='{TemplateBinding Background}' Padding='2'>
      <ItemsPresenter/>
     </Border>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- ContextMenu -->
 <Style TargetType='{x:Type ContextMenu}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Panel}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='4'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type ContextMenu}'>
     <Border CornerRadius='12' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}'
             BorderBrush='{TemplateBinding BorderBrush}'
             BorderThickness='{TemplateBinding BorderThickness}'
             Padding='{TemplateBinding Padding}'>
      <DockPanel>
       <StackPanel x:Name='MenuHeading' DockPanel.Dock='Top' Margin='12,10,12,12'>
        <TextBlock Text='{TemplateBinding Tag}' FontSize='14' FontWeight='SemiBold'/>
        <TextBlock Text='桌面上的轻量陪伴' Foreground='{StaticResource Pet.HintText}' FontSize='10' Margin='0,4,0,0'/>
       </StackPanel>
       <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/>
      </DockPanel>
     </Border>
     <ControlTemplate.Triggers><Trigger Property='Tag' Value='{x:Null}'><Setter TargetName='MenuHeading' Property='Visibility' Value='Collapsed'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- MenuItem：含子菜单箭头、勾选、快捷键列 -->
 <Style TargetType='{x:Type MenuItem}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='Padding' Value='10,6,12,6'/>
  <Setter Property='MinHeight' Value='28'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type MenuItem}'>
     <Grid SnapsToDevicePixels='True'>
      <Border x:Name='Bd' CornerRadius='8' Background='{TemplateBinding Background}' SnapsToDevicePixels='True'>
       <Grid Margin='2'>
        <Grid.ColumnDefinitions>
         <ColumnDefinition Width='22'/>
         <ColumnDefinition Width='*'/>
         <ColumnDefinition Width='Auto'/>
         <ColumnDefinition Width='14'/>
        </Grid.ColumnDefinitions>
        <ContentPresenter x:Name='IconSite' Grid.Column='0' ContentSource='Icon'
                          HorizontalAlignment='Center' VerticalAlignment='Center'/>
        <Path x:Name='Check' Grid.Column='0' Data='M 1,5 L 3.8,7.8 L 9,1.6'
              Stroke='{StaticResource Pet.AccentStrong}' StrokeThickness='1.7'
              StrokeStartLineCap='Round' StrokeEndLineCap='Round'
              Visibility='Collapsed' HorizontalAlignment='Center' VerticalAlignment='Center'/>
        <ContentPresenter x:Name='Header' Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True'
                          Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/>
        <TextBlock x:Name='Gesture' Grid.Column='2' Margin='18,0,0,0'
                   Text='{TemplateBinding InputGestureText}'
                   Foreground='{StaticResource Pet.HintText}' VerticalAlignment='Center'/>
        <Path x:Name='SubArrow' Grid.Column='3' Data='M 0,0 L 4,4 L 0,8'
              Stroke='{StaticResource Pet.SubText}' StrokeThickness='1.4'
              StrokeStartLineCap='Round' StrokeEndLineCap='Round'
              Visibility='Collapsed' HorizontalAlignment='Center' VerticalAlignment='Center'/>
       </Grid>
      </Border>
      <Popup x:Name='PART_Popup' Placement='Bottom' AllowsTransparency='True' Focusable='False'
             PopupAnimation='None' IsOpen='{TemplateBinding IsSubmenuOpen}'>
       <Border Background='{StaticResource Pet.Panel}' BorderBrush='{StaticResource Pet.Border}'
               BorderThickness='1' CornerRadius='12' Padding='4' Margin='0,2,8,8' MinWidth='160'>
        <StackPanel>
         <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/>
        </StackPanel>
       </Border>
      </Popup>
     </Grid>
     <ControlTemplate.Triggers>
      <Trigger Property='Role' Value='TopLevelHeader'>
       <Setter TargetName='SubArrow' Property='Visibility' Value='Collapsed'/>
      </Trigger>
      <Trigger Property='Role' Value='SubmenuHeader'>
       <Setter TargetName='SubArrow' Property='Visibility' Value='Visible'/>
       <Setter TargetName='PART_Popup' Property='Placement' Value='Right'/>
      </Trigger>
      <Trigger Property='IsChecked' Value='True'>
       <Setter TargetName='Check' Property='Visibility' Value='Visible'/>
       <Setter TargetName='IconSite' Property='Visibility' Value='Collapsed'/>
      </Trigger>
      <Trigger Property='IsHighlighted' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.AccentSoft}'/>
      </Trigger>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.AccentSoft}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
       <Setter TargetName='Gesture' Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
       <Setter TargetName='Bd' Property='Background' Value='Transparent'/>
       <Setter Property='Cursor' Value='Arrow'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- 分隔线 -->
 <Style TargetType='{x:Type Separator}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Border}'/>
  <Setter Property='Margin' Value='6,4,6,4'/>
  <Setter Property='Focusable' Value='False'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type Separator}'>
     <Border Height='1' Background='{TemplateBinding Background}' SnapsToDevicePixels='True'/>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- ToolTip -->
 <Style TargetType='{x:Type ToolTip}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Panel}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='9,6,9,6'/>
  <Setter Property='FontSize' Value='11.5'/>
  <Setter Property='HasDropShadow' Value='False'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type ToolTip}'>
     <Border CornerRadius='8' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}'
             BorderBrush='{TemplateBinding BorderBrush}'
             BorderThickness='{TemplateBinding BorderThickness}'
             Padding='{TemplateBinding Padding}'>
      <ContentPresenter/>
     </Border>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- TabItem -->
 <Style TargetType='{x:Type TabItem}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.SubText}'/>
  <Setter Property='BorderBrush' Value='Transparent'/>
  <Setter Property='Padding' Value='12,5,12,5'/>
  <Setter Property='Margin' Value='0,0,4,0'/>
  <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
  <Setter Property='VerticalContentAlignment' Value='Stretch'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='FocusVisualStyle' Value='{StaticResource Pet.FocusVisual}'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type TabItem}'>
     <Border x:Name='Bd' CornerRadius='9' SnapsToDevicePixels='True'
             Background='{TemplateBinding Background}'
             BorderBrush='{TemplateBinding BorderBrush}'
             BorderThickness='1'
             Padding='{TemplateBinding Padding}'>
      <ContentPresenter x:Name='HeaderSite' ContentSource='Header' RecognizesAccessKey='True'
                        HorizontalAlignment='Center' VerticalAlignment='Center'/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.AccentSoft}'/>
      </Trigger>
      <Trigger Property='IsSelected' Value='True'>
       <Setter TargetName='Bd' Property='Background' Value='{StaticResource Pet.Panel}'/>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
       <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
       <Setter Property='FontWeight' Value='SemiBold'/>
      </Trigger>
      <Trigger Property='IsKeyboardFocused' Value='True'>
       <Setter TargetName='Bd' Property='BorderBrush' Value='{StaticResource Pet.Accent}'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
       <Setter Property='Foreground' Value='{StaticResource Pet.DisabledText}'/>
       <Setter Property='Cursor' Value='Arrow'/>
      </Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

 <!-- TabControl -->
 <Style TargetType='{x:Type TabControl}'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Background' Value='{StaticResource Pet.Panel}'/>
  <Setter Property='Foreground' Value='{StaticResource Pet.Text}'/>
  <Setter Property='BorderBrush' Value='{StaticResource Pet.Border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='0'/>
  <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
  <Setter Property='VerticalContentAlignment' Value='Stretch'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Template'>
   <Setter.Value>
    <ControlTemplate TargetType='{x:Type TabControl}'>
     <Grid ClipToBounds='False' SnapsToDevicePixels='True'>
      <Grid.RowDefinitions>
       <RowDefinition Height='Auto'/>
       <RowDefinition Height='*'/>
      </Grid.RowDefinitions>
      <Border Grid.Row='0' Background='{StaticResource Pet.PanelAlt}'
              CornerRadius='12' Padding='5' Margin='0,0,0,16' HorizontalAlignment='Left'>
       <TabPanel IsItemsHost='True' KeyboardNavigation.TabIndex='1' Panel.ZIndex='1'/>
      </Border>
      <Border Grid.Row='1' Background='{TemplateBinding Background}'
              BorderBrush='{TemplateBinding BorderBrush}'
              BorderThickness='{TemplateBinding BorderThickness}'
              CornerRadius='16' Padding='{TemplateBinding Padding}'>
       <ContentPresenter x:Name='PART_SelectedContentHost' ContentSource='SelectedContent' SnapsToDevicePixels='True'
                         HorizontalAlignment='Stretch' VerticalAlignment='Stretch'/>
      </Border>
     </Grid>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
 </Style>

</ResourceDictionary>";
 }

 // 圆角窗口外壳。WrapWindow 返回该对象，可进一步取用标题/内容区/按钮。
 public sealed class PetChromeShell {
  internal PetChromeShell() { }

  public Window Window { get; private set; }
  public Grid Root { get; private set; }
  public Border Frame { get; private set; }
  public Grid Header { get; private set; }
  public Grid ContentHost { get; private set; }
  public TextBlock TitleText { get; private set; }
  public Button CloseButton { get; private set; }
  public Button MinimizeButton { get; private set; }
  public bool AllowResize { get; private set; }

  internal static PetChromeShell Attach(Window window, string title, bool allowResize) {
   if(window == null) throw new ArgumentNullException("window");
   var shell = new PetChromeShell();
   shell.Window = window;
   shell.AllowResize = allowResize;
   if(!String.IsNullOrEmpty(title)) window.Title = title;

   object original = window.Content;
   var originalElement = original as UIElement;
   window.Content = null;

   window.WindowStyle = WindowStyle.None;
   window.AllowsTransparency = true;
   window.Background = Brushes.Transparent;
   window.ResizeMode = allowResize ? ResizeMode.CanResize : ResizeMode.NoResize;
   if(allowResize) {
    if(Double.IsNaN(window.MinWidth) || window.MinWidth < 280) window.MinWidth = 280;
    if(Double.IsNaN(window.MinHeight) || window.MinHeight < 180) window.MinHeight = 180;
   }

   PetChrome.ApplyResources(window);

   var root = new Grid { SnapsToDevicePixels = true };
   var frame = new Border {
    CornerRadius = new CornerRadius(PetChrome.FrameCornerRadius),
    Background = PetChrome.PanelBrush,
    BorderBrush = PetChrome.BorderBrush,
    BorderThickness = new Thickness(1),
    SnapsToDevicePixels = true,
    ClipToBounds = false
   };
   var inner = new Grid();
   inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
   inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
   frame.Child = inner;

   var header = new Border {
    Background = PetChrome.HeaderBrush,
    BorderBrush = PetChrome.BorderBrush,
    BorderThickness = new Thickness(0),
    CornerRadius = new CornerRadius(PetChrome.FrameCornerRadius - 1, PetChrome.FrameCornerRadius - 1, 0, 0),
    Padding = new Thickness(20, 10, 12, 10),
    MinHeight = PetChrome.HeaderHeight,
    Cursor = Cursors.Arrow
   };
   var headerGrid = new Grid();
   headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
   headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
   headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

   var titleText = new TextBlock {
    Text = window.Title ?? String.Empty,
    FontSize = 13,
    FontWeight = FontWeights.SemiBold,
    Foreground = PetChrome.TextBrush,
    VerticalAlignment = VerticalAlignment.Center,
    TextTrimming = TextTrimming.CharacterEllipsis
   };
   Grid.SetColumn(titleText, 0);
   headerGrid.Children.Add(titleText);

   var minimize = ChromeButton("\u2013", "最小化");
   // ShowInTaskbar=false 的窗口一旦最小化就很难恢复，因此只在任务栏窗口上提供最小化。
   minimize.Visibility = allowResize && window.ShowInTaskbar ? Visibility.Visible : Visibility.Collapsed;
   minimize.Click += delegate {
    try { window.WindowState = WindowState.Minimized; } catch { }
   };
   Grid.SetColumn(minimize, 1);
   headerGrid.Children.Add(minimize);

   var close = ChromeButton("\u2715", "关闭");
   close.Click += delegate {
    try { window.Close(); } catch { }
   };
   Grid.SetColumn(close, 2);
   headerGrid.Children.Add(close);

   header.Child = headerGrid;
   header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
    if(e.ButtonState != MouseButtonState.Pressed) return;
    try { window.DragMove(); } catch { }
    e.Handled = true;
   };

   Grid.SetRow(header, 0);
   inner.Children.Add(header);

   var contentHost = new Grid { SnapsToDevicePixels = true };
   if(originalElement != null) contentHost.Children.Add(originalElement);
   else if(original != null) contentHost.Children.Add(new ContentPresenter { Content = original });
   Grid.SetRow(contentHost, 1);
   inner.Children.Add(contentHost);

   root.Children.Add(frame);
   if(allowResize) AddResizeGrips(root, window);
   window.Content = root;

   window.Loaded += delegate { titleText.Text = window.Title ?? String.Empty; };

   shell.Root = root;
   shell.Frame = frame;
   shell.Header = headerGrid;
   shell.ContentHost = contentHost;
   shell.TitleText = titleText;
   shell.CloseButton = close;
   shell.MinimizeButton = minimize;
   return shell;
  }

  // 标题栏按钮：透明底、主题化悬停、不占 Tab 焦点（内容区的按钮仍是 Tab 顺序）。
  static Button ChromeButton(string glyph, string tip) {
   var button = new Button {
    Content = glyph,
    Width = 30,
    Height = 22,
    Padding = new Thickness(0),
    FontSize = 11,
    Background = Brushes.Transparent,
    BorderThickness = new Thickness(0),
    Foreground = PetChrome.SubTextBrush,
    Focusable = false,
    IsTabStop = false,
    ToolTip = tip,
    Cursor = Cursors.Hand,
    HorizontalContentAlignment = HorizontalAlignment.Center,
    VerticalContentAlignment = VerticalAlignment.Center
   };
   button.SetResourceReference(FrameworkElement.StyleProperty, typeof(Button));
   return button;
  }

  static void AddResizeGrips(Grid root, Window window) {
   AddGrip(root, window, PetChromeEdge.Left);
   AddGrip(root, window, PetChromeEdge.Right);
   AddGrip(root, window, PetChromeEdge.Top);
   AddGrip(root, window, PetChromeEdge.Bottom);
   AddGrip(root, window, PetChromeEdge.TopLeft);
   AddGrip(root, window, PetChromeEdge.TopRight);
   AddGrip(root, window, PetChromeEdge.BottomLeft);
   AddGrip(root, window, PetChromeEdge.BottomRight);
  }

  static void AddGrip(Grid root, Window window, PetChromeEdge edge) {
   double thin = PetChrome.ResizeGripThickness;
   double corner = PetChrome.ResizeGripCorner;
   var grip = new Border { Background = Brushes.Transparent, SnapsToDevicePixels = true };
   bool left = Has(edge, PetChromeEdge.Left), right = Has(edge, PetChromeEdge.Right);
   bool top = Has(edge, PetChromeEdge.Top), bottom = Has(edge, PetChromeEdge.Bottom);
   bool cornerBoth = (left || right) && (top || bottom);

   if(cornerBoth) {
    grip.Width = corner;
    grip.Height = corner;
   } else if(left || right) {
    grip.Width = thin;
    grip.Margin = new Thickness(0, corner, 0, corner);
   } else {
    grip.Height = thin;
    grip.Margin = new Thickness(corner, 0, corner, 0);
   }
   grip.HorizontalAlignment = left ? HorizontalAlignment.Left : right ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
   grip.VerticalAlignment = top ? VerticalAlignment.Top : bottom ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
   grip.Cursor = CornerCursor(edge);
   AttachResize(grip, window, edge);
   root.Children.Add(grip);
  }

  static Cursor CornerCursor(PetChromeEdge edge) {
   bool left = Has(edge, PetChromeEdge.Left), right = Has(edge, PetChromeEdge.Right);
   bool top = Has(edge, PetChromeEdge.Top), bottom = Has(edge, PetChromeEdge.Bottom);
   if((left && top) || (right && bottom)) return Cursors.SizeNWSE;
   if((right && top) || (left && bottom)) return Cursors.SizeNESW;
   if(left || right) return Cursors.SizeWE;
   return Cursors.SizeNS;
  }

  static bool Has(PetChromeEdge value, PetChromeEdge flag) {
   return (value & flag) == flag;
  }

  // 屏幕坐标（物理像素）→ WPF 逻辑单位（DIP）的缩放系数，高 DPI 下缩放量才不会失真。
  static double ScaleX(Window window) {
   var source = PresentationSource.FromVisual(window);
   if(source == null || source.CompositionTarget == null) return 1.0;
   double scale = source.CompositionTarget.TransformToDevice.M11;
   return scale > 0 ? scale : 1.0;
  }

  static double ScaleY(Window window) {
   var source = PresentationSource.FromVisual(window);
   if(source == null || source.CompositionTarget == null) return 1.0;
   double scale = source.CompositionTarget.TransformToDevice.M22;
   return scale > 0 ? scale : 1.0;
  }

  // 手工缩放手柄：透明窗口下不使用 WindowChrome，仍可四边四角拖拽改变大小。
  static void AttachResize(Border grip, Window window, PetChromeEdge edge) {
   bool dragging = false;
   Point origin = new Point(0, 0);
   double startLeft = 0, startTop = 0, startWidth = 0, startHeight = 0;
   bool left = Has(edge, PetChromeEdge.Left), right = Has(edge, PetChromeEdge.Right);
   bool top = Has(edge, PetChromeEdge.Top), bottom = Has(edge, PetChromeEdge.Bottom);

   grip.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
    if(e.ButtonState != MouseButtonState.Pressed) return;
    dragging = true;
    origin = grip.PointToScreen(e.GetPosition(grip));
    startLeft = window.Left;
    startTop = window.Top;
    startWidth = Double.IsNaN(window.Width) ? window.ActualWidth : window.Width;
    startHeight = Double.IsNaN(window.Height) ? window.ActualHeight : window.Height;
    grip.CaptureMouse();
    e.Handled = true;
   };

   grip.MouseMove += delegate(object sender, MouseEventArgs e) {
    if(!dragging) return;
    Point current = grip.PointToScreen(e.GetPosition(grip));
    // PointToScreen 为物理像素，除以 DPI 缩放得到逻辑单位后才可与 Left/Width 相加。
    double dx = (current.X - origin.X) / ScaleX(window);
    double dy = (current.Y - origin.Y) / ScaleY(window);
    double minWidth = window.MinWidth > 0 ? window.MinWidth : 280;
    double minHeight = window.MinHeight > 0 ? window.MinHeight : 180;
    try {
     if(left) {
      double width = Math.Max(minWidth, startWidth - dx);
      window.Left = startLeft + (startWidth - width);
      window.Width = width;
     } else if(right) {
      window.Width = Math.Max(minWidth, startWidth + dx);
     }
     if(top) {
      double height = Math.Max(minHeight, startHeight - dy);
      window.Top = startTop + (startHeight - height);
      window.Height = height;
     } else if(bottom) {
      window.Height = Math.Max(minHeight, startHeight + dy);
     }
    } catch { dragging = false; }
    e.Handled = true;
   };

   grip.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
    if(!dragging) return;
    dragging = false;
    grip.ReleaseMouseCapture();
    e.Handled = true;
   };

   grip.LostMouseCapture += delegate { dragging = false; };
  }
 }
}
