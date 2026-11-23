using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using QuotaPet;

// 统一浅紫主题隔离测试（独立编译，不进入主程序构建）。
// 编译（Framework64 v4.0.30319\csc.exe）：
//   csc /target:exe /out:ThemeTests.exe /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll
//       DashboardStyles.cs ThemeTests.cs
// 运行：ThemeTests.exe   （退出码 0 = 全部通过）
class ThemeTests {
 static int count;
 static void Check(bool ok, string message) {
  if(!ok) throw new Exception(message);
  count++;
  Console.WriteLine("PASS theme: " + message);
 }

 static T Find<T>(DependencyObject root, string name) where T : class {
  if(root == null) return null;
  var element = root as FrameworkElement;
  if(element != null && element.Name == name && element is T) return element as T;
  int n = VisualTreeHelper.GetChildrenCount(root);
  for(int i = 0; i < n; i++) {
   var found = Find<T>(VisualTreeHelper.GetChild(root, i), name);
   if(found != null) return found;
  }
  return null;
 }

 static System.Collections.Generic.List<T> All<T>(DependencyObject root) where T : DependencyObject {
  var result = new System.Collections.Generic.List<T>();
  if(root == null) return result;
  if(root is T) result.Add((T)root);
  int n = VisualTreeHelper.GetChildrenCount(root);
  for(int i = 0; i < n; i++) result.AddRange(All<T>(VisualTreeHelper.GetChild(root, i)));
  return result;
 }

 static Color ColorOf(Brush brush) {
  var solid = brush as SolidColorBrush;
  if(solid == null) throw new Exception("期望 SolidColorBrush，实际为 " + (brush == null ? "null" : brush.GetType().Name));
  return solid.Color;
 }

 static ControlTemplate TemplateOf(Style style) {
  if(style == null) return null;
  foreach(SetterBase item in style.Setters) {
   var setter = item as Setter;
   if(setter != null && setter.Property == Control.TemplateProperty) return setter.Value as ControlTemplate;
  }
  return null;
 }

 static DependencyObject LoadRoot(Style style) {
  var template = TemplateOf(style);
  if(template == null) return null;
  return template.LoadContent() as DependencyObject;
 }

 // LoadContent 得到的模板内容没有 TemplatedParent，TemplateBinding 值为空，
 // 所以颜色从 Style 的 Setter 上验证。
 static Brush StyleBrush(Style style, DependencyProperty property) {
  if(style == null) return null;
  foreach(SetterBase item in style.Setters) {
   var setter = item as Setter;
   if(setter != null && setter.Property == property) return setter.Value as Brush;
  }
  return null;
 }

 static void stubMeasure(FrameworkElement element, double width, double height) {
  element.Measure(new Size(width, height));
  element.Arrange(new Rect(0, 0, width, height));
  element.UpdateLayout();
 }

 static object SetterValue(Style style, DependencyProperty property) {
  if(style == null) return null;
  foreach(SetterBase item in style.Setters) {
   var setter = item as Setter;
   if(setter != null && setter.Property == property) return setter.Value;
  }
  return null;
 }

 [STAThread]
 static int Main(string[] args) {
  // 与 FontTests 一致：部分测试宿主缺少 windir，WPF 字体缓存会因此拒绝创建主题元素。
  Environment.SetEnvironmentVariable("windir", Environment.GetFolderPath(Environment.SpecialFolder.Windows), EnvironmentVariableTarget.Process);
  var app = new Application();
  Window host = null;
  Window shellWindow = null;
  try {
   // --- 0. 公共接口契约（编译期即校验签名） ---
   Action<FrameworkElement> applyResources = PetChrome.ApplyResources;
   Func<Window, PetChromeShell> wrapWindow = PetChrome.WrapWindow;
   Func<Window, string, string, MessageBoxButton, MessageBoxResult> showMessage = PetChrome.ShowMessage;
   Check(applyResources != null && wrapWindow != null && showMessage != null, "接口可用：ApplyResources / WrapWindow / ShowMessage(owner,message,title,button)->MessageBoxResult");

   // --- 1. 主题资源齐备 ---
   var theme = PetChrome.Theme;
   var types = new[] { typeof(Button), typeof(TextBox), typeof(PasswordBox), typeof(CheckBox), typeof(ComboBox), typeof(ComboBoxItem),
    typeof(ContextMenu), typeof(MenuItem), typeof(Separator), typeof(ToolTip), typeof(TabControl), typeof(TabItem), typeof(ScrollBar), typeof(ScrollViewer), typeof(Slider) };
   foreach(var type in types) Check(theme.Contains(type) && theme[type] is Style, "主题包含隐式样式：" + type.Name);
   Check(theme.Contains(PetChrome.PrimaryStyleKey) && theme[PetChrome.PrimaryStyleKey] is Style, "主题包含主按钮样式 Pet.PrimaryButton");
   Check(ColorOf((Brush)theme["Pet.Panel"]) == Color.FromRgb(0xFC, 0xFA, 0xFF), "面板底 #FCFAFF");
   Check(ColorOf((Brush)theme["Pet.Tile"]) == Color.FromRgb(0xF3, 0xF0, 0xF7), "磁贴底 #F3F0F7");
   Check(ColorOf((Brush)theme["Pet.Border"]) == Color.FromRgb(0xDF, 0xD9, 0xE6), "边框 #DFD9E6");
   Check(ColorOf((Brush)theme["Pet.Text"]) == Color.FromRgb(0x39, 0x33, 0x42), "正文 #393342");
   Check(ColorOf((Brush)theme["Pet.SubText"]) == Color.FromRgb(0x7D, 0x6A, 0x91), "副文 #7D6A91");

   // --- 2. 真实控件 (窗口内布局，触发样式与模板) ---
   host = new Window { Width = 660, Height = 520, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = -4000 };
   PetChrome.ApplyResources(host);
   Check(host.Resources.Contains(typeof(ComboBox)) && Application.Current.Resources.Contains(typeof(ComboBox)), "样式同时写入窗口与应用程序资源（弹出层可继承）");

   var button = new Button { Content = "确定" };
   var primary = new Button { Content = "保存" };
   var disabledButton = new Button { Content = "禁用", IsEnabled = false };
   var text = new TextBox { Text = "hello" };
   var password = new PasswordBox { Password = "secret" };
   var check = new CheckBox { Content = "监测", IsChecked = true };
   var checkOff = new CheckBox { Content = "关闭", IsChecked = false };
   var checkNull = new CheckBox { Content = "三态", IsThreeState = true, IsChecked = null };
   var combo = new ComboBox();
   combo.Items.Add("账号A");
   combo.Items.Add("账号B");
   combo.SelectedIndex = -1;
   var comboItem = new ComboBoxItem { Content = "候选" };
   var menuBar = new Menu();
   var topItem = new MenuItem { Header = "检查更新" };
   var subHeader = new MenuItem { Header = "更多" };
   subHeader.Items.Add(new MenuItem { Header = "公告来源" });
   menuBar.Items.Add(topItem);
   menuBar.Items.Add(subHeader);
   var separator = new Separator();
   var tabs = new TabControl();
   tabs.Items.Add(new TabItem { Header = "公告摘要", Content = new TextBlock { Text = "摘要" } });
   tabs.Items.Add(new TabItem { Header = "诊断信息", Content = new TextBlock { Text = "诊断" } });
   tabs.SelectedIndex = 0;
   var scroll = new ScrollBar { Orientation = Orientation.Vertical, Maximum = 100, ViewportSize = 10 };
   var hscroll = new ScrollBar { Orientation = Orientation.Horizontal, Maximum = 100, ViewportSize = 10 };

   var panel = new StackPanel { Margin = new Thickness(12) };
   foreach(var element in new FrameworkElement[] { button, primary, disabledButton, text, password, check, checkOff, checkNull, combo, comboItem, menuBar, separator, tabs, scroll, hscroll })
    panel.Children.Add(element);
   host.Content = panel;
   host.Show();
   host.UpdateLayout();

   // --- 3. Button ---
   Check(Object.ReferenceEquals(button.Style, theme[typeof(Button)]), "Button 用主题样式，不是系统灰按钮");
   var buttonBorder = Find<Border>(button, "Bd");
   Check(buttonBorder != null && buttonBorder.CornerRadius.TopLeft == PetChrome.ButtonCornerRadius, "Button 圆角 8");
   Check(ColorOf(buttonBorder.Background) == PetChrome.TileColor, "Button 底为磁贴浅紫");
   Check(ColorOf(buttonBorder.BorderBrush) == PetChrome.BorderColor, "Button 轻边框 #DFD9E6");
   Check(button.FocusVisualStyle != null, "Button 保留可见键盘焦点框");
   var disabledBorder = Find<Border>(disabledButton, "Bd");
   Check(disabledBorder != null && ColorOf(disabledBorder.Background) == ColorOf((Brush)theme["Pet.DisabledFill"]), "Button 禁用态独立底色");
   primary.Style = PetChrome.PrimaryButtonStyle;
   host.UpdateLayout();
   var primaryBorder = Find<Border>(primary, "Bd");
   Check(primaryBorder != null && ColorOf(primaryBorder.Background) == PetChrome.AccentColor, "主按钮为强调紫底");
   Check(ColorOf(primaryBorder.Background) != ColorOf(disabledBorder.Background), "主按钮与禁用态可区分");

   // --- 4. TextBox / PasswordBox ---
   Check(Object.ReferenceEquals(text.Style, theme[typeof(TextBox)]), "TextBox 使用主题样式");
   Check(text.Template.FindName("PART_ContentHost", text) is ScrollViewer, "TextBox 模板含 PART_ContentHost");
   var textBorder = Find<Border>(text, "Bd");
   Check(textBorder != null && textBorder.CornerRadius.TopLeft == PetChrome.FieldCornerRadius, "输入框圆角 7");
   Check(ColorOf(textBorder.Background) == PetChrome.PanelColor, "输入框底色浅紫白");
   Check(Object.ReferenceEquals(password.Style, theme[typeof(PasswordBox)]), "PasswordBox 使用主题样式");
   Check(password.Template.FindName("PART_ContentHost", password) is ScrollViewer, "PasswordBox 模板含 PART_ContentHost");
   password.Password = "另一个密码";
   Check(password.Password == "另一个密码" && password.PasswordChar != '\0', "PasswordBox 仍隐藏明文并保留取值");

   // --- 5. CheckBox 三态 / 选中 / 禁用 ---
   var onBox = Find<Border>(check, "Box");
   var onTick = Find<Path>(check, "Check");
   Check(onBox != null && ColorOf(onBox.Background) == PetChrome.AccentColor, "选中态方框填充强调紫");
   Check(onTick != null && onTick.Visibility == Visibility.Visible, "选中态显示对勾");
   var offTick = Find<Path>(checkOff, "Check");
   Check(offTick != null && offTick.Visibility == Visibility.Collapsed, "未选中不画对勾");
   var nullDash = Find<Border>(checkNull, "Dash");
   Check(nullDash != null && nullDash.Visibility == Visibility.Visible, "三态 indeterminate 显示横杠");
   check.IsChecked = false;
   host.UpdateLayout();
   Check(onTick.Visibility == Visibility.Collapsed, "勾选状态可实时切换（无残留对勾）");
   check.IsChecked = true;
   host.UpdateLayout();

   // --- 6. ComboBox / ComboBoxItem / 占位提示 ---
   Check(combo.Template.FindName("PART_Popup", combo) is Popup, "ComboBox 模板含 PART_Popup");
   var placeholder = Find<TextBlock>(combo, "Placeholder");
   Check(placeholder != null && placeholder.Visibility == Visibility.Visible, "未选中时显示占位提示（不再空白）");
   Check(placeholder.Text == "请选择", "占位提示默认文案");
   combo.Tag = "选择候选账号";
   host.UpdateLayout();
   Check(placeholder.Text == "选择候选账号", "占位提示可用 ComboBox.Tag 定制");
   combo.SelectedIndex = 0;
   host.UpdateLayout();
   Check(placeholder.Visibility == Visibility.Collapsed, "选中后隐藏占位提示");
   combo.IsDropDownOpen = true;
   host.UpdateLayout();
   Check(((Popup)combo.Template.FindName("PART_Popup", combo)).IsOpen, "下拉可打开");
   combo.IsDropDownOpen = false;
   host.UpdateLayout();
   Check(Object.ReferenceEquals(comboItem.Style, theme[typeof(ComboBoxItem)]), "ComboBoxItem 使用主题样式");
   var itemBorder = Find<Border>(comboItem, "Bd");
   Check(itemBorder != null && itemBorder.CornerRadius.TopLeft == 6, "下拉项圆角 6");

   // --- 7. 菜单：MenuItem 样式、子菜单 Popup、分隔线、ContextMenu 圆角 ---
   Check(Object.ReferenceEquals(topItem.Style, theme[typeof(MenuItem)]), "MenuItem 使用主题样式（非系统灰菜单）");
   Check(Object.ReferenceEquals(subHeader.Style, theme[typeof(MenuItem)]), "子菜单容器同为主题样式");
   Check(Object.ReferenceEquals(separator.Style, theme[typeof(Separator)]), "分隔线使用主题样式");
   var menuItemRoot = LoadRoot(theme[typeof(MenuItem)] as Style);
   Check(All<Popup>(menuItemRoot).Count == 1, "MenuItem 模板含一个子菜单 Popup");
   Check(Find<Path>(menuItemRoot, "SubArrow") != null, "MenuItem 模板含子菜单箭头");
   Check(Find<Path>(menuItemRoot, "Check") != null, "MenuItem 模板含勾选标记");
   var menuItemStyle = theme[typeof(MenuItem)] as Style;
   var menuPadding = SetterValue(menuItemStyle, Control.PaddingProperty);
   Check(menuPadding is Thickness && ((Thickness)menuPadding).Top >= 6, "菜单行上下内边距 ≥ 6（行高约 28~30）");
   Check(SetterValue(menuItemStyle, FrameworkElement.MinHeightProperty) is double
    && (double)SetterValue(menuItemStyle, FrameworkElement.MinHeightProperty) >= 28, "菜单行最小高 28");
   var contextMenuStyle = theme[typeof(ContextMenu)] as Style;
   var contextMenuRoot = LoadRoot(contextMenuStyle);
   var contextMenuBorder = contextMenuRoot as Border;
   Check(contextMenuBorder != null && contextMenuBorder.CornerRadius.TopLeft == PetChrome.MenuCornerRadius, "ContextMenu 圆角 10");
   Check(ColorOf(StyleBrush(contextMenuStyle, Control.BackgroundProperty)) == PetChrome.PanelColor, "ContextMenu 面板浅紫底");
   separator.ApplyTemplate();
   var separatorBorder = All<Border>(separator);
   Check(separatorBorder.Count == 1 && separatorBorder[0].Height == 1, "分隔线为 1px 细线");
   topItem.ApplyTemplate();
   Check(topItem.Template.FindName("PART_Popup", topItem) is Popup, "实际 MenuItem 已应用含 PART_Popup 的模板");
   subHeader.IsSubmenuOpen = true;
   host.UpdateLayout();
   var subPopup = topItem.Template.FindName("PART_Popup", topItem) as Popup;
   Check(subPopup != null && !subPopup.IsOpen, "未展开项的 Popup 保持关闭");
   subHeader.IsSubmenuOpen = false;
   host.UpdateLayout();

   // --- 8. ToolTip ---
   Check(theme[typeof(ToolTip)] is Style, "ToolTip 有主题样式（应用级兜底，编辑框右键菜单同样受益）");
   var toolTipStyle = theme[typeof(ToolTip)] as Style;
   var toolTipRoot = LoadRoot(toolTipStyle) as Border;
   Check(toolTipRoot != null && toolTipRoot.CornerRadius.TopLeft == 8, "ToolTip 圆角 8");
   Check(ColorOf(StyleBrush(toolTipStyle, Control.BackgroundProperty)) == PetChrome.PanelColor, "ToolTip 浅紫面板底");

   // --- 9. TabControl / TabItem ---
   Check(tabs.Template.FindName("PART_SelectedContentHost", tabs) is ContentPresenter, "TabControl 模板含 PART_SelectedContentHost");
   var firstTab = (TabItem)tabs.Items[0];
   var secondTab = (TabItem)tabs.Items[1];
   host.UpdateLayout();
   Check(ColorOf(firstTab.Foreground) == PetChrome.TextColor, "选中页签用正文色");
   Check(ColorOf(secondTab.Foreground) == PetChrome.SubTextColor, "未选中页签用副文色");
   Check(firstTab.Focusable && secondTab.Focusable, "页签保留键盘 Tab 可达");
   var tabBorder = Find<Border>(firstTab, "Bd");
   Check(tabBorder != null && ColorOf(tabBorder.Background) == PetChrome.PanelColor, "选中页签与面板同底");
   Check(tabBorder.CornerRadius.TopLeft == 9 && tabBorder.CornerRadius.BottomLeft == 9, "页签为完整圆角分段按钮");
   Check(ColorOf(tabBorder.BorderBrush) == PetChrome.BorderColor, "页签使用轻边框");
   var tabControlStyle = theme[typeof(TabControl)] as Style;
   var tabItemStyle = theme[typeof(TabItem)] as Style;
   Check(SetterValue(tabControlStyle, Control.HorizontalContentAlignmentProperty) is HorizontalAlignment
    && (HorizontalAlignment)SetterValue(tabControlStyle, Control.HorizontalContentAlignmentProperty) == HorizontalAlignment.Stretch, "TabControl 内容横向拉伸（不再留白）");
   Check(SetterValue(tabControlStyle, Control.VerticalContentAlignmentProperty) is VerticalAlignment
    && (VerticalAlignment)SetterValue(tabControlStyle, Control.VerticalContentAlignmentProperty) == VerticalAlignment.Stretch, "TabControl 内容纵向拉伸");
   Check(SetterValue(tabItemStyle, Control.HorizontalContentAlignmentProperty) is HorizontalAlignment
    && (HorizontalAlignment)SetterValue(tabItemStyle, Control.HorizontalContentAlignmentProperty) == HorizontalAlignment.Stretch, "TabItem 内容横向拉伸");
   var selectedHost = Find<ContentPresenter>(LoadRoot(tabControlStyle), "PART_SelectedContentHost");
   Check(selectedHost != null && selectedHost.HorizontalAlignment == HorizontalAlignment.Stretch
    && selectedHost.VerticalAlignment == VerticalAlignment.Stretch, "选中的内容宿主上下左右均匀铺满");

   // --- 10. ScrollBar ---
   Check(scroll.Template.FindName("PART_Track", scroll) is Track, "ScrollBar 模板含 PART_Track");
   var verticalRoot = Find<Grid>(scroll, "Root");
   Check(verticalRoot != null && verticalRoot.Width == 10, "竖向滚动条宽 10px");
   var horizontalRoot = Find<Grid>(hscroll, "Root");
   Check(horizontalRoot != null && horizontalRoot.Height == 10, "横向滚动条高 10px");
   var thumb = Find<Thumb>(scroll, "Thumb");
   Check(thumb != null && thumb.MinHeight == 24, "滑块最小可拖拽长度 24");
   var pageButton = Find<RepeatButton>(scroll, "Decrease");
   Check(pageButton != null && pageButton.Command != null, "滚动槽点击可翻页");

   // --- 11. 键盘可达性 ---
   Check(button.Focusable && text.Focusable && password.Focusable && check.Focusable && combo.Focusable, "控件均保留键盘聚焦能力");

   // --- 12. 窗口外壳 ---
   shellWindow = new Window { Title = "外壳测试", Width = 430, Height = 300, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = -4000 };
   var body = new TextBlock { Text = "内容区" };
   shellWindow.Content = body;
   var shell = PetChrome.WrapWindow(shellWindow);
   Check(shellWindow.WindowStyle == WindowStyle.None && shellWindow.AllowsTransparency, "外壳为无边框透明窗口");
   Check(shellWindow.Content is Grid, "外壳接管窗口内容");
   Check(Object.ReferenceEquals(shell.ContentHost.Children[0], body), "原内容实例原样搬入内容区");
   Check(shell.TitleText.Text == "外壳测试" && shell.TitleText.Foreground == PetChrome.TextBrush, "标题栏显示窗口标题");
   Check(shell.CloseButton != null && shell.MinimizeButton != null, "标题栏含最小化/关闭按钮");
   Check(shellWindow.MinWidth >= 280 && shellWindow.MinHeight >= 180, "外壳提供缩放最小尺寸");
   Check(shell.Root.Children.Count == 9, "外壳含 8 个缩放手柄 + 内容框架");
   Check(shell.Frame.CornerRadius.TopLeft == PetChrome.FrameCornerRadius && ColorOf(shell.Frame.Background) == PetChrome.PanelColor, "外壳圆角 12、面板浅紫底");
   Check(!shell.Frame.ClipToBounds, "框架不裁剪，圆角内容不被切");
   Check(!shell.CloseButton.IsTabStop && !shell.CloseButton.Focusable, "标题栏按钮不抢 Tab 顺序");
   shellWindow.Show();
   shellWindow.UpdateLayout();
   Check(shellWindow.ActualWidth > 0 && shellWindow.ActualHeight > 0, "外壳窗口可正常显示");
   Check(shell.ContentHost.ActualWidth > 0 && shell.ContentHost.ActualHeight > 0, "内容区有可用尺寸");
   shell.CloseButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
   Check(!shellWindow.IsVisible, "关闭按钮真实关闭窗口");
   shellWindow = null;

   // --- 13. 主题提示框 ---
   var cancelDialog = PetChrome.BuildMessageDialog(null, "将添加 3 个候选账号。继续吗？", "批量添加账号", MessageBoxButton.OKCancel);
   var dialogRoot = (DependencyObject)cancelDialog.Content;
   var dialogButtons = All<Button>(dialogRoot);
   int defaultCount = 0, cancelCount = 0;
   Button okButton = null;
   foreach(var element in dialogButtons) {
    if(element.IsDefault) { defaultCount++; okButton = element; }
    if(element.IsCancel) cancelCount++;
   }
   Check(defaultCount == 1 && cancelCount == 1, "OKCancel 提示框恰好一个默认按钮与一个取消按钮（Enter/Esc）");
   Check(okButton != null && Object.ReferenceEquals(okButton.Style, PetChrome.PrimaryButtonStyle), "确定按钮使用主按钮样式");
   Check(cancelDialog.WindowStyle == WindowStyle.None && cancelDialog.AllowsTransparency, "提示框沿用统一外壳");
   Check(cancelDialog.ResizeMode == ResizeMode.NoResize, "提示框不可缩放");
   Check(All<TextBlock>(dialogRoot).Count > 0, "提示框包含正文文本");
   var okDialog = PetChrome.BuildMessageDialog(null, "正文", "提示", MessageBoxButton.OK);
   int okDefaults = 0, okCancels = 0;
   foreach(var element in All<Button>((DependencyObject)okDialog.Content)) {
    if(element.IsDefault) okDefaults++;
    if(element.IsCancel) okCancels++;
   }
   Check(okDefaults == 1 && okCancels == 0, "默认 OK 提示框只有确定（无取消按钮）");

   // 真实模态返回语义：自动点击确定 / 取消，验证 MessageBoxResult。
   var confirmDialog = PetChrome.BuildMessageDialog(null, "将添加 3 个候选账号。", "批量添加账号", MessageBoxButton.OKCancel);
   var confirmGuard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
   confirmGuard.Tick += delegate { confirmGuard.Stop(); try { confirmDialog.Close(); } catch { } };
   confirmGuard.Start();
   Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
    foreach(var element in All<Button>((DependencyObject)confirmDialog.Content)) {
     if(element.IsDefault) { element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); return; }
    }
   }));
   confirmDialog.ShowDialog();
   confirmGuard.Stop();
   Check(confirmDialog.DialogResult == true, "模态提示框点确定返回 OK（ShowMessage 返回 MessageBoxResult.OK）");

   var cancelOffDialog = PetChrome.BuildMessageDialog(null, "将放弃本次修改。", "取消操作", MessageBoxButton.OKCancel);
   var cancelGuard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
   cancelGuard.Tick += delegate { cancelGuard.Stop(); try { cancelOffDialog.Close(); } catch { } };
   cancelGuard.Start();
   Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
    foreach(var element in All<Button>((DependencyObject)cancelOffDialog.Content)) {
     if(element.IsCancel) { element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); return; }
    }
   }));
   cancelOffDialog.ShowDialog();
   cancelGuard.Stop();
   Check(cancelOffDialog.DialogResult == false, "模态提示框点取消返回 Cancel（Esc 同样）");

   Console.WriteLine("TOTAL THEME: " + count + " passed");
   return 0;
  } catch(Exception error) {
   Console.WriteLine("FAIL theme: " + error.Message);
   Console.WriteLine(error.StackTrace);
   return 1;
  } finally {
   try { if(host != null) host.Close(); } catch { }
   try { if(shellWindow != null) shellWindow.Close(); } catch { }
   try { app.Shutdown(); } catch { }
  }
 }
}
