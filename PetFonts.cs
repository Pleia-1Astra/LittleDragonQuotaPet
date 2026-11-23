using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace QuotaPet {
 // App-local fonts: no Windows installation, downloads, timers or generated-font cache.
 // Font families are created once and reused. Full source files keep nickname coverage.
 // 同款预览（小黑盒 92bc72ae870f Wunsch2048 紫灰 UI，第三版 mockup）：
 // 数字/英文 Chakra Petch，中文 Noto Sans SC，缺失或损坏时回退系统字体。
 public static class PetFonts {
  static readonly Lazy<FontFamily> body=new Lazy<FontFamily>(delegate{return Compose("ChakraPetch-Regular.ttf","Chakra Petch","NotoSansSC-Medium.otf","Noto Sans SC");});
  static readonly Lazy<FontFamily> title=new Lazy<FontFamily>(delegate{return Compose("ChakraPetch-Medium.ttf","Chakra Petch Medium","NotoSansSC-Medium.otf","Noto Sans SC");});
  static readonly Lazy<FontFamily> display=new Lazy<FontFamily>(delegate{return Compose("ChakraPetch-SemiBold.ttf","Chakra Petch SemiBold","NotoSansSC-Medium.otf","Noto Sans SC");});
  public static FontFamily Body {get{return body.Value;}}
  public static FontFamily Title {get{return title.Value;}}
  public static FontFamily Display {get{return display.Value;}}
  public static FontFamily Digits {get{return display.Value;}}
  public static string DirectoryPath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fonts");}}
  static string Face(string file,string family){string path=Path.Combine(DirectoryPath,file);if(!File.Exists(path))throw new FileNotFoundException("App-local font missing",path);return new Uri(path).AbsoluteUri+"#"+family;}
  static FontFamily Compose(string latinFile,string latinFamily,string cjkFile,string cjkFamily) {
   try {
    string en=Face(latinFile,latinFamily),zh=Face(cjkFile,cjkFamily);
    // Validate that both files resolve before selecting them, instead of silently using a substituted face.
    foreach(string source in new[]{en,zh}){GlyphTypeface glyph;if(!new Typeface(new FontFamily(source),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal).TryGetGlyphTypeface(out glyph))throw new InvalidDataException("Invalid local font");}
    var family=new FontFamily();
    // Narrow latin ranges only: CJK, punctuation and supplement planes must not
    // be claimed by Chakra Petch, or Noto would never be selected for them.
    family.FamilyMaps.Add(new FontFamilyMap{Unicode="0000-024F,1E00-1EFF",Target=en});
    // Default map (full Unicode): bundled Noto Sans SC first, then system faces,
    // so CJK, CJK punctuation and supplement han stay readable with full fallback.
    family.FamilyMaps.Add(new FontFamilyMap{Target=zh+", Microsoft YaHei UI, Segoe UI"});
    return family;
   }catch{return new FontFamily("Microsoft YaHei UI, Segoe UI");}
  }
  public static void Apply(Window window) {
   window.FontFamily=Body;
   var text=new Style(typeof(TextBlock));text.Setters.Add(new Setter(TextBlock.FontFamilyProperty,Body));
   foreach(var weight in new[]{FontWeights.SemiBold,FontWeights.Bold,FontWeights.DemiBold,FontWeights.Medium}){
    var trigger=new Trigger{Property=TextBlock.FontWeightProperty,Value=weight};trigger.Setters.Add(new Setter(TextBlock.FontFamilyProperty,Title));text.Triggers.Add(trigger);
   }
   foreach(var weight in new[]{FontWeights.ExtraBold,FontWeights.Black,FontWeights.ExtraBlack}){
    var trigger=new Trigger{Property=TextBlock.FontWeightProperty,Value=weight};trigger.Setters.Add(new Setter(TextBlock.FontFamilyProperty,Display));text.Triggers.Add(trigger);
   }
   window.Resources[typeof(TextBlock)]=text;
  }
 }
}
