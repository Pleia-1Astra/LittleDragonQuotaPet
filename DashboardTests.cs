using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using QuotaPet;

// Dashboard 专项测试：验证审查发现的真实 bug 已修复——
// 柱图真实高度与聚合、异步范围切换/旧响应防护、胶囊真实并发语义与动画收口、重置页签真实挂载。
class DashboardTests {
 static int count;
 static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);count++;}
 static object Field(object target,string name){return target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).GetValue(target);}
 static void Set(object target,string name,object value){target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).SetValue(target,value);}
 static T Field<T>(object target,string name){return (T)Field(target,name);}
 static void CommitDesktop(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
 static void PumpUntil(Func<bool> done,string name){
  for(int i=0;i<50&&!done();i++)CommitDesktop();
  Check(done(),name);
 }

 [STAThread]
 static int Main(){
  Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);
  string temp=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"QuotaPetDashboard-"+Guid.NewGuid().ToString("N"));
  Store.TestDirectory=temp;
  try{
   var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
   BarChartTests();
   RangeSwitchTests();
   TabAndLayoutTests();
   CompactGridTests();
   Console.WriteLine("TOTAL DASHBOARD: "+count+" passed");
   return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}
  finally{try{System.IO.Directory.Delete(temp,true);}catch{}}
 }

 static TokenUsageSnapshot Snapshot(string range,string granularity,int count,long seed){
  var s=new TokenUsageSnapshot{Range=range,Granularity=granularity,IsAvailable=true,UpdatedAt=DateTimeOffset.Now,Source=TokenUsageApi.TrendSource};
  for(int i=0;i<count;i++)s.Points.Add(new TokenUsagePoint{Day=DateTime.UtcNow.Date.AddDays(-(count-1-i)),Tokens=seed+((i*37)%500)*10});
  long total=0;foreach(var p in s.Points)total+=p.Tokens;
  s.TotalTokens=total;s.TodayTokens=s.Points[count-1].Tokens;
  s.CoverageStart=s.Points[0].Day;s.CoverageEnd=s.Points[count-1].Day;
  return s;
 }

 // ---- 柱图：真实 Height、比例正确、长历史聚合不溢出 ----
 static void BarChartTests(){
  using(var controller=new PetController(true)){
   var card=new DashboardTokenCard(controller);
   var host=new Grid{Width=250,Height=250};
   host.Children.Add((FrameworkElement)card.Content);
   var window=new Window{Content=host,Width=280,Height=280,WindowStartupLocation=WindowStartupLocation.Manual,Left=-32000,Top=-32000,ShowInTaskbar=false,ShowActivated=false};
   window.Show();window.UpdateLayout();

   // 两条已知值：100/50 → 高度必须是 80 与 40（比例真实，不再空图）
   var two=new TokenUsageSnapshot{Range="7d",Granularity="day",IsAvailable=true};
   two.Points.Add(new TokenUsagePoint{Day=DateTime.UtcNow.Date.AddDays(-1),Tokens=100});
   two.Points.Add(new TokenUsagePoint{Day=DateTime.UtcNow.Date,Tokens=50});
   two.TotalTokens=150;two.TodayTokens=50;
   card.Update(two);window.UpdateLayout();
   var grid=(UniformGrid)((Grid)card.Bars).Children[0];
   Check(grid.Children.Count==2,"two points render two bars");
   var bar0=(Border)grid.Children[0];var bar1=(Border)grid.Children[1];
   Check(Math.Abs((double)bar0.Height-80)<0.6&&Math.Abs((double)bar1.Height-40)<0.6,"bar heights are real token ratios (100->80, 50->40), not empty");
   Check((double)bar1.Height<(double)bar0.Height,"smaller bucket is visibly shorter");

   // 已知零桶：1.5px 基线可见但明显不是数值柱
   var zero=new TokenUsageSnapshot{Range="7d",Granularity="day",IsAvailable=true};
   zero.Points.Add(new TokenUsagePoint{Day=DateTime.UtcNow.Date.AddDays(-1),Tokens=0});
   zero.Points.Add(new TokenUsagePoint{Day=DateTime.UtcNow.Date,Tokens=90});
   zero.TotalTokens=90;zero.TodayTokens=90;
   card.Update(zero);window.UpdateLayout();
   var zgrid=(UniformGrid)((Grid)card.Bars).Children[0];
   Check(Math.Abs((double)((Border)zgrid.Children[0]).Height-1.5)<0.2,"known zero bucket keeps a visible baseline dot, not a fake bar and not unknown");

   // 60 点 all：聚合到最多 30 根，且聚合柱高按合计比例
   var all=Snapshot("all","day",60,1000);
   card.SelectRange("all");
   PumpUntil(()=>controller.Tokens!=null&&controller.Tokens.Range=="all","controller returns demo all snapshot");
   card.Update(all);window.UpdateLayout();
   var agrid=(UniformGrid)((Grid)card.Bars).Children[0];
   Check(agrid.Children.Count<=30&&agrid.Children.Count>=24,"long history aggregates to at most 30 visible bars, got "+agrid.Children.Count);
   // 聚合无损：所有柱子 ToolTip 合计 == 快照 TotalTokens
   long tooltipSum=0;
   foreach(Border b in agrid.Children)tooltipSum+=ParseTooltipSum((string)b.ToolTip);
   Check(tooltipSum==all.TotalTokens.Value,"aggregated bar sums still equal snapshot total ("+tooltipSum+")");
   // 布局不溢出：柱图实际宽度 <= 容器宽度
   Check(agrid.Children.Cast<Border>().All(bar=>bar.Height<=80),"aggregated history bars are normalized by bucket sum and stay inside chart height");
   Check(agrid.ActualWidth<=((Grid)card.Bars).ActualWidth+0.5,"uniform grid fills container width without overflow");
   Check(agrid.ActualWidth>0,"bars have real rendered width");
   // 30d：30 根
   card.SelectRange("30d");
   PumpUntil(()=>controller.Tokens!=null&&controller.Tokens.Range=="30d","controller returns demo 30d snapshot");
   card.Update(Snapshot("30d","day",30,7));window.UpdateLayout();
   Check(((UniformGrid)((Grid)card.Bars).Children[0]).Children.Count==30,"30d renders 30 bars");
   // 24h：24 根小时桶
   var hourly=Snapshot("24h","hour",24,3);
   card.SelectRange("24h");
   PumpUntil(()=>controller.Tokens!=null&&controller.Tokens.Range=="24h","controller returns demo 24h snapshot");
   card.Update(hourly);window.UpdateLayout();
   Check(((UniformGrid)((Grid)card.Bars).Children[0]).Children.Count==24,"24h renders 24 hour bars");

   // 不可用：留空 + 说明，不画 0（当前选中 24h，不可用快照用同一 Range 注入）
   card.Update(TokenUsageSnapshot.Unavailable("24h","缺少管理员 Key；未发送请求。"));
   window.UpdateLayout();
   Check(((Grid)card.Bars).Children[0] is TextBlock,"unavailable chart stays empty with explanation");
   Check(card.TotalText.Text=="未知","unavailable total is 未知, not 0");
   Check(((TextBlock)card.ErrorText).MaxHeight>0&&card.ErrorText.MaxHeight<=48,"long error is height-capped");
   window.Close();
  }
 }

 static long ParseTooltipSum(string tooltip){
  int start=tooltip.LastIndexOf('·')+1;
  int end=tooltip.IndexOf("tokens",start);
  return long.Parse(tooltip.Substring(start,end-start).Trim(),System.Globalization.NumberStyles.Number,System.Globalization.CultureInfo.InvariantCulture);
 }

 // ---- 范围切换：异步正确结束、旧响应不清选择、退避提示不卡死 ----
 static void RangeSwitchTests(){
  using(var controller=new PetController(true)){
   var card=new DashboardTokenCard(controller);
   Check(card.SelectedRange=="7d","initial range comes from demo snapshot");
   Check(card.Chips[2].Selected,"7d chip selected initially");
   // 隔离控制器同步返回：切换 30d 后查询态结束、显示 30d 数据
   card.SelectRange("30d");
   Check(!card.IsQuerying,"querying clears after refresh returns (no stuck 查询中)");
   Check(card.SelectedRange=="30d"&&card.Chips[1].Selected,"selection follows the requested range");
   Check(controller.Tokens.Range=="30d","controller now holds the 30d snapshot");
   Check(card.TotalText.Text.Contains(DashboardTokenCard.FormatTokens(controller.Tokens.TotalTokens.Value)),"total text shows the selected range sum");
   Check(((UniformGrid)((Grid)card.Bars).Children[0]).Children.Count==30,"bars re-rendered for the selected range");

   // 旧 Range 响应：查询中直接丢弃，不清掉最新选择
   Set(card,"_querying",true);
   var old=Snapshot("7d","day",7,5);
   card.Update(old);
   Check(card.SelectedRange=="30d","in-flight old-range snapshot cannot overwrite the newest selection");
   Check(card.IsQuerying,"in-flight old-range snapshot does not clear querying state");
   Set(card,"_querying",false);

   // 非查询期收到不同 Range 的过期快照：提示未更新，保留当前显示
   string totalBefore=card.TotalText.Text;
   card.Update(old);
   Check(card.SelectedRange=="30d"&&card.TotalText.Text==totalBefore,"stale out-of-range snapshot leaves display untouched");
   Check(card.ErrorText.Text.Contains("暂未更新")&&card.ErrorText.Text.Contains("30d"),"stale snapshot shows a not-updated note with the selected range name");

   // 所选 Range 回包正常落地并清掉提示
   card.Update(Snapshot("30d","day",30,9));
   Check(card.ErrorText.Visibility==Visibility.Collapsed,"matching range snapshot hides the stale note");
   Check(card.TotalText.Text==FormatTotal(Snapshot("30d","day",30,9).TotalTokens.Value),"matching range snapshot renders its own sum");
  }
 }

 static string FormatTotal(long total){return "合计 · "+DashboardTokenCard.FormatTokens(total);}

 static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject{for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is T)yield return (T)child;foreach(var nested in Descendants<T>(child))yield return nested;}}
 static void CompactGridTests(){
  Check(DashboardAccountStatus.Remaining(32)==68&&DashboardAccountStatus.Remaining(0)==100&&DashboardAccountStatus.Remaining(100)==0,"remaining quota covers full, partial and exhausted accounts");
  Check(DashboardAccountStatus.Remaining(120)==0&&!DashboardAccountStatus.Remaining(-1).HasValue&&!DashboardAccountStatus.Remaining(Double.NaN).HasValue,"invalid usage is unknown and overuse leaves no remaining quota");
  var value=new AccountQuota{Id=1,Name="GPT",FiveHour=new QuotaWindow{UsedPercent=32,ResetsAt=DateTimeOffset.UtcNow.AddHours(2)},SevenDay=new QuotaWindow{UsedPercent=18,ResetsAt=DateTimeOffset.UtcNow.AddDays(3)}};
  var tile=new DashboardAccountTile(1);tile.Update(value.Name,"空闲",false,value);tile.Measure(new Size(142,148));tile.Arrange(new Rect(0,0,142,148));
  Check(tile.FiveText=="68%"&&tile.SevenText=="82%"&&Math.Abs(tile.FiveRatio-.68)<.001&&Math.Abs(tile.SevenRatio-.82)<.001,"account tile matches reference values with two straight progress bars");
  Check(tile.FiveResetText.Contains("后重置"),"each account retains its own reset countdown");
  value.Stale=true;tile.Update("GPT","状态未知",false,value);Check(tile.FiveText=="68%"&&tile.ReferenceBadgeVisible&&tile.ToolTip.ToString().Contains("旧采样"),"successful stale server quota remains visible with an explicit old-sample marker");
  value.Stale=false;value.Error="模拟失败";tile.Update("GPT","查询失败",false,value);Check(!tile.Model.FiveRemaining.HasValue,"failed quota does not display cached balance as current");
  value.Error=null;tile.Update("GPT","已停用",true,value);Check(!tile.Model.FiveRemaining.HasValue&&tile.Model.Disabled,"disabled account remains visible with an unknown quota");
  var restricted=new AccountQuota{Id=1,Name="受限账号",RestrictedScope=true,FiveHour=new QuotaWindow(),SevenDay=new QuotaWindow(),CapabilityHint="额度接口返回 403：请开放额度读取权限。"};
  var status=(string)typeof(PetWindow).GetMethod("DashboardStatus",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{restricted});
  tile.Update(restricted.Name,status,false,restricted);Check(tile.FiveText=="—"&&tile.SevenText=="—"&&tile.ToolTip.ToString().Contains("403"),"scoped account without quotas renders unknown windows and a precise diagnostic tooltip");
  Check(status=="账号已读取 · 额度不可用","missing scoped quota is not assumed to be a proven permission denial");
  restricted.FiveHour.UsedPercent=0;restricted.SevenDay.UsedPercent=68;restricted.QuotaAvailable=true;restricted.CapabilityHint="额度来自服务端账号列表快照。";tile.Update(restricted.Name,"状态未知",false,restricted);Check(tile.FiveText=="100%"&&tile.SevenText=="32%","authorized scoped quotas render real remaining values including full quota after reset");
  Check(tile.ToolTip.ToString().Contains("快照"),"available fallback quotas retain their snapshot source in the tooltip");
  using(var controller=new PetController(true)){
   controller.Config.PanelAutoCloseSeconds=0;var pet=new PetWindow(controller);pet.Show();pet.OpenPanelForTest();pet.UpdateLayout();
   Action<string,object[]> invoke=(name,args)=>pet.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(pet,args);
   var motion=Field<PetMotion>(pet,"_motion");motion.FollowCursor=false;
   for(int i=0;i<7;i++)CommitDesktop();
   var bubble=Field<Border>(pet,"_bubble");var grid=Field<Grid>(pet,"_dashboardTileGrid");var tiles=Field<List<DashboardAccountTile>>(pet,"_dashboardAccountTiles");var card=Field<DashboardTokenCard>(pet,"_dashboard");
   Check(tiles.Count==4&&grid.Children.Count==6,"all four accounts and the Token tile are simultaneously present");
   Check(bubble.Width<500&&bubble.ActualHeight<390,"four-account panel fits a compact grid smaller than the previous dashboard");
   var bounds=new Rect(0,0,bubble.ActualWidth,bubble.ActualHeight);
   foreach(var visual in grid.Children.Cast<FrameworkElement>()){
    var position=visual.TranslatePoint(new Point(0,0),bubble);var end=visual.TranslatePoint(new Point(visual.ActualWidth,visual.ActualHeight),bubble);
    Check(bounds.Contains(position)&&bounds.Contains(end),"tile is entirely visible inside the expanded panel");
   }
   Check(!Descendants<ComboBox>(bubble).Any()&&!Descendants<ListBox>(bubble).Any()&&!Descendants<ScrollViewer>(bubble).Any(),"account selector and scrolling status list are removed from the panel");
   Check(!Descendants<TextBlock>(bubble).Any(text=>text.Text=="状态"),"obsolete Status tab is absent");
   var first=tiles[0];var firstModel=first.Model;controller.Snapshot.Accounts[0].FiveHour.UsedPercent=23;invoke("ApplySnapshot",new object[]{controller.Snapshot});
   Check(Object.ReferenceEquals(first,tiles[0])&&Object.ReferenceEquals(firstModel,tiles[0].Model)&&first.FiveText=="77%","quota refresh updates the same tile in place");
   var ranges=card.Chips.Select(chip=>chip.Range).ToArray();Check(ranges.SequenceEqual(new[]{"all","30d","7d","24h"}),"compact Token tile retains every time range");
   card.Update(Snapshot("7d","day",7,500));pet.UpdateLayout();
   Check(card.Bars.ActualHeight<=35&&card.Bars.ActualWidth<=142,"Token bars use the compact tile dimensions");
   Check(!String.IsNullOrWhiteSpace(card.TodayText.Text),"today Token total remains inside the Token tile");
   var history=Snapshot("7d","day",65,100);card.Update(history);pet.UpdateLayout();var bars=(UniformGrid)((Grid)card.Bars).Children[0];
   Check(bars.Children.Count<=18&&bars.Children.Cast<Border>().All(bar=>bar.Height<=34),"compact history uses at most 18 correctly normalized bars");
   Check(bars.Children.Cast<Border>().Sum(bar=>ParseTooltipSum((string)bar.ToolTip))==history.TotalTokens,"compact chart aggregation preserves the complete token sum");
   card.Update(TokenUsageSnapshot.Unavailable("7d","模拟接口不支持，完整错误通过悬停说明。"));pet.UpdateLayout();
   Check(card.TotalText.Text=="未知"&&card.ErrorText.IsVisible&&((Grid)card.Bars).Children[0] is TextBlock,"compact tile shows an explicit unavailable state without fake zero bars");
   var tokenElement=card.Content;
   var todayEnd=card.TodayText.TranslatePoint(new Point(card.TodayText.ActualWidth,card.TodayText.ActualHeight),tokenElement);
   Check(todayEnd.Y<=tokenElement.ActualHeight,"compact error layout keeps today total inside its tile");
   card.ShowPane(true);Check(card.ResetTab.Selected,"Reset is available inside Token tile without hiding any account");
   Check(tiles.All(account=>account.IsVisible),"reset view leaves every account visible");
   card.ShowPane(false);invoke("RefreshDashboardTokens",new object[0]);PumpUntil(()=>!card.IsQuerying,"compact Token background refresh finishes");
   Check(card.TokenTab.Selected,"background refresh keeps the Token tile selected");
   var many=new PetSnapshot{IsDemo=true};for(int i=1;i<=25;i++)many.Accounts.Add(new AccountQuota{Id=i,Name="账号 "+i,FiveHour=new QuotaWindow{UsedPercent=i},SevenDay=new QuotaWindow{UsedPercent=i+5}});
   invoke("ApplySnapshot",new object[]{many});pet.UpdateLayout();Check(tiles.Count==25&&grid.Children.Count==27,"25 accounts are all laid out without a display cap or paging");
   Check(bubble.ActualHeight<=SystemParameters.WorkArea.Height&&bubble.Width<=SystemParameters.WorkArea.Width,"larger pools fit the available monitor area");
   var surface=new Rect(0,0,bubble.ActualWidth,bubble.ActualHeight);foreach(var visual in grid.Children.Cast<FrameworkElement>()){
    var end=visual.TranslatePoint(new Point(visual.ActualWidth,visual.ActualHeight),bubble);Check(surface.Contains(end),"large-pool account is inside the visible scaled grid");
   }
   var reordered=many.Accounts[0];many.Accounts.Reverse();invoke("ApplySnapshot",new object[]{many});Check(tiles.Last().Model.Id==reordered.Id,"all-account grid follows the newest account ordering");
   controller.Config.AccountIds=new[]{999,1000};controller.Config.AccountNames=new[]{"停用账号","待查询账号"};controller.Config.AccountEnabled=new[]{false,true};
   invoke("ApplySnapshot",new object[]{new PetSnapshot()});Check(tiles.Count==2&&tiles[0].Model.Disabled&&tiles[1].Model.Status=="待查询","disabled and unqueried configured accounts each receive a tile");
   controller.Config.AccountIds=new int[0];invoke("ApplySnapshot",new object[]{new PetSnapshot()});Check(tiles.Count==0&&grid.Children.Count==2,"empty pool presents an explicit empty tile plus Token");
   // No holes/overlap across account counts and monitor-width transitions.
   foreach(int n in new[]{0,1,2,3,4,5,6,7,8,9,12,25}){
    var sample=new PetSnapshot{IsDemo=true};for(int id=1;id<=n;id++)sample.Accounts.Add(new AccountQuota{Id=id,Name="账号 "+id});
    invoke("ApplySnapshot",new object[]{sample});
    foreach(double width in new[]{1200.0,450.0,260.0,1200.0}){
     invoke("LayoutDashboardTiles",new object[]{new Rect(0,0,width,900)});pet.UpdateLayout();
     int cols=grid.ColumnDefinitions.Count,rows=grid.RowDefinitions.Count;var occupied=new bool[rows,cols];bool valid=true;
     foreach(var item in grid.Children.Cast<FrameworkElement>()){
      int row=Grid.GetRow(item),col=Grid.GetColumn(item),span=Grid.GetColumnSpan(item);
      for(int c=col;c<col+span;c++){if(c>=cols||row>=rows||occupied[row,c])valid=false;else occupied[row,c]=true;}
      if(item is DashboardAccountTile)Check(span==1,"account stays one tile");
     }
     var forecast=Field<Border>(pet,"_dashboardResetTile");if(grid.Children.Contains(forecast))Check(Grid.GetRow(card.Content)==Grid.GetRow(forecast)&&Grid.GetColumn(card.Content)+Grid.GetColumnSpan(card.Content)==Grid.GetColumn(forecast),"Token precedes forecast without gap");
     Check(valid&&occupied.Cast<bool>().All(v=>v),"no holes or overlap for "+n+" accounts at width "+width);
     Check(tiles.Count==n,"filler never replaces monitored accounts");
     if(n==3&&width==1200)Check(Grid.GetColumnSpan(card.Content)==2&&grid.Children.Contains(Field<Border>(pet,"_dashboardResetTile")),"three accounts: reset plus double-width Token");
    }
   }
   invoke("ApplySnapshot",new object[]{controller.Snapshot});
   invoke("ShowPanel",new object[]{false});var anchor=Field<double>(pet,"_petLeft");pet.OpenPanelForTest();pet.UpdateLayout();var scale=Field<ScaleTransform>(pet,"_dashboardPanelScale");
   Check(scale.HasAnimatedProperties,"compact panel retains opening animation");CommitDesktop();Check(scale.ScaleY>0&&scale.ScaleY<1,"opening has a real expansion frame");
   for(int i=0;i<7;i++)CommitDesktop();Check(Math.Abs(scale.ScaleX-1)<.001&&Math.Abs(scale.ScaleY-1)<.001&&Math.Abs(Field<double>(pet,"_petLeft")-anchor)<.1,"opening settles without moving the pet anchor");
   invoke("ShowPanel",new object[]{false});Check(!scale.HasAnimatedProperties,"closing stops expansion clocks");
   motion.ReducedMotion=true;pet.OpenPanelForTest();Check(!scale.HasAnimatedProperties,"reduced motion shows the final grid immediately");
   pet.Close();
  }
 }

 // ---- 页签真实切换、重置挂载、今日行摘取 ----
 static void TabAndLayoutTests(){
  using(var controller=new PetController(true)){
   var card=new DashboardTokenCard(controller);
   var host=new Grid{Width=250,Height=250};
   host.Children.Add((FrameworkElement)card.Content);
   var window=new Window{Content=host,Width=280,Height=280,WindowStartupLocation=WindowStartupLocation.Manual,Left=-32000,Top=-32000,ShowInTaskbar=false,ShowActivated=false};
   window.Show();window.UpdateLayout();
   // Token 页默认，重置页签真实切换
   var resetContent=new TextBlock{Text="重置提醒挂载测试"};
   card.SetResetContent(resetContent);
   card.ShowPane(true);window.UpdateLayout();
   Check(card.ResetTab.Selected&&!card.TokenTab.Selected,"reset tab becomes selected");
   var resetPane=(Border)Field(card,"_resetPane");
   var tokenPane=(Grid)Field(card,"_tokenPane");
   Check(resetPane.Visibility==Visibility.Visible&&tokenPane.Visibility==Visibility.Collapsed,"reset pane shows while token pane hides");
   Check(VisualTreeHelper.GetParent(resetContent)==resetPane,"root content is actually mounted inside the reset pane");
   card.ShowPane(false);window.UpdateLayout();
   Check(tokenPane.Visibility==Visibility.Visible&&resetPane.Visibility==Visibility.Collapsed,"token pane returns after switching back");
   // 今日行摘取：TodayText 引用仍可用且可继续更新
   var todayRow=card.DetachTodayRow();
   Check(todayRow!=null&&VisualTreeHelper.GetParent(todayRow)==null,"today row detaches for root to rehost");
   card.Update(Snapshot("7d","day",7,11));
   Check(card.TodayText.Text.Length>0&&card.TodayText.Text!="未知","TodayText still updates after detach");
   Check(!tokenPane.Children.Contains(todayRow),"detached row is gone from the token pane");
   // Compact 142x136 tile must retain the full today line, including error states.
   var compact=new DashboardTokenCard(controller,true);host.Children.Clear();host.Width=142;host.Height=136;host.Children.Add(compact.Content);
   var huge=Snapshot("7d","day",7,11);huge.TodayTokens=Int64.MaxValue;
   foreach(var sample in new[]{Snapshot("7d","day",7,11),huge,TokenUsageSnapshot.Unavailable("7d","很长的错误说明，确保底部今日 Token 仍然完整可见。")}){
    compact.Update(sample);window.UpdateLayout();
    var row=(Grid)Field(compact,"_todayRow");var bottom=row.TranslatePoint(new Point(0,row.ActualHeight),compact.Content);
    Check(bottom.Y<=compact.Content.ActualHeight-5&&row.ActualHeight>10,"compact today footer stays inside padded tile");
    var textEnd=compact.TodayText.TranslatePoint(new Point(compact.TodayText.ActualWidth,compact.TodayText.ActualHeight),compact.Content);
    Check(textEnd.X<=compact.Content.ActualWidth-5&&textEnd.Y<=compact.Content.ActualHeight-5,"compact today value is fully visible");
   }
   // 时间刻度与来源 Tooltip 保留
   Check(!String.IsNullOrEmpty((string)card.TotalText.ToolTip)&&((string)card.TotalText.ToolTip).Contains("来源"),"total tooltip keeps source disclosure");
   window.Close();
  }
 }

}
