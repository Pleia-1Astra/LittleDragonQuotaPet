using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QuotaPet {
 public partial class PetWindow {
  readonly ScaleTransform _dashboardPanelScale=new ScaleTransform(1,1);
  readonly TranslateTransform _dashboardPanelOffset=new TranslateTransform();
  FrameworkElement _dashboardPanelContent;
  SolidColorBrush _dashboardPanelBackground;

  bool DashboardMotionEnabled {get{return !_motion.ReducedMotion;}}
  static void StartDashboardAnimation(IAnimatable target,DependencyProperty property,AnimationTimeline animation){
   var clock=(AnimationClock)animation.CreateClock(true);target.ApplyAnimationClock(property,clock);
   // Set the first frame immediately, including offscreen captures and an opening on a busy dispatcher.
   clock.Controller.Begin();clock.Controller.SeekAlignedToLastTick(TimeSpan.Zero,TimeSeekOrigin.BeginTime);
  }
  static DoubleAnimation DashboardEase(double from,double to,int milliseconds){return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(milliseconds)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};}

  void AnimateDashboardOpen(){
   ResetDashboardMotion();
   if(!DashboardMotionEnabled)return;
   // Expand from the edge nearest the pet without changing HWND bounds or the pet anchor.
   double x=Canvas.GetLeft(_bubble),y=Canvas.GetTop(_bubble);
   double petX=Canvas.GetLeft(_imageHost)+_petSize/2,petY=Canvas.GetTop(_imageHost)+_petSize/2;
   double width=Math.Max(1,_bubble.DesiredSize.Width),height=Math.Max(1,_bubble.DesiredSize.Height);
   _bubble.RenderTransformOrigin=new Point(Clamp((petX-x)/width,0,1),Clamp((petY-y)/height,0,1));
   var growX=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
   growX.KeyFrames.Add(new EasingDoubleKeyFrame(.40,KeyTime.FromTimeSpan(TimeSpan.Zero)));
   growX.KeyFrames.Add(new EasingDoubleKeyFrame(.98,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(290)),new CubicEase{EasingMode=EasingMode.EaseOut}));
   growX.KeyFrames.Add(new EasingDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(430)),new CubicEase{EasingMode=EasingMode.EaseOut}));
   StartDashboardAnimation(_dashboardPanelScale,ScaleTransform.ScaleXProperty,growX);
   StartDashboardAnimation(_dashboardPanelScale,ScaleTransform.ScaleYProperty,DashboardEase(.12,1,430));
   StartDashboardAnimation(_dashboardPanelOffset,TranslateTransform.YProperty,DashboardEase(_bubble.RenderTransformOrigin.Y>=.5?10:-10,0,430));
   StartDashboardAnimation(_bubble,UIElement.OpacityProperty,DashboardEase(.35,1,230));
   // Keep content hidden during the initial compact silhouette, then reveal its rows.
   var contentFade=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
   contentFade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.Zero)));
   contentFade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(100))));
   contentFade.KeyFrames.Add(new EasingDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)),new CubicEase{EasingMode=EasingMode.EaseOut}));
   StartDashboardAnimation(_dashboardPanelContent,UIElement.OpacityProperty,contentFade);
   StartDashboardAnimation(_dashboardPanelBackground,SolidColorBrush.ColorProperty,new ColorAnimation(DashboardTheme.CapsuleBg,DashboardTheme.CardBg,TimeSpan.FromMilliseconds(340)){FillBehavior=FillBehavior.Stop});
  }

  void ResetDashboardMotion(){
   if(_bubble!=null){_bubble.BeginAnimation(UIElement.OpacityProperty,null);_bubble.Opacity=1;}
   _dashboardPanelScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);_dashboardPanelScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
   _dashboardPanelOffset.BeginAnimation(TranslateTransform.YProperty,null);
   if(_dashboardPanelContent!=null)_dashboardPanelContent.BeginAnimation(UIElement.OpacityProperty,null);
   if(_dashboardPanelBackground!=null)_dashboardPanelBackground.BeginAnimation(SolidColorBrush.ColorProperty,null);
  }
 }
}
