using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace QuotaPet {
 // 契约类型（UI 只读）。数字为 null 表示未知；服务器明确返回 0 才是已知的 0。
 // 数据只来自 Sub2API 管理端只读接口的用量日志聚合，不读取本机 Codex 日志，也不用额度推算 Token。
 public sealed class TokenUsagePoint {
  public DateTime Day;   // 日桶：当天 00:00；小时桶：该小时起始时间（站点本地日历口径）
  public long Tokens;    // 与站点 total_tokens 同口径：input+output+cache_creation+cache_read
 }
 public sealed class TokenUsageSnapshot {
  public bool IsAvailable;
  public string Error;
  public string Range;         // 本次查询的时间范围（all/30d/7d/24h）
  public long? TotalTokens;    // 未知为 null，绝不用 0 冒充
  public long? TodayTokens;    // 站点本地"今天"的用量，与柱图同源
  public DateTimeOffset? UpdatedAt;
  public List<TokenUsagePoint> Points; // 柱图数据；TotalTokens 恒等于 Points 之和
  // 以下为扩展字段（不改变上面的既定契约）：来源与完整性标注。
  public string Source;
  public string Granularity;   // day / hour，柱图桶粒度
  public bool IsComplete;      // 全部监测账号成功、全部行可解析、且历史边界可验证
  public bool IsPartial;       // 部分账号失败或部分行不可解析：数字只含已成功部分
  public bool IsDemo;          // 隔离演示使用的虚构数据
  public string Timezone;      // 查询边界与“今日”口径：恒为 UTC
  public DateTime? RangeStart, RangeEnd;   // 本次实际查询的日期窗口（含）
  public DateTime? AnchorHour; // 仅 24h：固定锚定的 UTC 当前整点（窗口 anchor-23h..anchor）
  public int OutOfWindowBuckets; // 超出请求/展示窗口而被排除的桶数（时区错位或站点异常）
  public bool HistoryClipped;  // 最早数据点落在“全部”下限：早于它的记录可能被截断
  public int AccountsQueried, AccountsSucceeded, AccountsFailed;
  public int UnreadableRows, MismatchRows;
  public DateTime? CoverageStart, CoverageEnd;
  public TokenUsageSnapshot(){ Points=new List<TokenUsagePoint>(); Source=TokenUsageApi.TrendSource; Timezone=TokenRanges.QueryTimezone; }
  internal static TokenUsageSnapshot Unavailable(string range,string error){
   return new TokenUsageSnapshot{Range=range,IsAvailable=false,Error=error,IsComplete=false};
  }
  // 隔离演示：整套数字都是虚构的，只在 --demo 进程内出现，绝不联网。
  internal static TokenUsageSnapshot Demo(string range,DateTime utcNow){
   string canonical=TokenRanges.Normalize(range);if(canonical==null)canonical="7d";
   var window=TokenRanges.Plan(canonical,utcNow);
   DateTime today=window.Today;
   DateTime end=window.Hourly?window.NowHour:today;
   int count=window.Hourly?TokenRanges.HourBucketCount:canonical=="30d"?30:canonical=="7d"?7:60;
   var snapshot=new TokenUsageSnapshot{Range=canonical,Granularity=window.Granularity,IsAvailable=true,IsDemo=true,IsComplete=false,IsPartial=false,Source="演示数据（虚构 · 未连接站点 · UTC 口径）",RangeStart=window.StartDate,RangeEnd=window.EndDate,UpdatedAt=DateTimeOffset.Now,AccountsQueried=3,AccountsSucceeded=3};
   if(window.Hourly)snapshot.AnchorHour=window.NowHour;
   long total=0,todaySum=0;
   for(int i=0;i<count;i++){
    DateTime day=window.Hourly?end.AddHours(i-(count-1)):end.AddDays(i-(count-1));
    long tokens=(long)((i*7919)%41000)+9000;
    total+=tokens;if(day.Date==today.Date)todaySum+=tokens;
    snapshot.Points.Add(new TokenUsagePoint{Day=day,Tokens=tokens});
   }
   snapshot.TotalTokens=total;
   snapshot.TodayTokens=todaySum;
   snapshot.CoverageStart=snapshot.Points[0].Day;
   snapshot.CoverageEnd=snapshot.Points[snapshot.Points.Count-1].Day;
   snapshot.Error="演示数据 · 虚构的 Token 用量，未连接站点。";
   return snapshot;
  }
 }
 // 已核实：backend/internal/server/routes/admin.go:289 → dashboard.GET("/trend", GetUsageTrend)
 // 参数与响应见 backend/internal/handler/admin/dashboard_handler.go:205 与 usagestats.TrendDataPoint。
 public static class TokenUsageApi {
  public const string TrendPath="/admin/dashboard/trend";
  // 来源与口径写进快照：边界与“今日”统一 UTC；桶标签由站点数据库会话时区生成。
  public const string TrendSource="Sub2API GET /api/v1/admin/dashboard/trend（UTC 日界；桶标签为站点数据库会话时区）";
  // 只读 GET；start_date/end_date 含末日；account_id 只填一个监测账号。
  // timezone=UTC：Go time.LoadLocation("UTC") 有效，不接受 Windows 时区名。
  public static string TrendQuery(TokenWindow window,int accountId,string timezone){
   if(window==null)throw new ArgumentNullException("window");
   string zone=String.IsNullOrWhiteSpace(timezone)?window.Timezone:timezone.Trim();
   string path=TrendPath
    +"?granularity="+(window.Hourly?"hour":"day")
    +"&start_date="+window.StartDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)
    +"&end_date="+window.EndDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)
    +"&account_id="+accountId.ToString(CultureInfo.InvariantCulture);
   if(!String.IsNullOrWhiteSpace(zone))path+="&timezone="+Uri.EscapeDataString(zone);
   return path;
  }
 }
 // 一次查询的窗口计划：日期边界、桶粒度、是否需要从最早数据点起补零。
 public sealed class TokenWindow {
  public string Range;
  public string Granularity;
  public DateTime StartDate,EndDate,Today;
  public bool Hourly;
  public bool FillFromEarliest;
  public DateTime NowHour;   // 仅 24h：UTC 当前整点锚点
  public string Timezone;
  public TokenWindow(){ Timezone=TokenRanges.QueryTimezone; }
 }
 public static class TokenRanges {
  public static readonly string[] Supported={ "all","30d","7d","24h" };
  // 站点没有 "all" 预设，用它作为"全部"的查询下界；若最早数据点正好落在下界，标记历史可能被截断。
  public static readonly DateTime AllFloor=new DateTime(2020,1,1);
  public const string QueryTimezone="UTC";
  public const int HourBucketCount=24;   // 24h = 最近 24 个整点小时桶，而不是跨两个自然日
  public const int MaxAccounts=40;       // 单次刷新的账号上限：超出直接明确不可用，不发无界请求
  public static string Normalize(string range){
   if(range==null)return null;
   string value=range.Trim().ToLowerInvariant();
   for(int i=0;i<Supported.Length;i++)if(Supported[i]==value)return value;
   return null;
  }
  // utcNow 必须是完整 UTC 时刻（DateTime.UtcNow / TokenClock().UtcDateTime），不能用 .Date：
  // 24h 窗口锚定“当前整点”，否则窗口会随最后一个有用量的时间漂移。
  public static TokenWindow Plan(string range,DateTime utcNow){
   string canonical=Normalize(range);
   if(canonical==null)throw new ApiFailure("不支持的 Token 统计时间范围。");
   DateTime today=utcNow.Date;
   if(canonical=="24h")return new TokenWindow{Range=canonical,Granularity="hour",Hourly=true,StartDate=today.AddDays(-1),EndDate=today,Today=today,NowHour=new DateTime(utcNow.Year,utcNow.Month,utcNow.Day,utcNow.Hour,0,0)};
   if(canonical=="7d")return new TokenWindow{Range=canonical,Granularity="day",StartDate=today.AddDays(-6),EndDate=today,Today=today};
   if(canonical=="30d")return new TokenWindow{Range=canonical,Granularity="day",StartDate=today.AddDays(-29),EndDate=today,Today=today};
   DateTime start=today<AllFloor?today:AllFloor;
   return new TokenWindow{Range=canonical,Granularity="day",FillFromEarliest=true,StartDate=start,EndDate=today,Today=today};
  }
 }
 // 单账号的一次统计结果；Error 非空即该账号失败（缺失不会被当作 0）。
 internal sealed class TokenAccountResult {
  public int AccountId;public string Name;public List<TokenUsagePoint> Points;
  public string Error;public int UnreadableRows,MismatchRows;
  public bool Ok{get{return String.IsNullOrEmpty(Error);}}
  public TokenAccountResult(){Points=new List<TokenUsagePoint>();}
 }
 // 解析 data.trend：每行 date + total_tokens；缺 total_tokens 时用四个分量求和；
 // 两者都在但不一致时保留 total_tokens 并记入 MismatchRows；无法判定的一律排除并计入 UnreadableRows。
 internal static class TokenTrendParser {
  internal const long MaxPlausibleTokens=1000000000000000L;
  internal static List<TokenUsagePoint> Parse(Dictionary<string,object> data,out int unreadableRows,out int mismatchRows,out string error){
   unreadableRows=0;mismatchRows=0;error=null;
   var points=new List<TokenUsagePoint>();
   if(data==null){error="统计接口返回结构不正确。";return points;}
   object rows;
   if(!data.TryGetValue("trend",out rows)||rows==null||rows is string||!(rows is IEnumerable)){error="统计接口未返回 trend 数组，站点版本可能不支持 Token 统计。";return points;}
   foreach(object item in (IEnumerable)rows){
    var row=item as Dictionary<string,object>;
    if(row==null){unreadableRows++;continue;}
    DateTime day;
    if(!TryParseDay(Sub2Client.Text(row,"date"),out day)){unreadableRows++;continue;}
    long tokens;bool mismatch;
    if(!TryReadTokens(row,out tokens,out mismatch)){unreadableRows++;continue;}
    if(mismatch)mismatchRows++;
    points.Add(new TokenUsagePoint{Day=day,Tokens=tokens});
   }
   if(points.Count==0&&unreadableRows>0)error="统计行全部无法解析（"+unreadableRows.ToString(CultureInfo.InvariantCulture)+" 行），不生成数字。";
   return points;
  }
  internal static bool TryParseDay(string text,out DateTime day){
   day=default(DateTime);
   if(String.IsNullOrWhiteSpace(text))return false;
   string value=text.Trim();
   if(DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day))return true;
   if(DateTime.TryParseExact(value,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out day))return true;
   if(DateTime.TryParseExact(value,"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out day)){day=new DateTime(day.Year,day.Month,day.Day,day.Hour,day.Minute,0);return true;}
   if(DateTime.TryParseExact(value,"yyyy-MM-ddTHH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out day)){day=new DateTime(day.Year,day.Month,day.Day,day.Hour,day.Minute,0);return true;}
   return false;
  }
  internal static bool TryReadTokens(Dictionary<string,object> row,out long tokens,out bool mismatch){
   tokens=0;mismatch=false;
   long total,parts;
   bool hasTotal=TryCount(row,"total_tokens",out total);
   bool hasParts=TryParts(row,out parts);
   if(hasTotal&&hasParts){mismatch=total!=parts;tokens=total;return true;}
   if(hasTotal){tokens=total;return true;}
   if(hasParts){tokens=parts;return true;}
   return false;
  }
  static bool TryCount(Dictionary<string,object> row,string field,out long value){
   value=0;
   string text=Sub2Client.Text(row,field);
   if(String.IsNullOrWhiteSpace(text))return false;
   if(!Int64.TryParse(text,NumberStyles.Integer|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value))return false;
   return value>=0&&value<=MaxPlausibleTokens;
  }
  static bool TryParts(Dictionary<string,object> row,out long sum){
   sum=0;long input,output,creation,read;
   if(!TryCount(row,"input_tokens",out input))return false;
   if(!TryCount(row,"output_tokens",out output))return false;
   if(!TryCount(row,"cache_creation_tokens",out creation))return false;
   if(!TryCount(row,"cache_read_tokens",out read))return false;
   sum=input+output+creation+read;
   return sum<=MaxPlausibleTokens;
  }
 }
 // 合并多个监测账号：按桶求和（同日跨账号去重合并）、窗口内补 0、今日取同一序列；
 // 任一账号失败则为"部分结果"，全部失败则不可用且数字为 null。
 internal static class TokenUsageAggregator {
  internal static TokenUsageSnapshot Combine(List<TokenAccountResult> results,TokenWindow window,DateTimeOffset updatedAt,int queried){
   var snapshot=new TokenUsageSnapshot{Range=window.Range,Granularity=window.Granularity,RangeStart=window.StartDate,RangeEnd=window.EndDate,UpdatedAt=updatedAt,AccountsQueried=queried};
   if(results==null)results=new List<TokenAccountResult>();
   var sums=new SortedDictionary<DateTime,long>();
   var errors=new List<string>();
   int succeeded=0;
   // 24h 固定锚定 UTC 当前整点：窗口不随“最后一个有用量的时间”漂移。
   DateTime anchor=window.Hourly?AnchorHour(window):DateTime.MinValue;
   DateTime oldest=window.Hourly?anchor.AddHours(-(TokenRanges.HourBucketCount-1)):DateTime.MinValue;
   if(window.Hourly)snapshot.AnchorHour=anchor;
   foreach(var result in results){
    snapshot.UnreadableRows+=result.UnreadableRows;snapshot.MismatchRows+=result.MismatchRows;
    if(!result.Ok){
     errors.Add((String.IsNullOrEmpty(result.Name)?"账号 "+result.AccountId.ToString(CultureInfo.InvariantCulture):result.Name)+"："+result.Error);
     continue;
    }
    succeeded++;
    foreach(var point in result.Points){
     if(window.Hourly){
      // 未来桶（或桶标签时区与 UTC 不一致导致的错位桶）必须显式计数，不能静默丢弃。
      if(point.Day>anchor){snapshot.OutOfWindowBuckets++;continue;}
      if(point.Day<window.StartDate.Date){snapshot.OutOfWindowBuckets++;continue;}
      if(point.Day<oldest)continue;   // 查询覆盖两天但只展示最近 24 个整点桶：属设计内裁剪
     }else{
      if(point.Day.Date<window.StartDate.Date||point.Day.Date>window.EndDate.Date){snapshot.OutOfWindowBuckets++;continue;}
     }
     long current;
     if(sums.TryGetValue(point.Day,out current))sums[point.Day]=current+point.Tokens;else sums[point.Day]=point.Tokens;
    }
   }
   snapshot.AccountsSucceeded=succeeded;
   snapshot.AccountsFailed=Math.Max(0,queried-succeeded);
   if(succeeded==0){
    snapshot.IsAvailable=false;
    snapshot.IsPartial=false;
    snapshot.IsComplete=false;
    snapshot.Error=errors.Count==0?"没有可用的 Token 统计结果。":"Token 统计不可用："+String.Join("；",Limit(errors,2));
    return snapshot;
   }
   var points=new List<TokenUsagePoint>();
   long total=0,today=0;
   if(window.Hourly){
    // 固定 24 个整点桶（anchor-23h .. anchor）：空结果也补 0，柱图与合计同源且不漂移。
    for(int i=TokenRanges.HourBucketCount-1;i>=0;i--){
     DateTime hour=anchor.AddHours(-i);long value;
     if(!sums.TryGetValue(hour,out value))value=0;
     points.Add(new TokenUsagePoint{Day=hour,Tokens=value});
     total+=value;if(hour.Date==window.Today.Date)today+=value;
    }
   }else{
    var ordered=new List<DateTime>(sums.Keys);
    DateTime first=window.FillFromEarliest?(ordered.Count>0?ordered[0].Date:window.EndDate.Date):window.StartDate.Date;
    if(first>window.EndDate.Date)first=window.EndDate.Date;
    for(DateTime day=first;day<=window.EndDate.Date;day=day.AddDays(1)){
     long value;
     if(!sums.TryGetValue(day,out value))value=0;
     points.Add(new TokenUsagePoint{Day=day,Tokens=value});
     total+=value;if(day.Date==window.Today.Date)today+=value;
    }
   }
   snapshot.Points=points;
   snapshot.TotalTokens=total;
   snapshot.TodayTokens=today;
   snapshot.IsAvailable=true;
   if(points.Count>0){snapshot.CoverageStart=points[0].Day;snapshot.CoverageEnd=points[points.Count-1].Day;}
   bool historyClipped=window.FillFromEarliest&&points.Count>0&&points[0].Day.Date==TokenRanges.AllFloor.Date;
   snapshot.HistoryClipped=historyClipped;
   // 账号失败、行不可解析、行内数字不一致、桶越界都算“统计异常”：只给部分结果，不冒充完整。
   snapshot.IsPartial=snapshot.AccountsFailed>0||snapshot.UnreadableRows>0||snapshot.MismatchRows>0||snapshot.OutOfWindowBuckets>0;
   bool historyUnverified=window.FillFromEarliest;
   snapshot.IsComplete=!snapshot.IsPartial&&!historyUnverified;
   var notes=new List<string>();
   if(snapshot.IsPartial){
    var parts=new List<string>();
    if(snapshot.AccountsFailed>0)parts.Add(snapshot.AccountsFailed.ToString(CultureInfo.InvariantCulture)+"/"+queried.ToString(CultureInfo.InvariantCulture)+" 个监测账号统计失败，合计只含成功账号"+(errors.Count>0?"（"+String.Join("；",Limit(errors,2).ToArray())+"）":""));
    if(snapshot.UnreadableRows>0)parts.Add(snapshot.UnreadableRows.ToString(CultureInfo.InvariantCulture)+" 行统计无法解析且未计入（不计为 0）");
    if(snapshot.MismatchRows>0)parts.Add(snapshot.MismatchRows.ToString(CultureInfo.InvariantCulture)+" 行 total_tokens 与四个分量不一致，按站点 total_tokens 计（站点侧数据异常）");
    if(snapshot.OutOfWindowBuckets>0)parts.Add(snapshot.OutOfWindowBuckets.ToString(CultureInfo.InvariantCulture)+" 个桶落在请求窗口之外已排除（可能是站点桶标签时区与 UTC 不一致）");
    notes.Add("部分统计："+String.Join("；",parts.ToArray())+"。");
   }
   if(historyUnverified)notes.Add("“全部”从 "+TokenRanges.AllFloor.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+"（UTC）起算，无法确认站点更早是否还有记录。"+(historyClipped?"最早数据点正好落在下限，历史很可能被截断。":null));
   snapshot.Error=notes.Count==0?null:String.Join(" ",notes.ToArray());
   return snapshot;
  }
  static DateTime AnchorHour(TokenWindow window){
   if(window.NowHour!=DateTime.MinValue)return window.NowHour;
   return window.EndDate.Date; // 防御：未提供锚点时退到查询末日零点
  }
  static List<string> Limit(List<string> items,int max){
   return items.Count<=max?items:items.GetRange(0,max);
  }
 }
 // 取数层：只发只读 GET（复用 Sub2Client：系统证书、禁重定向、20s 超时、2MB 上限、站点绑定）。
 internal sealed class TokenUsageSource {
  readonly Func<string,CancellationToken,Task<Dictionary<string,object>>> get;
  readonly string timezone;
  internal TokenUsageSource(Func<string,CancellationToken,Task<Dictionary<string,object>>> get,string timezone){
   if(get==null)throw new ArgumentNullException("get");
   this.get=get;this.timezone=timezone;
  }
  internal async Task<TokenAccountResult> FetchAsync(int accountId,string name,TokenWindow window,CancellationToken token){
   var result=new TokenAccountResult{AccountId=accountId,Name=name};
   try{
    string path=TokenUsageApi.TrendQuery(window,accountId,timezone);
    var data=await get(path,token).ConfigureAwait(false);
    int unreadable,mismatch;string error;
    result.Points=TokenTrendParser.Parse(data,out unreadable,out mismatch,out error);
    result.UnreadableRows=unreadable;result.MismatchRows=mismatch;result.Error=error;
   }catch(OperationCanceledException){throw;}
   catch(Exception ex){
    string message=PetController.SafeError(ex);
    if(message!=null&&message.IndexOf("404",StringComparison.Ordinal)>=0)message="站点未提供 Token 统计接口（404），该版本无法统计；不会改用本机日志或额度推算代替。";
    result.Error=message;
   }
   return result;
  }
 }
}
