using System;
using System.Windows;
namespace QuotaPet {
 // Injectable logical-coordinate monitor snapshot; tests can model login-time
 // display enumeration without changing the user's real monitor settings.
 public sealed class PositionDisplay {
  public string Name;public Rect Work;
  public bool IsValid {get{return !String.IsNullOrEmpty(Name)&&!Work.IsEmpty&&Work.Width>0&&Work.Height>0&&!Double.IsNaN(Work.X)&&!Double.IsNaN(Work.Y)&&!Double.IsInfinity(Work.X)&&!Double.IsInfinity(Work.Y)&&!Double.IsInfinity(Work.Width)&&!Double.IsInfinity(Work.Height);}}
 }
 public sealed class PetPlacement {
  public Rect Pet, Panel, Window;
  public static Rect RestoreAnchor(Rect work,double size,double x,double y){
   size=Math.Min(size,Math.Min(work.Width,work.Height));
   double left=work.Left+Clamp(x,0,1)*Math.Max(0,work.Width-size);
   double top=work.Top+Clamp(y,0,1)*Math.Max(0,work.Height-size);
   return new Rect(left,top,size,size);
  }
  // Return Empty when there is no collision-free position. Never cover the
  // panel or pet merely to keep a speech window visible on a cramped screen.
  public static Rect PlaceSpeech(Rect work,Rect pet,Size speech,Rect panel){
   double gap=8,w=speech.Width,h=speech.Height;
   if(work.Width<w+gap||work.Height<h+gap)return Rect.Empty;
   double preferredX=pet.Left+pet.Width*.5-w*.5;
   var points=new System.Collections.Generic.List<Point>();
   points.Add(new Point(preferredX,pet.Top-h-gap));
   points.Add(new Point(preferredX,pet.Bottom+gap));
   points.Add(new Point(pet.Right+gap,pet.Top+(pet.Height-h)*.5));
   points.Add(new Point(pet.Left-w-gap,pet.Top+(pet.Height-h)*.5));
   if(!panel.IsEmpty){
    points.Add(new Point(panel.Right+gap,pet.Top-h-gap));
    points.Add(new Point(panel.Left-w-gap,pet.Top-h-gap));
    points.Add(new Point(preferredX,panel.Top-h-gap));
    points.Add(new Point(preferredX,panel.Bottom+gap));
   }
   foreach(var point in points){
    var candidate=new Rect(Clamp(point.X,work.Left+4,work.Right-w-4),Clamp(point.Y,work.Top+4,work.Bottom-h-4),w,h);
    var safety=candidate;safety.Inflate(4,4);
    if(!safety.IntersectsWith(pet)&&(panel.IsEmpty||!safety.IntersectsWith(panel)))return candidate;
   }
   return Rect.Empty;
  }
  // All 7,440 bundled QPA frames have their first alpha > 8 at y >= 78/300.
  // Keep four DIP of extra safety and the existing image margins (17 top, 8 bottom).
  // A fixed envelope avoids per-frame scans/layout jitter and protects jump/look too.
  public static double VisibleTopInset(double size){return Math.Max(0,17+Math.Max(0,size-25)*78.0/300-4);}
  public bool PanelLeft;
  public static double Clamp(double x,double low,double high){return Math.Max(low,Math.Min(Math.Max(low,high),x));}
  // All inputs share the WPF system-DPI coordinate space, including negative origins.
  public static PetPlacement Calculate(Rect work,double left,double bottom,double size,double panelWidth,double panelHeight,bool shown,bool snap){
   size=Math.Min(size,Math.Min(work.Width,work.Height));
   left=Clamp(left,work.Left,work.Right-size);bottom=Clamp(bottom,work.Top+size,work.Bottom);
   if(snap){if(left-work.Left<18)left=work.Left;if(work.Right-left-size<18)left=work.Right-size;if(bottom-size-work.Top<18)bottom=work.Top+size;if(work.Bottom-bottom<18)bottom=work.Bottom;}
   var result=new PetPlacement();result.Pet=new Rect(left,bottom-size,size,size);
   panelWidth=Math.Min(panelWidth,Math.Max(0,work.Width-size-10));panelHeight=Math.Min(panelHeight,work.Height);
   double rightSpace=work.Right-(left+size),leftSpace=left-work.Left;
   result.PanelLeft=rightSpace<panelWidth+10&&leftSpace>rightSpace;
   double panelX=result.PanelLeft?left-panelWidth-10:left+size+10;
   panelX=Clamp(panelX,work.Left,work.Right-panelWidth);
   double panelY=Clamp(bottom-panelHeight,work.Top,work.Bottom-panelHeight);
   result.Panel=shown?new Rect(panelX,panelY,panelWidth,panelHeight):Rect.Empty;
   result.Window=shown?Rect.Union(result.Pet,result.Panel):result.Pet;
   return result;
  }
 }
}
