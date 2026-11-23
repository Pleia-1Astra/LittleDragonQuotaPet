using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuotaPet;

// Integration checks and actual WPF renders; fictional isolated data only.
class SecondaryUITests {
 static int checks;
 static object Field(object value,string name){return value.GetType().GetField(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).GetValue(value);}
 static object Call(object value,string name,params object[] args){return value.GetType().GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(value,args);}
 static void Check(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
 static void Pump(int milliseconds){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
 static void Save(FrameworkElement view,string file){view.UpdateLayout();var bmp=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);bmp.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var stream=File.Create(Path.Combine("verification-v7.7.3",file)))encoder.Save(stream);}
 [STAThread] static int Main(){string temp=Path.Combine(Path.GetTempPath(),"QuotaPetSecondary-"+Guid.NewGuid().ToString("N"));Store.TestDirectory=temp;
  try {
   Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);
   var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Directory.CreateDirectory("verification-v7.7.3");
   using(var controller=new PetController(true)) {
    var pet=new PetWindow(controller);pet.Show();Pump(150);
    Check(((System.Windows.Threading.DispatcherTimer)Field(pet,"_floatTimer")).IsEnabled,"visible pet keeps wake watchdog");
    Check(((DispatcherTimer)Field(pet,"_floatTimer")).Interval.TotalMilliseconds>=100,"no second 60Hz dispatcher driver");
    pet.Hide();Check(!(bool)Field(pet,"_renderAttached"),"hidden pet detaches rendering");Check(!((DispatcherTimer)Field(pet,"_floatTimer")).IsEnabled,"hidden watchdog stopped");
    pet.Show();var motion=(PetMotion)Field(pet,"_motion");motion.ReducedMotion=true;Call(pet,"UpdateRenderSubscription");Check(!(bool)Field(pet,"_renderAttached"),"reduced motion detaches rendering");motion.ReducedMotion=false;Call(pet,"UpdateRenderSubscription");Check((bool)Field(pet,"_renderAttached")||motion.GazeSettled,"normal animation resumes or stable gaze rests");
    controller.Config.BaseUrl="https://example.invalid";controller.Config.AccountIds=new[]{1,2,3,4};controller.Config.AccountNames=new[]{"GPT","GPT2","GPT3","GPTNL"};controller.Config.AccountEnabled=new[]{true,true,true,true};
    var settings=new SettingsWindow(controller);settings.Show();Pump(150);
    Check(settings.WindowStyle==WindowStyle.None,"settings has unified custom window chrome");
    foreach(var type in new[]{typeof(Button),typeof(TextBox),typeof(PasswordBox),typeof(CheckBox),typeof(ComboBox),typeof(ContextMenu),typeof(MenuItem),typeof(TabControl),typeof(TabItem),typeof(ToolTip),typeof(System.Windows.Controls.Primitives.ScrollBar)})Check(settings.TryFindResource(type) is Style,"themed resource "+type.Name);
    var save=(Button)Field(settings,"_saveButton");Point at=save.TranslatePoint(new Point(),settings);Check(at.Y>=0&&at.Y+save.ActualHeight<=settings.ActualHeight,"footer visible");
    Save(settings,"settings.png");
    var address=(TextBox)Field(settings,"_url");address.Focus();address.SelectAll();var editMenu=address.ContextMenu;Check(editMenu!=null,"input uses explicit custom edit menu");editMenu.PlacementTarget=address;editMenu.IsOpen=true;Pump(80);System.Windows.Input.CommandManager.InvalidateRequerySuggested();Pump(60);Check(((MenuItem)editMenu.Items[3]).IsEnabled,"custom copy command targets selected text");Save(editMenu,"input-menu.png");editMenu.IsOpen=false;address.Select(0,0);
    Check(((PasswordBox)Field(settings,"_key")).ContextMenu.Items.Count==2,"password menu never exposes copy or cut");
    for(int page=1;page<4;page++){Call(settings,"SelectSettingsPage",page);Pump(70);Save(settings,"settings-page-"+page+".png");Check(((System.Collections.Generic.List<ScrollViewer>)Field(settings,"_pages"))[page].IsVisible,"settings navigation page "+page);}
    var slider=(Slider)Field(settings,"_sizeSlider");var size=(TextBox)Field(settings,"_size");
    Check(slider.Value==controller.Config.PetSize,"slider loads saved character size");
    slider.ApplyTemplate();var track=(System.Windows.Controls.Primitives.Track)slider.Template.FindName("PART_Track",slider);
    Check(track!=null&&track.Minimum==100&&track.Maximum==400,"slider track binds size range");
    System.Windows.Controls.Slider.IncreaseLarge.Execute(null,slider);Check(size.Text=="220"&&track.Value==220,"slider keyboard/page command updates bound value");
    slider.Value=320;Check(size.Text=="320","slider updates size input");size.Text="145";Check(slider.Value==145,"size input updates slider");
    size.Text="NaN";Check(slider.Value==145,"invalid input does not corrupt slider");slider.Value=100;Check(size.Text=="100","slider minimum");slider.Value=400;Check(size.Text=="400","slider maximum");
    Check(controller.Config.PetSize!=400,"unsaved slider does not mutate config");size.Text="210";
    Call(settings,"SelectSettingsPage",2);Pump(70);Save(settings,"size-slider.png");
    var refreshSlider=(Slider)Field(settings,"_refreshSlider");var closeSlider=(Slider)Field(settings,"_autoCloseSlider");var refreshInput=(TextBox)Field(settings,"_refresh");var closeInput=(TextBox)Field(settings,"_autoClose");
    Check(refreshSlider.Value==controller.Config.RefreshSeconds&&closeInput.Text==controller.Config.PanelAutoCloseSeconds.ToString(),"timing controls load saved values");
    refreshSlider.Value=600;Check(refreshInput.Text=="600","refresh slider updates input");refreshInput.Text="75";Check(refreshSlider.Value==75,"refresh input updates slider");
    refreshInput.Text="bad";Check(refreshSlider.Value==75,"invalid refresh input leaves slider intact");refreshSlider.Value=60;Check(refreshInput.Text=="60","refresh minimum");refreshSlider.Value=3600;Check(refreshInput.Text=="3600","refresh maximum");
    closeSlider.Value=0;Check(closeInput.Text=="0","close slider supports disabled");Slider.IncreaseSmall.Execute(null,closeSlider);Check(closeInput.Text=="5","close slider skips invalid 1-4 seconds");Slider.DecreaseSmall.Execute(null,closeSlider);Check(closeInput.Text=="0","keyboard can return to disabled");
    closeInput.Text="15";Check(closeSlider.Value==11,"close input maps seconds to slider");closeSlider.Value=3596;Check(closeInput.Text=="3600","close slider maximum");closeInput.Text="1";Check(closeSlider.Value==3596,"invalid close input not silently accepted");
    Check(controller.Config.RefreshSeconds!=3600&&controller.Config.PanelAutoCloseSeconds!=3600,"timing slider edits do not mutate unsaved config");refreshInput.Text="120";closeInput.Text="15";
    ((System.Collections.Generic.List<ScrollViewer>)Field(settings,"_pages"))[2].ScrollToEnd();Pump(100);Save(settings,"timing-sliders.png");
    var topToggle=(CheckBox)Field(settings,"_top");Check(topToggle.Style==(Style)settings.FindResource("Pet.Switch"),"settings uses custom switch template");
    Call(settings,"SelectSettingsPage",1);Pump(70);
    foreach(var page in (System.Collections.Generic.List<ScrollViewer>)Field(settings,"_pages"))Check(!page.Focusable&&!page.IsTabStop&&page.FocusVisualStyle==null,"all settings scroll pages reject default dotted focus");
    var list=(Button)Field(settings,"_listButton");list.Focus();Call(settings,"SetBusy",true,"测试查询中");Pump(60);
    Check(!(((System.Windows.Input.Keyboard.FocusedElement as ScrollViewer)!=null)),"disabling candidate query cannot focus a scroll container");Save(settings,"candidate-query-busy.png");Call(settings,"SetBusy",false,"测试查询完成");
    Check(list.FocusVisualStyle!=null,"query button keeps themed keyboard focus");
    var rows=(System.Collections.IList)Field(settings,"_editors");var combo=(ComboBox)Field(rows[0],"Combo");
    combo.ItemsSource=new[]{new AccountChoice{Id=1,Name="GPT · 示例账号"},new AccountChoice{Id=2,Name="GPT2 · 示例账号"}};combo.IsDropDownOpen=true;Pump(80);
    Check(combo.IsDropDownOpen,"candidate dropdown opens");var candidatePopup=combo.Template.FindName("PART_Popup",combo) as System.Windows.Controls.Primitives.Popup;
    if(candidatePopup!=null&&candidatePopup.Child is FrameworkElement)Save((FrameworkElement)candidatePopup.Child,"candidate-dropdown.png");
    combo.SelectedIndex=1;Check(((TextBox)Field(rows[0],"Id")).Text=="2","candidate choice populates ID");combo.IsDropDownOpen=false;
    settings.Width=settings.MinWidth;settings.Height=settings.MinHeight;Pump(100);at=save.TranslatePoint(new Point(),settings);Check(at.Y>=0&&at.Y+save.ActualHeight<=settings.ActualHeight,"small window footer visible");Save(settings,"settings-small.png");settings.Close();
    var menu=(ContextMenu)Call(pet,"BuildPetMenu");PetChrome.ApplyResources(menu);menu.IsHitTestVisible=false;menu.PlacementTarget=pet;menu.IsOpen=true;Pump(120);Check(menu.Template!=null,"right menu themed");Save(menu,"context-menu.png");
    var actions=(MenuItem)menu.Items[0];actions.IsSubmenuOpen=true;Pump(120);Check(actions.IsSubmenuOpen,"actions submenu opens");
    var popup=actions.Template.FindName("PART_Popup",actions) as System.Windows.Controls.Primitives.Popup;
    if(popup!=null&&popup.Child is FrameworkElement)Save((FrameworkElement)popup.Child,"actions-submenu.png");
    var more=(MenuItem)actions.Items[actions.Items.Count-1];more.IsSubmenuOpen=true;Pump(100);Check(more.IsSubmenuOpen,"nested submenu opens");
    popup=more.Template.FindName("PART_Popup",more) as System.Windows.Controls.Primitives.Popup;
    if(popup!=null&&popup.Child is FrameworkElement)Save((FrameworkElement)popup.Child,"more-submenu.png");
    menu.IsOpen=false;
    var observation=new ResetSnapshot{HasData=true,LastSuccessUtc=DateTimeOffset.UtcNow,PreviewSourceFailed=true,Preview=new ResetPreview{Kind=ResetPreviewKind.Observation,EndUtc=DateTimeOffset.UtcNow.AddHours(30),ResetChance=65,WatchLevel="elevated",Text="隔离测试：可能重置，尚未确认。"}};
    var subtitle=(string)typeof(PetWindow).GetMethod("ResetBarSubtitle",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{observation,DateTimeOffset.UtcNow});
    Check(subtitle.Contains("65%")&&subtitle.Contains("北京")&&subtitle.Contains("未排期"),"observation subtitle discloses probability timezone and uncertainty");
    typeof(PetWindow).GetField("_resetSnapshot",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,observation);typeof(PetWindow).GetField("_resetDisplayMinute",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,null);Call(pet,"UpdateResetReminderBar");
    Check(((TextBlock)Field(pet,"_resetIndicator")).Text=="!","failed forecast source has visible warning even with recent record source");
    var capture=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(220)};capture.Tick+=delegate{capture.Stop();var dialog=(Window)Field(pet,"_resetDialog");Check(dialog!=null&&dialog.WindowStyle==WindowStyle.None,"announcement custom shell");Save(dialog,"announcement.png");dialog.Close();};capture.Start();((Button)((Border)Field(pet,"_dashboardResetTile")).Child).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    var promptCapture=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};promptCapture.Tick+=delegate{promptCapture.Stop();Window prompt=null;foreach(Window w in app.Windows)if(w.Title=="主题提示框验证")prompt=w;Check(prompt!=null,"themed prompt displayed");Save(prompt,"confirmation.png");prompt.Close();};promptCapture.Start();
    Check(PetChrome.ShowMessage(pet,"此提示使用虚构数据；关闭窗口不得被当成确认。","主题提示框验证",MessageBoxButton.OKCancel)==MessageBoxResult.Cancel,"prompt close cancels");
    Call(pet,"ShowNoticeToast","额度提醒","GPT 的 5h 剩余额度低于提醒阈值。\n这是隔离测试数据。");Pump(120);var notice=(Window)Field(pet,"_noticeToast");Check(notice!=null&&notice.WindowStyle==WindowStyle.None,"notification avoids system balloon");Save(notice,"notification.png");notice.Close();Check(Field(pet,"_noticeToast")==null,"notification close clears lifetime");
    pet.Hide();Call(pet,"OpenPetMenu");Pump(100);Check(((ContextMenu)Field(pet,"_petMenu")).IsOpen,"tray menu opens with pet hidden");((ContextMenu)Field(pet,"_petMenu")).IsOpen=false;
    pet.Show();pet.OpenPanelForTest();Pump(550);Save((Border)Field(pet,"_bubble"),"account-panel.png");
    Save(pet,"panel-spacing.png");
    var resetTile=(Border)Field(pet,"_dashboardResetTile");Check(resetTile.IsVisible,"four-account layout exposes independent reset tile");
    Check(((TextBlock)Field(pet,"_dashboardResetTime")).Text.Contains("65%"),"reset tile follows forecast snapshot");
    var three=new PetSnapshot{IsDemo=true};for(int i=0;i<3;i++)three.Accounts.Add(controller.Snapshot.Accounts[i]);Call(pet,"ApplySnapshot",three);Pump(180);
    var tokenCard=(DashboardTokenCard)Field(pet,"_dashboard");Check(Grid.GetColumnSpan(tokenCard.Content)==2,"three-account layout spans Token across two columns");
    Check(Grid.GetColumn(tokenCard.Content)==0&&Grid.GetColumn(resetTile)==2,"wide Token stays left of reset forecast");
    Check(tokenCard.Bars.ActualWidth>250,"wide Token chart uses extra width");Save((Border)Field(pet,"_bubble"),"three-accounts-wide-token.png");
    var todayEnd=tokenCard.TodayText.TranslatePoint(new Point(tokenCard.TodayText.ActualWidth,tokenCard.TodayText.ActualHeight),tokenCard.Content);Check(todayEnd.Y<=tokenCard.Content.ActualHeight-5,"wide Token today row remains visible");
    Call(pet,"ApplySnapshot",controller.Snapshot);Pump(180);
    Action<ResetSnapshot> updateForecast=s=>{typeof(PetWindow).GetField("_resetSnapshot",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,s);Call(pet,"UpdateDashboardResetTile",DateTimeOffset.UtcNow);};
    updateForecast(new ResetSnapshot());Check(((TextBlock)Field(pet,"_dashboardResetStatus")).Text=="等待检查","unqueried forecast is not treated as no forecast");
    updateForecast(new ResetSnapshot{PreviewChecked=true});Check(((TextBlock)Field(pet,"_dashboardResetStatus")).Text=="暂无预告","explicit empty forecast has honest state");
    observation.Preview.EndUtc=DateTimeOffset.UtcNow.AddMinutes(-1);updateForecast(observation);Check(((TextBlock)Field(pet,"_dashboardResetStatus")).Text.Contains("待确认"),"expired observation never becomes confirmed reset");
    observation.Preview.EndUtc=DateTimeOffset.UtcNow.AddHours(30);updateForecast(observation);
    var panel=(Border)Field(pet,"_bubble");var host=(FrameworkElement)Field(pet,"_imageHost");
    var panelTop=panel.TranslatePoint(new Point(),pet);var petTop=host.TranslatePoint(new Point(),pet);
    Check(panelTop.Y+panel.ActualHeight<=petTop.Y+PetPlacement.VisibleTopInset(host.ActualHeight),"panel stays above conservative visible character envelope");
    Check(PetPlacement.VisibleTopInset(210)>55&&PetPlacement.VisibleTopInset(210)<65,"transparent top clearance reduced by about 61 DIP at default size");
    motion.FollowCursor=true;motion.Status="idle";Call(pet,"ShowPanel",false);Call(pet,"PlayPetAction","wake");Pump(100);Check((bool)Field(pet,"_renderAttached"),"manual action wakes renderer");
    typeof(PetWindow).GetField("_statusPose",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,"idle");
    Pump(6200);Call(pet,"UpdateRenderSubscription");Check(motion.GazeSettled&&!(bool)Field(pet,"_renderAttached"),"settled gaze detaches high frequency renderer after action completes");
    motion.Cursor(100,-100,100,false);Call(pet,"UpdateRenderSubscription");Check((bool)Field(pet,"_renderAttached")||motion.GazeSettled,"gaze retarget resumes renderer when needed");
    var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();Check(serializer.Deserialize<PetConfig>("{}").RandomActions,"old settings enable random actions by default");Check(!serializer.Deserialize<PetConfig>(serializer.Serialize(new PetConfig{RandomActions=false})).RandomActions,"random action preference survives serialization");
    pet.Close();Check(!(bool)Field(pet,"_renderAttached"),"close detaches rendering");
   }
   app.Shutdown();Console.WriteLine("Secondary UI checks: "+checks);return 0;
  }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}finally{Store.TestDirectory=null;if(Directory.Exists(temp))Directory.Delete(temp,true);}
 }
}
