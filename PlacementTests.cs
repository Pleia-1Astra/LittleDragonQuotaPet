using System;
using System.Windows;
using QuotaPet;
class PlacementTests {
 static int n;static void Check(bool ok,string name){if(!ok)throw new Exception(name);n++;Console.WriteLine("PASS: "+name);}
 static int Main(){try{
  foreach(var work in new[]{new Rect(0,0,2560,1392),new Rect(-1920,191,1920,1032),new Rect(2560,0,1920,1080),new Rect(0,-1080,1920,1080)}){
   foreach(double left in new[]{work.Left,work.Right-210}){
    var p=PetPlacement.Calculate(work,left,work.Bottom,210,360,600,true,false);
    Check(p.Pet.Left==left&&p.Pet.Bottom==work.Bottom,"expanded panel preserves character edge "+left);
    Check(work.Contains(p.Window)&&work.Contains(p.Panel),"panel stays within selected monitor "+left);
    var hidden=PetPlacement.Calculate(work,p.Pet.Left,p.Pet.Bottom,210,360,600,false,false);
    Check(hidden.Pet==p.Pet,"collapse never displaces pet "+left);
    Check(p.PanelLeft==(left>work.Left),"panel flips away from screen edge "+left);
   }
   var top=PetPlacement.Calculate(work,work.Left,work.Top+210,210,360,600,true,false);
   Check(top.Pet.Top==work.Top&&top.Panel.Top==work.Top,"top edge independent of taller panel");
   var snap=PetPlacement.Calculate(work,work.Right-219,work.Bottom-8,210,360,600,true,true);
   Check(snap.Pet.Right==work.Right&&snap.Pet.Bottom==work.Bottom,"snap uses pet not combined window");
  }
  foreach(var work in new[]{new Rect(0,0,580,1080),new Rect(-1920,191,1920,1032),new Rect(0,-1080,1920,1080),new Rect(0,0,800,600)}){
   foreach(double x in new[]{work.Left,work.Right-210})foreach(double bottom in new[]{work.Top+210,work.Bottom}){
    var p=PetPlacement.Calculate(work,x,bottom,210,360,600,true,false);
    var speech=PetPlacement.PlaceSpeech(work,p.Pet,new Size(300,255),p.Panel);
    Check(speech.IsEmpty||work.Contains(speech),"speech fully inside work area");
    Check(speech.IsEmpty||!speech.IntersectsWith(p.Panel)&&!speech.IntersectsWith(p.Pet),"speech never overlaps quota panel or pet at monitor edges");
    var standalone=PetPlacement.PlaceSpeech(work,p.Pet,new Size(300,255),Rect.Empty);
    Check(standalone.IsEmpty||!standalone.IntersectsWith(p.Pet),"standalone speech does not obscure pet");
   }
   var anchor=PetPlacement.RestoreAnchor(work,210,.37,.61);
   Check(Math.Abs(anchor.Left-(work.Left+(work.Width-210)*.37))<.001&&Math.Abs(anchor.Bottom-(work.Top+210+(work.Height-210)*.61))<.001,"saved normalized anchor restores including negative origin");
   Check(work.Contains(PetPlacement.RestoreAnchor(work,210,1,1)),"restored anchor clamped on changed monitor dimensions");
  }
  var fullPet=new Rect(600,600,210,210);var visiblePet=new Rect(600,680,210,130);
  var oldGap=PetPlacement.PlaceSpeech(new Rect(0,0,1500,1000),fullPet,new Size(300,255),Rect.Empty);
  var closeGap=PetPlacement.PlaceSpeech(new Rect(0,0,1500,1000),visiblePet,new Size(280,213),Rect.Empty);
  Check(Math.Abs(visiblePet.Top-closeGap.Bottom-8)<.001&&closeGap.Bottom>oldGap.Bottom+70,"silhouette placement closes transparent top padding with fixed 8px gap");
  var safePanel=new Rect(220,360,360,600);var avoidClose=PetPlacement.PlaceSpeech(new Rect(0,0,1500,1000),visiblePet,new Size(280,213),safePanel);
  Check(!avoidClose.IsEmpty&&!avoidClose.IntersectsWith(safePanel),"close silhouette placement retains quota panel avoidance");
  var crowded=PetPlacement.PlaceSpeech(new Rect(0,0,580,600),new Rect(370,390,210,210),new Size(300,255),new Rect(0,0,360,600));
  Check(crowded.IsEmpty,"insufficient room defers speech instead of covering panel");
  var portrait=PetPlacement.Calculate(new Rect(0,0,580,1080),370,1030,210,360,550,true,false);
  var portraitSpeech=PetPlacement.PlaceSpeech(new Rect(0,0,580,1080),portrait.Pet,new Size(300,255),portrait.Panel);
  Check(!portraitSpeech.IsEmpty&&!portraitSpeech.IntersectsWith(portrait.Panel),"portrait screenshot layout finds non-overlapping position");
  var small=PetPlacement.Calculate(new Rect(-100,0,300,180),-100,180,210,360,600,true,true);
  Check(small.Window.Width<=300&&small.Window.Height<=180,"small work area bounded without negative dimensions");
  Console.WriteLine("TOTAL PLACEMENT: "+n+" passed");return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}}
}
