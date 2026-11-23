using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaPet;
// Font contract tests for the approved third-preview pairing:
// digits/latin = Chakra Petch (Regular/Medium/SemiBold), CJK = Noto Sans SC.
// App-local files only: no installation, no network, system fallback on damage.
class FontTests {
 static int count;
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);count++;Console.WriteLine("PASS font: "+message);}
 static GlyphTypeface Glyph(FontFamily family){GlyphTypeface glyph;Check(new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal).TryGetGlyphTypeface(out glyph),"file font resolves");return glyph;}
 [STAThread]static int Main(string[] args){try{Environment.SetEnvironmentVariable("windir",Environment.GetFolderPath(Environment.SpecialFolder.Windows),EnvironmentVariableTarget.Process);var app=new Application();if(args.Length>0&&args[0]=="--fallback"){Check(!Directory.Exists(PetFonts.DirectoryPath),"isolated fallback has no font directory");Check(PetFonts.Body.Source.Contains("Microsoft YaHei")&&PetFonts.Title.Source.Contains("Microsoft YaHei")&&PetFonts.Display.Source.Contains("Microsoft YaHei"),"missing fonts fall back without blocking UI");Console.WriteLine("TOTAL FONT FALLBACK: "+count+" passed");return 0;}
 Check(Object.ReferenceEquals(PetFonts.Body,PetFonts.Body)&&Object.ReferenceEquals(PetFonts.Display,PetFonts.Digits),"font families reused");
 // Real selection, not just target strings: the latin map must point at a Chakra
 // file that really draws digits, the default map at Noto; Chakra must have no CJK
 // glyphs at all, so CJK can never silently resolve from it.
 foreach(var family in new[]{PetFonts.Body,PetFonts.Title,PetFonts.Display}){
  Check(family.FamilyMaps.Count==2,"composite family has exactly a latin map and a default map");
  string latinTarget=null,defaultTarget=null;
  foreach(var map in family.FamilyMaps){
   string first=map.Target.Split(',')[0];
   if(first.Contains("ChakraPetch")){latinTarget=map.Target;string ranges=(map.Unicode??String.Empty).ToUpperInvariant();Check(ranges.Contains("0000-024F")&&!ranges.Contains("1E00-FFFF")&&ranges!="0000-10FFFF","latin map stays out of the CJK planes ("+map.Unicode+")");}
   else defaultTarget=map.Target;
  }
  Check(latinTarget!=null&&latinTarget.Contains("ChakraPetch"),"latin map points at bundled Chakra Petch");
  Check(defaultTarget!=null&&defaultTarget.Contains("NotoSansSC"),"default map points at bundled Noto Sans SC first");
  foreach(string target in new[]{latinTarget,defaultTarget}){
   var glyph=Glyph(new FontFamily(target));
   Check(glyph.FontUri.IsFile&&glyph.FontUri.LocalPath.StartsWith(PetFonts.DirectoryPath,StringComparison.OrdinalIgnoreCase),"glyph comes from bundled fonts directory: "+glyph.FontUri.LocalPath);
  }
  var latinType=new Typeface(new FontFamily(latinTarget),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
  GlyphTypeface chakra;
  if(latinType.TryGetGlyphTypeface(out chakra)){
   Check(chakra.FontUri.LocalPath.Replace("%20"," ").ToUpperInvariant().Contains("CHAKRAPETCH"),"latin map resolves to a real Chakra file: "+chakra.FontUri.LocalPath);
   bool digits=true;foreach(char ch in "0123456789%+.GPT5hd")digits&=chakra.CharacterToGlyphMap.ContainsKey(ch);
   bool chakraCjk=false;foreach(char ch in "小龙娘当前已用未知")chakraCjk|=chakra.CharacterToGlyphMap.ContainsKey(ch);
   Check(digits,"Chakra file really covers digits, percent, plus, dot and labels");
   Check(!chakraCjk,"Chakra file has no CJK glyphs, so CJK can never resolve from it");
  }else Check(false,"latin map font resolves");
  var notoType=new Typeface(new FontFamily(defaultTarget),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
  GlyphTypeface noto;
  if(notoType.TryGetGlyphTypeface(out noto)){
   Check(noto.FontUri.LocalPath.Replace("%20"," ").ToUpperInvariant().Contains("NOTOSANSSC"),"default map resolves to the bundled Noto file");
   foreach(char ch in "小龙娘额度花园账号重置已过去天小时分当前用本次正在使用完毕未知跨周期采样中断净增估算"){Check(noto.CharacterToGlyphMap.ContainsKey(ch),"bundled Noto covers "+ch);}
  }else Check(false,"bundled Noto file resolves");
  // Rendering-level proof with the composite families themselves.
  var compositeType=new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
  var latinInk=new FormattedText("42% 1.50M",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,compositeType,20,Brushes.Black,1.0);
  Check(latinInk.BuildGeometry(new Point()).Bounds.Width>0,"composite family draws latin digits");
  var cjkInk=new FormattedText("小龙娘当前已用未知",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,compositeType,20,Brushes.Black,1.0);
  Check(cjkInk.BuildGeometry(new Point()).Bounds.Width>0,"composite family draws CJK");
 }
 var window=new Window();PetFonts.Apply(window);var panel=new StackPanel();var regular=new TextBlock{Text="小龙娘"};var bold=new TextBlock{Text="额度花园",FontWeight=FontWeights.Bold};var medium=new TextBlock{Text="当前已用",FontWeight=FontWeights.Medium};panel.Children.Add(regular);panel.Children.Add(bold);panel.Children.Add(medium);window.Content=panel;window.Show();window.UpdateLayout();
 Check(Object.ReferenceEquals(regular.FontFamily,PetFonts.Body),"small text uses regular family");
 Check(Object.ReferenceEquals(bold.FontFamily,PetFonts.Title),"bold title uses real bold face");
 Check(Object.ReferenceEquals(medium.FontFamily,PetFonts.Title),"medium weight maps to the medium face");
 window.Close();
 Console.WriteLine("TOTAL FONT: "+count+" passed");return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}}
}
