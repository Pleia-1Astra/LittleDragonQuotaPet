using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// Lightweight, read-only public Codex reset information service.
// Sources are public JSON endpoints only. No account credentials, no browser, no X API,
// no AI inference. C# 5 / .NET Framework 4.8. Only System.Web.Extensions is used for JSON.
namespace QuotaPet {
 public enum ResetKind { Unknown = 0, Regular = 1, Banked = 2, Compensation = 3, Mixed = 4 }
 public enum ResetScope { Unspecified = 0, Broad = 1, Limited = 2 }
 public enum ResetProvenance { Unknown = 0, XPost = 1, Observed = 2 }
 public enum ResetConfidence { None = 0, Ambiguous = 1, Observed = 2, Reported = 3, Confirmed = 4 }
 public enum ResetPreviewKind { Unknown = 0, ExplicitTime = 1, DateOnly = 2, Expired = 3, Observation = 4 }

 public sealed class ResetEntry {
  public string Id { get; set; }
  public ResetKind Kind { get; set; }
  public ResetScope Scope { get; set; }
  public ResetProvenance Provenance { get; set; }
  public ResetConfidence Confidence { get; set; }
  // Announcement / archive observation publication time. Never an account reset time.
  public DateTimeOffset PublishedAtUtc { get; set; }
  public string Title { get; set; }
  public string Summary { get; set; }
  public string SourceExcerpt { get; set; }
  public string SourceUrl { get; set; }
  // Upstream wording looks like a completion claim, but upstream does not designate this
  // entry as its latest confirmed reset, so confidence stays conservative.
  public bool CompletionWording { get; set; }
  public bool SharedAcrossProviders { get; set; }
  public bool FromPrimary { get; set; }
  public bool FromSecondary { get; set; }

  public bool HasPublishTime { get { return PublishedAtUtc > DateTimeOffset.MinValue.AddYears(20); } }
  public bool IsObserved { get { return Provenance == ResetProvenance.Observed; } }

  // A direct-reset claim that is not merely an archive observation and has at least a
  // credible publication time. It is still an announcement, not proof for your account.
  public bool IsDirectReset {
   get { return Kind == ResetKind.Regular && Provenance != ResetProvenance.Observed && Confidence >= ResetConfidence.Reported; }
  }
  public bool IsConfirmedDirectReset {
   get { return Kind == ResetKind.Regular && Provenance != ResetProvenance.Observed && Confidence == ResetConfidence.Confirmed; }
  }

  public string KindLabel {
   get {
    switch (Kind) {
     case ResetKind.Regular: return "直接用量重置公告";
     case ResetKind.Banked: return "备用（可兑换）重置额度";
     case ResetKind.Compensation: return "定向补偿额度";
     case ResetKind.Mixed: return "重置 + 备用额度";
     default: return "未分类公告";
    }
   }
  }

  public string ConfidenceLabel {
   get {
    switch (Confidence) {
     case ResetConfidence.Confirmed: return "上游已确认为一次完成的直接重置";
     case ResetConfidence.Reported: return "上游公告表述，未见完成确认";
     case ResetConfidence.Observed: return "归档观测记录，非完成确认";
     case ResetConfidence.Ambiguous: return "来源信息不足";
     default: return "无";
    }
   }
  }

  public string Relation {
   get {
    string text = KindLabel;
    if (Provenance == ResetProvenance.Observed) text = "观测记录（历史归档）— " + KindLabel;
    if (CompletionWording && Confidence != ResetConfidence.Confirmed) text = text + "（原帖措辞含完成字样，但上游未列为最新确认，按保守置信度处理）";
    return text;
   }
  }

  public ResetEntry Clone() {
   ResetEntry copy = new ResetEntry();
   copy.Id = Id; copy.Kind = Kind; copy.Scope = Scope; copy.Provenance = Provenance;
   copy.Confidence = Confidence; copy.PublishedAtUtc = PublishedAtUtc; copy.Title = Title;
   copy.Summary = Summary; copy.SourceExcerpt = SourceExcerpt; copy.SourceUrl = SourceUrl;
   copy.CompletionWording = CompletionWording; copy.SharedAcrossProviders = SharedAcrossProviders;
   copy.FromPrimary = FromPrimary; copy.FromSecondary = FromSecondary;
   return copy;
  }
 }

 public sealed class ResetPreview {
  // Origin host of the single authoritative forecast source. Kept on the object so every
  // rendering path can label where the preview came from.
  public const string SourceHost = "codex-resets.com";

  public ResetPreviewKind Kind { get; set; }
  public DateTimeOffset? StartUtc { get; set; }
  // Explicit end of a stated window, or (for an observation signal) the deadline the site
  // gives for its forecast window. Never a reset completion time.
  public DateTimeOffset? EndUtc { get; set; }
  public DateTime? DateOnly { get; set; }
  public string FieldName { get; set; }
  public string Text { get; set; }
  public string Id { get; set; }
  public string StatusText { get; set; }
  public DateTimeOffset PublishedAtUtc { get; set; }
  public string SourceUrl { get; set; }
  // An explicit time that has passed while upstream still lists the announcement as pending.
  // It is not evidence of completion and must not be shown as one.
  public bool Overdue { get; set; }
  // True when the announcement itself is about a banked (self-serve) reset rather than a
  // direct usage reset. Kept separate so a banked schedule is never read as a direct reset.
  public bool Banked { get; set; }
  // Observation-signal fields (the site's "reset watch" card). Probability hints only.
  public string WatchLevel { get; set; }
  public int ResetChance { get; set; }
  public string ForecastWindow { get; set; }
  public DateTimeOffset ObservedAtUtc { get; set; }

  public bool IsObservation { get { return Kind == ResetPreviewKind.Observation; } }
  public bool HasDeadline { get { return EndUtc.HasValue; } }
  public bool IsExpired { get { return Kind == ResetPreviewKind.Expired; } }
  public string KindLabel {
   get {
    switch (Kind) {
     case ResetPreviewKind.ExplicitTime: return Banked ? "已排期的备用额度重置" : "已排期的重置";
     case ResetPreviewKind.DateOnly: return "只有日期的重置预告";
     case ResetPreviewKind.Expired: return "已过窗口的预告";
     case ResetPreviewKind.Observation: return "重置观察信号";
     default: return "未给出时间的预告";
    }
   }
  }
  public string LevelLabel {
   get {
    string value = (WatchLevel ?? "").Trim().ToLowerInvariant();
    if (value == "elevated") return "有迹象";
    if (value == "strong") return "较强信号";
    if (value == "quiet" || value == "none") return "无明显信号";
    return String.IsNullOrEmpty(value) ? null : value;
   }
  }

  public ResetPreview Clone() {
   ResetPreview copy = new ResetPreview();
   copy.Kind = Kind; copy.StartUtc = StartUtc; copy.EndUtc = EndUtc; copy.DateOnly = DateOnly;
   copy.FieldName = FieldName; copy.Text = Text; copy.Id = Id; copy.StatusText = StatusText;
   copy.PublishedAtUtc = PublishedAtUtc; copy.SourceUrl = SourceUrl; copy.Overdue = Overdue;
   copy.Banked = Banked; copy.WatchLevel = WatchLevel; copy.ResetChance = ResetChance;
   copy.ForecastWindow = ForecastWindow; copy.ObservedAtUtc = ObservedAtUtc;
   return copy;
  }
 }

 public sealed class ResetSnapshot {
  public bool HasData { get; set; }
  public ResetEntry LatestUpdate { get; set; }
  public ResetEntry LastConfirmedDirectReset { get; set; }
  // Latest dated direct-reset record, not necessarily an independently confirmed delivery.
  // Keep LastConfirmedDirectReset separate: providers can leave that marker stale.
  public ResetEntry LastDirectReset {
   get {
    ResetEntry latest=null;
    ConsiderDirectRecord(ref latest,LastConfirmedDirectReset);
    ConsiderDirectRecord(ref latest,LatestUpdate);
    if(RecentEntries!=null)foreach(var entry in RecentEntries)ConsiderDirectRecord(ref latest,entry);
    return latest;
   }
  }
  static void ConsiderDirectRecord(ref ResetEntry latest,ResetEntry entry) {
   if(entry==null||!entry.HasPublishTime||entry.PublishedAtUtc>DateTimeOffset.UtcNow||entry.Kind!=ResetKind.Regular||entry.Provenance!=ResetProvenance.XPost||entry.Confidence<ResetConfidence.Reported)return;
   if(latest==null||entry.PublishedAtUtc>latest.PublishedAtUtc)latest=entry;
  }
  public ResetEntry LastBankedReset { get; set; }
  public ResetEntry LatestBroadReset { get; set; }
  public ResetPreview Preview { get; set; }
  public bool PreviewChecked { get; set; }
  // When the single forecast source (codex-resets.com) last answered with a usable payload.
  // The preview is only meaningful together with this timestamp.
  public DateTimeOffset? PreviewCheckedAtUtc { get; set; }
  // The forecast source did not answer this round: the carried-over preview is stale on purpose
  // and must never be presented as a fresh forecast.
  public bool PreviewSourceFailed { get; set; }

  public bool SourceFreshKnown { get; set; }
  public bool SourceFresh { get; set; }
  public bool XSourceDelayed { get; set; }
  public string XSourceStatus { get; set; }
  public DateTimeOffset? UpstreamCheckedAtUtc { get; set; }
  public DateTimeOffset? UpstreamGeneratedAtUtc { get; set; }
  public DateTimeOffset? XSourceCheckedAtUtc { get; set; }

  public DateTimeOffset? LastCheckUtc { get; set; }
  public DateTimeOffset? LastCheck { get { return LastCheckUtc; } }
  public DateTimeOffset? LastSuccessUtc { get; set; }
  public DateTimeOffset? LastSuccess { get { return LastSuccessUtc; } }
  public bool HasError { get; set; }
  public string LastError { get; set; }
  public DateTimeOffset? LastErrorUtc { get; set; }
  public string SecondaryError { get; set; }
  public int ConsecutiveFailures { get; set; }

  public int TotalAnnouncements { get; set; }
  public double? AverageGapDays { get; set; }
  public double? LongestGapDays { get; set; }
  public bool SharedAcrossProviders { get; set; }
  public bool UpstreamConflict { get; set; }
  public TimeSpan StaleAfter { get; set; }
  public DateTimeOffset BuiltAtUtc { get; set; }
  public string ProvenanceSummary { get; set; }
  public List<string> Notes { get; set; }
  public List<ResetEntry> RecentEntries { get; set; }

  public ResetSnapshot() {
   StaleAfter = TimeSpan.FromMinutes(90);
   Notes = new List<string>();
   RecentEntries = new List<ResetEntry>();
   ProvenanceSummary = "预告来源：codex-resets.com（/zh-CN 页面与 /api/resets 同源，唯一预告依据）；确认记录：nextreset.net/api/status；两边记录合并去重。";
  }

  // A short one-line label. Never claims account-level confirmation.
  public string Title { get { return GetTitle(DateTimeOffset.UtcNow); } }
  // Full multi-line detail text including provenance and freshness disclosure.
  public string Details { get { return GetDetail(DateTimeOffset.UtcNow); } }
  // Non-null only when something is degraded (network error or stale data).
  public string Issue {
   get {
    List<string> parts = new List<string>();
    if (HasError) parts.Add("最近一次刷新未完整成功：" + (String.IsNullOrEmpty(LastError) ? "未知错误" : LastError));
    if (HasData && LastSuccessUtc.HasValue && DateTimeOffset.UtcNow - LastSuccessUtc.Value > StaleAfter) parts.Add("数据已超过 " + Math.Round(StaleAfter.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " 分钟未成功刷新。");
    if (SourceFreshKnown && !SourceFresh) parts.Add("上游标记数据源未更新（来源滞后），与本次 HTTP 请求是否成功无关。");
    if (HasError && HasData) parts.Add("仍在展示上一次可信数据，未清空。");
    if (parts.Count == 0) return null;
    StringBuilder sb = new StringBuilder();
    for (int i = 0; i < parts.Count; i++) { if (i > 0) sb.Append(' '); sb.Append(parts[i]); }
    return sb.ToString();
   }
  }

  public bool IsStale(DateTimeOffset now) {
   if (!HasData) return false;
   if (LastSuccessUtc.HasValue && now - LastSuccessUtc.Value > StaleAfter) return true;
   if (SourceFreshKnown && !SourceFresh) return true;
   return false;
  }

  public string GetTitle() { return GetTitle(DateTimeOffset.UtcNow); }

  public string GetTitle(DateTimeOffset now) {
   string text;
   if (!HasData) text = "重置公告：尚未获取";
   else if (Preview != null && Preview.Kind == ResetPreviewKind.Observation)
    text = "重置观察：" + (Preview.LevelLabel ?? "有信号") + (Preview.EndUtc.HasValue ? "，" + ResetFormat.ShortTime(Preview.EndUtc) + " 前可能重置" : "，未给出时间窗口") + "（观察信号，非排期）";
   else if (Preview != null && Preview.Kind == ResetPreviewKind.Expired) text = "重置预告已过期（上游未确认完成）";
   else if (Preview != null && Preview.Kind == ResetPreviewKind.ExplicitTime && Preview.StartUtc.HasValue)
    text = "重置预告：" + ResetFormat.ShortTime(Preview.StartUtc) + (Preview.Overdue ? "（预告时间已过，上游仍标记待执行）" : "（UTC，非账户时间）");
   else if (Preview != null && Preview.Kind == ResetPreviewKind.DateOnly && Preview.DateOnly.HasValue)
    text = "重置预告：" + ResetFormat.ShortDate(Preview.DateOnly) + "（仅日期，上游未给时间）";
   else if (Preview != null) text = "重置预告：上游未给出具体时间";
   else if (LastDirectReset != null) text = "最近直接重置记录（第三方）：" + ResetFormat.ShortTime(LastDirectReset.PublishedAtUtc);
   else if (LatestUpdate != null) text = "有新的重置公告，暂无确认直接重置记录";
   else text = "暂无重置公告";
   string mark = StatusMark(now);
   if (mark.Length > 0) text = text + " " + mark;
   return ResetFormat.Clip(text, 160);
  }

  string StatusMark(DateTimeOffset now) {
   if (HasError) return "（离线，显示上次可信数据）";
   if (SourceFreshKnown && !SourceFresh) return "（来源未更新）";
   if (LastSuccessUtc.HasValue && now - LastSuccessUtc.Value > StaleAfter) return "（数据过期）";
   return "";
  }

  public string GetDetail() { return GetDetail(DateTimeOffset.UtcNow); }

  public string GetDetail(DateTimeOffset now) {
   StringBuilder sb = new StringBuilder();
   sb.AppendLine("Codex 公开重置信息（第三方汇总，只读）");
   string mark = StatusMark(now);
   sb.AppendLine("状态：" + (mark.Length > 0 ? mark : "正常"));
   if (HasError) sb.AppendLine("最近失败：" + (String.IsNullOrEmpty(LastError) ? "未知错误" : LastError) + "（" + ResetFormat.Fmt(LastErrorUtc) + "）；已保留上一次可信数据。");
   if (!String.IsNullOrEmpty(SecondaryError)) sb.AppendLine("预告来源错误：" + SecondaryError);

   if (Preview != null) {
    sb.Append("待执行预告：");
    switch (Preview.Kind) {
     case ResetPreviewKind.ExplicitTime:
      sb.Append(ResetFormat.Fmt(Preview.StartUtc));
      if (Preview.EndUtc.HasValue) sb.Append(" → " + ResetFormat.Fmt(Preview.EndUtc));
      sb.Append(Preview.Banked ? "（备用额度，非直接用量重置）" : "");
      sb.Append(Preview.Overdue ? "（该时间已过，上游仍标记待执行，未视为完成）" : "");
      break;
     case ResetPreviewKind.Observation:
      sb.Append("观察信号（" + (String.IsNullOrEmpty(Preview.LevelLabel) ? "信号" : Preview.LevelLabel) + "）");
      if (Preview.EndUtc.HasValue) sb.Append("，站点的预测窗口截止 " + ResetFormat.Fmt(Preview.EndUtc));
      else sb.Append("，站点未给出窗口时间");
      if (Preview.ResetChance > 0) sb.Append("，可能的概率 " + Preview.ResetChance.ToString(CultureInfo.InvariantCulture) + "%");
      if (!String.IsNullOrEmpty(Preview.ForecastWindow)) sb.Append("（原文窗口：“" + ResetFormat.Clip(Preview.ForecastWindow, 80) + "”）");
      sb.Append("；这是站点的预测信号，不是已排期的重置，也不代表已经发生");
      break;
     case ResetPreviewKind.DateOnly:
      sb.Append(ResetFormat.ShortDate(Preview.DateOnly) + "（只给出日期，未给出具体时刻；不推算分钟）");
      break;
     case ResetPreviewKind.Expired:
      if (Preview.StartUtc.HasValue || Preview.EndUtc.HasValue)
       sb.Append("已过期（" + ResetFormat.Fmt(Preview.StartUtc) + (Preview.EndUtc.HasValue ? " → " + ResetFormat.Fmt(Preview.EndUtc) : "") + "）；过期预告不会自动算作已完成");
      else if (Preview.DateOnly.HasValue)
       sb.Append("已过期（" + ResetFormat.ShortDate(Preview.DateOnly) + "；该日期在所有时区均已过去）；过期预告不会自动算作已完成");
      else
       sb.Append("已过期；过期预告不会自动算作已完成");
      break;
     default:
      sb.Append("上游有预告，但未给出明确时间");
      break;
    }
    sb.AppendLine();
    if (!String.IsNullOrEmpty(Preview.Text)) sb.AppendLine("  说明：" + ResetFormat.Clip(Preview.Text, 400));
    sb.AppendLine("  公告发布时间：" + ResetFormat.Fmt(Preview.PublishedAtUtc) + "（发布时间，不是账户实际重置时间）");
    sb.AppendLine("  预告来源：" + ResetPreview.SourceHost + "（/zh-CN 页面与 /api/resets 同源；唯一预告依据）" + (String.IsNullOrEmpty(Preview.SourceUrl) ? "" : "；原帖：" + Preview.SourceUrl));
    sb.AppendLine("  预告检查时间：" + ResetFormat.Fmt(PreviewCheckedAtUtc) + (PreviewSourceFailed ? "（本次预告来源未更新，以下为上一次可信预告，不代表上游已取消）" : ""));
   } else if (PreviewChecked) {
    sb.AppendLine("待执行预告：预告来源当前没有明确预告（scheduled 与 watch 均为空，可能无预告或尚未公布时间）。");
    sb.AppendLine("  预告来源：" + ResetPreview.SourceHost + "；检查时间：" + ResetFormat.Fmt(PreviewCheckedAtUtc));
   } else {
    sb.AppendLine("待执行预告：本次未获取到预告字段。");
    sb.AppendLine("  预告只取自 " + ResetPreview.SourceHost + "；未取得该站点数据时不会用其他站点推测预告。");
   }

   if (LastConfirmedDirectReset != null) {
    ResetEntry c = LastConfirmedDirectReset;
    sb.AppendLine("上次确认直接重置：" + ResetFormat.Fmt(c.PublishedAtUtc) + "（公告发布时间）");
    sb.AppendLine("  分类：" + c.Relation + "；" + c.ConfidenceLabel);
    if (!String.IsNullOrEmpty(c.Title)) sb.AppendLine("  标题：" + ResetFormat.Clip(c.Title, 200));
    if (!String.IsNullOrEmpty(c.SourceExcerpt)) sb.AppendLine("  原帖摘录：" + ResetFormat.Clip(c.SourceExcerpt, 300));
    sb.AppendLine("  来源：" + (String.IsNullOrEmpty(c.SourceUrl) ? "未提供" : c.SourceUrl));
   } else {
    sb.AppendLine("上次确认直接重置：没有可确认的记录（不会用“Done”类摘录或观测记录代替）。");
   }

   if (LatestUpdate != null) {
    sb.AppendLine("最新公告：" + ResetFormat.Fmt(LatestUpdate.PublishedAtUtc) + "（公告发布时间）· " + LatestUpdate.Relation);
    if (!String.IsNullOrEmpty(LatestUpdate.Title)) sb.AppendLine("  标题：" + ResetFormat.Clip(LatestUpdate.Title, 200));
   }
   if (LatestBroadReset != null) {
    sb.AppendLine("最近广泛重置（归档）：" + ResetFormat.Fmt(LatestBroadReset.PublishedAtUtc) + "（公告/记录时间）· " + LatestBroadReset.Relation);
   }
   if (LastBankedReset != null) {
    sb.AppendLine("最近备用额度：" + ResetFormat.Fmt(LastBankedReset.PublishedAtUtc) + "（公告发布时间）· " + LastBankedReset.KindLabel);
    sb.AppendLine("  备用额度与定向补偿不能替代直接重置计时，也不代表你的账户已到账或已兑换。");
   }

   sb.AppendLine("来源与新鲜度：");
   sb.AppendLine("  预告：" + ResetPreview.SourceHost + "（唯一预告依据）；确认记录：nextreset.net（公开第三方汇总）");
   sb.AppendLine("  本次检查：" + ResetFormat.Fmt(LastCheckUtc) + "；上次成功：" + ResetFormat.Fmt(LastSuccessUtc));
   sb.AppendLine("  上游检查时间：" + ResetFormat.Fmt(UpstreamCheckedAtUtc) + "；上游生成时间：" + ResetFormat.Fmt(UpstreamGeneratedAtUtc));
   if (SourceFreshKnown) sb.AppendLine("  上游标记数据源新鲜：" + (SourceFresh ? "是" : "否（来源滞后，需单独看待，与 HTTP 请求成功与否无关）"));
   else sb.AppendLine("  上游未提供新鲜度标记。");
   if (XSourceDelayed || !String.IsNullOrEmpty(XSourceStatus))
    sb.AppendLine("  原帖来源状态：" + (String.IsNullOrEmpty(XSourceStatus) ? "未知" : XSourceStatus) + (XSourceDelayed ? "（延迟）" : "") + "；检查于 " + ResetFormat.Fmt(XSourceCheckedAtUtc));
   if (TotalAnnouncements > 0) sb.AppendLine("  公告记录数：" + TotalAnnouncements.ToString(CultureInfo.InvariantCulture) + "；平均间隔：" + ResetFormat.Ratio(AverageGapDays) + " 天；最长间隔：" + ResetFormat.Ratio(LongestGapDays) + " 天（历史统计，不是预测）");
   if (SharedAcrossProviders) sb.AppendLine("  两个站点命中了相同公告记录：同源数据，不构成相互独立证实。");
   if (UpstreamConflict) sb.AppendLine("  上游数据存在分歧：较新的公告并非上游指定的最新已确认重置，因此仍以上游确认记录为准（保守处理）。");
   for (int i = 0; i < Notes.Count && i < 8; i++) sb.AppendLine("  备注：" + Notes[i]);

   sb.AppendLine("说明：");
   sb.AppendLine("  · 所有时间都是公告或归档记录时间，不是你的账户实际重置时间；请以你自己的用量页面为准。");
   sb.AppendLine("  · 观测（observed）记录、裸“Done”摘录与历史归档不视为确认完成；备用额度与补偿不替代直接重置计时。");
   sb.AppendLine("  · 本站点仅汇总公开信息，不改动任何账户额度。");
   return sb.ToString().TrimEnd();
  }

  public ResetSnapshot Clone() {
   ResetSnapshot copy = new ResetSnapshot();
   copy.HasData = HasData; copy.LatestUpdate = CopyEntry(LatestUpdate);
   copy.LastConfirmedDirectReset = CopyEntry(LastConfirmedDirectReset);
   copy.LastBankedReset = CopyEntry(LastBankedReset); copy.LatestBroadReset = CopyEntry(LatestBroadReset);
   copy.Preview = Preview == null ? null : Preview.Clone(); copy.PreviewChecked = PreviewChecked;
   copy.PreviewCheckedAtUtc = PreviewCheckedAtUtc; copy.PreviewSourceFailed = PreviewSourceFailed;
   copy.SourceFreshKnown = SourceFreshKnown; copy.SourceFresh = SourceFresh;
   copy.XSourceDelayed = XSourceDelayed; copy.XSourceStatus = XSourceStatus;
   copy.UpstreamCheckedAtUtc = UpstreamCheckedAtUtc; copy.UpstreamGeneratedAtUtc = UpstreamGeneratedAtUtc;
   copy.XSourceCheckedAtUtc = XSourceCheckedAtUtc;
   copy.LastCheckUtc = LastCheckUtc; copy.LastSuccessUtc = LastSuccessUtc;
   copy.HasError = HasError; copy.LastError = LastError; copy.LastErrorUtc = LastErrorUtc;
   copy.SecondaryError = SecondaryError; copy.ConsecutiveFailures = ConsecutiveFailures;
   copy.TotalAnnouncements = TotalAnnouncements; copy.AverageGapDays = AverageGapDays; copy.LongestGapDays = LongestGapDays;
   copy.SharedAcrossProviders = SharedAcrossProviders; copy.UpstreamConflict = UpstreamConflict;
   copy.StaleAfter = StaleAfter; copy.BuiltAtUtc = BuiltAtUtc; copy.ProvenanceSummary = ProvenanceSummary;
   copy.Notes = new List<string>(Notes);
   copy.RecentEntries = new List<ResetEntry>();
   for (int i = 0; i < RecentEntries.Count; i++) copy.RecentEntries.Add(CopyEntry(RecentEntries[i]));
   return copy;
  }

  static ResetEntry CopyEntry(ResetEntry entry) { return entry == null ? null : entry.Clone(); }
 }

 public sealed class ResetAnnouncementEventArgs : EventArgs {
  public string Reason { get; set; }
  public ResetSnapshot Snapshot { get; set; }
  public ResetEntry Entry { get; set; }
  public ResetPreview Preview { get; set; }
  public string Title { get; set; }
  public string Detail { get; set; }
 }

 public static class ResetFormat {
  public static string Fmt(DateTimeOffset? value) {
   if (!value.HasValue || value.Value <= DateTimeOffset.MinValue.AddYears(20)) return "—";
   return value.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
  }
  public static string ShortTime(DateTimeOffset? value) {
   if (!value.HasValue || value.Value <= DateTimeOffset.MinValue.AddYears(20)) return "—";
   return value.Value.ToUniversalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + "Z";
  }
  public static string ShortDate(DateTime? value) {
   if (!value.HasValue) return "—";
   return value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
  }
  public static string Ratio(double? value) {
   if (!value.HasValue || Double.IsNaN(value.Value) || Double.IsInfinity(value.Value)) return "—";
   return value.Value.ToString("0.0", CultureInfo.InvariantCulture);
  }
  public static string Clip(string text, int max) {
   if (String.IsNullOrEmpty(text)) return text;
   string flat = text.Replace("\r", " ").Replace("\n", " ").Trim();
   if (max <= 0 || flat.Length <= max) return flat;
   if (max <= 3) return flat.Substring(0, max);
   return flat.Substring(0, max - 3) + "...";
  }
  internal static string Ticks(DateTimeOffset? value) {
   if (!value.HasValue || value.Value <= DateTimeOffset.MinValue.AddYears(20)) return "-";
   return value.Value.UtcTicks.ToString(CultureInfo.InvariantCulture);
  }
 }

 public interface ISystemClock { DateTimeOffset UtcNow { get; } }

 public sealed class SystemClock : ISystemClock {
  public DateTimeOffset UtcNow { get { return DateTimeOffset.UtcNow; } }
 }

 public sealed class ResetOptions {
  public string CacheDirectory { get; set; }
  public TimeSpan PollInterval { get; set; }
  public TimeSpan MaxPollInterval { get; set; }
  public TimeSpan NetworkTimeout { get; set; }
  public TimeSpan ForceRefreshCooldown { get; set; }
  public TimeSpan StaleAfter { get; set; }
  public TimeSpan RequestBudget { get; set; }
  public int MaxPayloadBytes { get; set; }
  public int MaxEntries { get; set; }
  public ISystemClock Clock { get; set; }

  public ResetOptions() {
   CacheDirectory = null;
   PollInterval = TimeSpan.FromMinutes(15);
   MaxPollInterval = TimeSpan.FromMinutes(60);
   NetworkTimeout = TimeSpan.FromSeconds(20);
   // The public API asks for at most one request per minute, so manual refresh is never faster.
   ForceRefreshCooldown = TimeSpan.FromMinutes(1);
   StaleAfter = TimeSpan.FromMinutes(90);
   RequestBudget = TimeSpan.FromSeconds(30);
   MaxPayloadBytes = 512 * 1024;
   MaxEntries = 200;
   Clock = new SystemClock();
  }

  public ResetOptions Clone() {
   ResetOptions copy = new ResetOptions();
   copy.CacheDirectory = CacheDirectory; copy.PollInterval = PollInterval; copy.MaxPollInterval = MaxPollInterval;
   copy.NetworkTimeout = NetworkTimeout; copy.ForceRefreshCooldown = ForceRefreshCooldown;
   copy.StaleAfter = StaleAfter; copy.RequestBudget = RequestBudget; copy.MaxPayloadBytes = MaxPayloadBytes;
   copy.MaxEntries = MaxEntries; copy.Clock = Clock;
   return copy;
  }

  // Clamps every bound so a bad caller cannot turn this into a hammering or unbounded client.
  public ResetOptions Validate() {
   if (PollInterval < TimeSpan.FromMinutes(1)) PollInterval = TimeSpan.FromMinutes(1);
   if (PollInterval > TimeSpan.FromHours(6)) PollInterval = TimeSpan.FromHours(6);
   if (MaxPollInterval < PollInterval) MaxPollInterval = PollInterval;
   if (MaxPollInterval > TimeSpan.FromHours(6)) MaxPollInterval = TimeSpan.FromHours(6);
   if (NetworkTimeout < TimeSpan.FromSeconds(2)) NetworkTimeout = TimeSpan.FromSeconds(2);
   if (NetworkTimeout > TimeSpan.FromMinutes(2)) NetworkTimeout = TimeSpan.FromMinutes(2);
   if (RequestBudget < NetworkTimeout) RequestBudget = NetworkTimeout + TimeSpan.FromSeconds(10);
   if (RequestBudget > TimeSpan.FromMinutes(5)) RequestBudget = TimeSpan.FromMinutes(5);
   if (ForceRefreshCooldown < TimeSpan.FromMinutes(1)) ForceRefreshCooldown = TimeSpan.FromMinutes(1);
   if (ForceRefreshCooldown > TimeSpan.FromMinutes(10)) ForceRefreshCooldown = TimeSpan.FromMinutes(10);
   if (StaleAfter < TimeSpan.FromMinutes(10)) StaleAfter = TimeSpan.FromMinutes(10);
   if (StaleAfter > TimeSpan.FromDays(7)) StaleAfter = TimeSpan.FromDays(7);
   if (MaxPayloadBytes < 16 * 1024) MaxPayloadBytes = 16 * 1024;
   if (MaxPayloadBytes > 4 * 1024 * 1024) MaxPayloadBytes = 4 * 1024 * 1024;
   if (MaxEntries < 10) MaxEntries = 10;
   if (MaxEntries > 1000) MaxEntries = 1000;
   if (Clock == null) Clock = new SystemClock();
   return this;
  }
 }

 public static class ResetSources {
  // The site whose forecast is the single, authoritative preview source. The /zh-CN page renders
  // its "reset watch"/"scheduled" cards from /api/resets on the same host, so that endpoint is
  // the machine-readable form of exactly the same forecast.
  public const string PreviewSiteUrl = "https://codex-resets.com/zh-CN";
  public const string PreviewDataUrl = "https://codex-resets.com/api/resets";
  // Records + confirmation marker only. This host never supplies a preview.
  public const string StatusUrl = "https://nextreset.net/api/status";
  // Site data endpoint: records, scheduled reset, reset-watch signal and statistics.
  public const string ResetsUrl = PreviewDataUrl;
  public const string UserAgent = "LittleDragonQuotaPet/1.0 (public reset info; read-only)";

  // Only these public hosts may be requested. Everything else is refused before any socket.
  public static bool IsAllowed(Uri uri) {
   if (uri == null || !uri.IsAbsoluteUri) return false;
   if (!String.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
   if (!String.IsNullOrEmpty(uri.UserInfo)) return false;
   if (!uri.IsDefaultPort) return false;
   string host = uri.Host;
   if (String.Equals(host, "nextreset.net", StringComparison.OrdinalIgnoreCase)) return true;
   if (String.Equals(host, ResetPreview.SourceHost, StringComparison.OrdinalIgnoreCase)) return true;
   return false;
  }

  public static bool IsAllowed(string url) {
   Uri uri;
   if (String.IsNullOrWhiteSpace(url)) return false;
   if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
   return IsAllowed(uri);
  }

  // True only for the single host that is allowed to produce a preview.
  public static bool IsPreviewSource(string url) {
   Uri uri;
   if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out uri)) return false;
   return IsAllowed(uri) && String.Equals(uri.Host, ResetPreview.SourceHost, StringComparison.OrdinalIgnoreCase);
  }
 }

 public sealed class ResetFetchException : Exception {
  public ResetFetchException(string message) : base(message) { }
  public ResetFetchException(string message, Exception inner) : base(message, inner) { }
 }

 public interface IResetFetcher {
  Task<string> FetchAsync(string url, CancellationToken token);
 }

 // HttpWebRequest based fetch with hard bounds: https-only allowlist, no redirects,
 // no credentials, bounded time and bounded payload.
 public sealed class HttpResetFetcher : IResetFetcher {
  readonly ResetOptions options;

  public HttpResetFetcher(ResetOptions options) {
   this.options = (options ?? new ResetOptions()).Clone().Validate();
  }

  public async Task<string> FetchAsync(string url, CancellationToken token) {
   Uri uri;
   if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out uri) || !ResetSources.IsAllowed(uri))
    throw new ResetFetchException("只允许访问公开白名单地址（https）。");
   HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
   request.Method = "GET";
   request.Accept = "application/json";
   request.AllowAutoRedirect = false;
   request.Timeout = (int)options.NetworkTimeout.TotalMilliseconds;
   request.ReadWriteTimeout = (int)options.NetworkTimeout.TotalMilliseconds;
   request.Proxy = null;
   request.Credentials = null;
   request.UseDefaultCredentials = false;
   request.UserAgent = ResetSources.UserAgent;
   if (token.IsCancellationRequested) throw new OperationCanceledException(token);
   using (CancellationTokenRegistration registration = token.Register(delegate { try { request.Abort(); } catch { } })) {
    try {
     using (HttpWebResponse response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false)) {
      int code = (int)response.StatusCode;
      if (code >= 300 && code < 400) throw new ResetFetchException("上游返回重定向（" + code.ToString(CultureInfo.InvariantCulture) + "），已停止。");
      if (code != 200) throw new ResetFetchException("上游返回 HTTP " + code.ToString(CultureInfo.InvariantCulture) + "。");
      long declared = response.ContentLength;
      if (declared > options.MaxPayloadBytes) throw new ResetFetchException("响应过大，已停止读取。");
      using (Stream stream = response.GetResponseStream()) {
       if (stream == null) throw new ResetFetchException("响应为空。");
       byte[] buffer = new byte[8192];
       MemoryStream memory = new MemoryStream();
       while (true) {
        int read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
        if (read <= 0) break;
        if (memory.Length + read > options.MaxPayloadBytes) throw new ResetFetchException("响应过大，已停止读取。");
        memory.Write(buffer, 0, read);
       }
       return Encoding.UTF8.GetString(memory.ToArray());
      }
     }
    } catch (ResetFetchException) { throw; }
    catch (OperationCanceledException) { throw; }
    catch (WebException ex) {
     HttpWebResponse failed = ex.Response as HttpWebResponse;
     if (failed != null) {
      int code = (int)failed.StatusCode;
      failed.Dispose();
      throw new ResetFetchException("上游返回 HTTP " + code.ToString(CultureInfo.InvariantCulture) + "。", ex);
     }
     if (token.IsCancellationRequested) throw new OperationCanceledException(token);
     throw new ResetFetchException("连接失败或超时：" + ex.Message, ex);
    } catch (ObjectDisposedException ex) {
     if (token.IsCancellationRequested) throw new OperationCanceledException(token);
     throw new ResetFetchException("请求已中断。", ex);
    } catch (IOException ex) {
     if (token.IsCancellationRequested) throw new OperationCanceledException(token);
     throw new ResetFetchException("读取响应失败：" + ex.Message, ex);
    }
   }
  }
 }

 public sealed class ResetParseResult {
  public bool Ok { get; set; }
  public string Error { get; set; }
  public ResetEntry LatestUpdate { get; set; }
  public ResetEntry LastConfirmedDirectReset { get; set; }
  public ResetEntry LatestBroadReset { get; set; }
  public ResetPreview Preview { get; set; }
  public bool PreviewChecked { get; set; }
  // nextreset.net/api/status is used for records and the confirmation marker only. It is NOT a
  // forecast source, so ParseStatus never sets Preview/PreviewChecked from its scheduled/watch
  // fields; the preview must come from the codex-resets.com payload alone.
  public bool SourceFreshKnown { get; set; }
  public bool SourceFresh { get; set; }
  public bool XSourceDelayed { get; set; }
  public string XSourceStatus { get; set; }
  public DateTimeOffset? UpstreamCheckedAtUtc { get; set; }
  public DateTimeOffset? UpstreamGeneratedAtUtc { get; set; }
  public DateTimeOffset? XSourceCheckedAtUtc { get; set; }
  public int Total { get; set; }
  public double? AverageGapDays { get; set; }
  public double? LongestGapDays { get; set; }
  public List<ResetEntry> Entries { get; set; }
  public int Skipped { get; set; }
  public List<string> Notes { get; set; }

  public ResetParseResult() {
   Entries = new List<ResetEntry>();
   Notes = new List<string>();
  }
 }

 public sealed class ResetListResult {
  public bool Ok { get; set; }
  public string Error { get; set; }
  public List<ResetEntry> Entries { get; set; }
  public int Skipped { get; set; }
  public DateTimeOffset? GeneratedAtUtc { get; set; }
  // Forecast carried by the site payload. PreviewChecked is true only when the payload itself
  // contained the site's scheduled/watch fields, i.e. the site really answered "no preview".
  public ResetPreview Preview { get; set; }
  public bool PreviewChecked { get; set; }
  public int Total { get; set; }
  public double? AverageGapDays { get; set; }
  public List<string> Notes { get; set; }

  public ResetListResult() {
   Entries = new List<ResetEntry>();
   Notes = new List<string>();
  }
 }

 // Parses the two documented public payloads. Every time is either an explicit ISO 8601
 // value with an offset or it is rejected; date-only values stay vague.
 public static class ResetParser {
  const int MaxParseChars = 2000000;

  public static ResetParseResult ParseStatus(string json, DateTimeOffset now) {
   ResetParseResult result = new ResetParseResult();
   Dictionary<string, object> root;
   string deserializeError;
   if (!TryDeserializeMap(json, out root, out deserializeError)) {
    result.Error = deserializeError;
    return result;
   }
   bool recognized = false;
   if (Has(root, "latest_update")) {
    recognized = true;
    result.LatestUpdate = ParseEntryObject(Get(root, "latest_update"), now, result, "latest_update", false, true);
   }
   if (Has(root, "latest_confirmed_reset")) {
    recognized = true;
    result.LastConfirmedDirectReset = ParseEntryObject(Get(root, "latest_confirmed_reset"), now, result, "latest_confirmed_reset", true, true);
    if (result.LastConfirmedDirectReset != null) {
     result.Entries.Add(result.LastConfirmedDirectReset);
     if (result.LastConfirmedDirectReset.Confidence != ResetConfidence.Confirmed)
      result.Notes.Add("上游 latest_confirmed_reset 不是可确认的直接重置条目，未计入确认记录。");
    }
   }
   if (Has(root, "latest_broad_reset")) {
    recognized = true;
    result.LatestBroadReset = ParseEntryObject(Get(root, "latest_broad_reset"), now, result, "latest_broad_reset", false, true);
    if (result.LatestBroadReset != null) result.Entries.Add(result.LatestBroadReset);
   }
   // nextreset.net ships its own scheduled/watch fields. They are deliberately ignored: the
   // preview must have exactly one basis (the codex-resets.com payload), otherwise the pet can
   // show a forecast the reference site never published.
   if (Has(root, "scheduled") || Has(root, "watch") || Has(root, "upcoming") || Has(root, "preview") || Has(root, "scheduled_reset")) {
    recognized = true;
    result.Notes.Add("已忽略 nextreset 的预告字段：预告只取自 " + ResetPreview.SourceHost + "。");
   }
   Dictionary<string, object> meta = AsMap(Get(root, "meta"));
   if (meta != null) {
    recognized = true;
    bool? fresh = Bool(meta, "fresh");
    if (fresh.HasValue) { result.SourceFreshKnown = true; result.SourceFresh = fresh.Value; }
    result.UpstreamCheckedAtUtc = ParseTime(Str(meta, "checked_at") ?? Str(meta, "checkedAt") ?? Str(meta, "last_checked_at"), "meta.checked_at", result);
    result.UpstreamGeneratedAtUtc = ParseTime(Str(meta, "upstream_generated_at") ?? Str(meta, "generated_at") ?? Str(meta, "generatedAt"), "meta.generated_at", result);
    Dictionary<string, object> xsource = AsMap(Get(meta, "x_source"));
    if (xsource != null) {
     bool? xfresh = Bool(xsource, "fresh");
     string xstatus = Str(xsource, "status") ?? Str(xsource, "state");
     result.XSourceStatus = xstatus;
     result.XSourceDelayed = (xfresh.HasValue && !xfresh.Value) || IsDelayedStatus(xstatus);
     result.XSourceCheckedAtUtc = ParseTime(Str(xsource, "checked_at") ?? Str(xsource, "checkedAt"), "meta.x_source.checked_at", result);
     if (xsource.ContainsKey("requires_local_host")) result.Notes.Add("上游原帖来源依赖其本地浏览器会话，可能长期滞后。");
    }
   }
   Dictionary<string, object> stats = AsMap(Get(root, "statistics"));
   if (stats == null) stats = AsMap(Get(root, "stats"));
   if (stats != null) {
    recognized = true;
    double? total = Num(stats, "total");
    if (total.HasValue && total.Value >= 0 && total.Value <= 1000000) result.Total = (int)total.Value;
    else {
     double? totalCount = Num(stats, "total_count");
     if (totalCount.HasValue && totalCount.Value >= 0 && totalCount.Value <= 1000000) result.Total = (int)totalCount.Value;
    }
    result.AverageGapDays = SanitizeDays(Num(stats, "average") ?? Num(stats, "avg_interval_days") ?? Num(stats, "average_gap_days"));
    result.LongestGapDays = SanitizeDays(Num(stats, "longest") ?? Num(stats, "longest_gap_days"));
   }
   if (!recognized) {
    result.Error = "响应结构无法识别（缺少已知字段）：可能上游改版或返回了错误页。";
    return result;
   }
   if (result.LatestUpdate != null) result.Entries.Insert(0, result.LatestUpdate);
   result.Ok = true;
   return result;
  }

  public static ResetListResult ParseResets(string json, DateTimeOffset now) {
   ResetListResult result = new ResetListResult();
   if (String.IsNullOrWhiteSpace(json)) { result.Error = "响应为空。"; return result; }
   object parsed;
   try {
    JavaScriptSerializer serializer = new JavaScriptSerializer();
    serializer.MaxJsonLength = MaxParseChars;
    parsed = serializer.DeserializeObject(json);
   } catch (ArgumentException) { result.Error = "返回内容超出可解析长度或不是有效 JSON。"; return result; }
   catch (InvalidOperationException) { result.Error = "返回内容不是有效 JSON。"; return result; }
   catch (Exception) { result.Error = "返回内容不是有效 JSON。"; return result; }
   if (parsed == null) { result.Error = "返回内容为空。"; return result; }

   List<object> items = new List<object>();
   Dictionary<string, object> root = parsed as Dictionary<string, object>;
   if (root != null) {
    Dictionary<string, object> meta = AsMap(Get(root, "meta"));
    if (meta != null) result.GeneratedAtUtc = ParseTime(Str(meta, "generated_at") ?? Str(meta, "generatedAt"), "meta.generated_at", null);
    Dictionary<string, object> errorInfo = AsMap(Get(root, "error"));
    if (errorInfo != null || Str(root, "error") != null) {
     string message = Str(root, "error") ?? Str(errorInfo, "message");
     result.Error = "上游报告错误：" + (String.IsNullOrEmpty(message) ? "未知" : message);
     return result;
    }
    // The site data endpoint uses "events"; the documented v1 API uses "data". Both shapes are
    // accepted so a site-side change or a docs-only client cannot silently erase records.
    object eventsValue = Get(root, "events");
    object dataValue = eventsValue;
    string listField = "events";
    if (dataValue == null) { dataValue = Get(root, "data"); listField = "data"; }
    if (dataValue == null) { result.Error = "响应缺少 events/data 数组。"; return result; }
    IEnumerable sequence = dataValue as IEnumerable;
    if (sequence == null || dataValue is string) { result.Error = listField + " 不是数组。"; return result; }
    foreach (object item in sequence) items.Add(item);

    // The preview has exactly one basis: this payload's own scheduled/watch fields. Nothing is
    // derived from statistics, intervals or other sites, and a missing field is not a forecast.
    bool hasScheduled = Has(root, "scheduled");
    bool hasWatch = Has(root, "watch");
    if (hasScheduled || hasWatch) {
     result.PreviewChecked = true;
     object scheduled = Get(root, "scheduled");
     object watch = Get(root, "watch");
     if (scheduled != null) {
      result.Preview = ParseScheduledPreview(scheduled, now, result);
      if (result.Preview == null) result.Notes.Add("scheduled 结构无法识别，未采用；不会据此推测预告时间。");
      else if (watch != null) result.Notes.Add("站点同时给出了 scheduled 与 watch：以已排期的 scheduled 为准。");
     } else if (watch != null) {
      result.Preview = ParseWatchPreview(watch, now, result);
      if (result.Preview == null) result.Notes.Add("watch 结构无法识别，未采用；不会据此推测预告时间。");
     } else {
      result.Notes.Add("站点 scheduled 与 watch 均为空：当前没有预告。");
     }
    }
    Dictionary<string, object> stats = AsMap(Get(root, "stats"));
    if (stats == null) stats = AsMap(Get(root, "statistics"));
    if (stats != null) {
     double? total = Num(stats, "total");
     if (total.HasValue && total.Value >= 0 && total.Value <= 1000000) result.Total = (int)total.Value;
     result.AverageGapDays = SanitizeDays(Num(stats, "avg_interval_days") ?? Num(stats, "average") ?? Num(stats, "average_gap_days"));
    }
   } else {
    IEnumerable sequence = parsed as IEnumerable;
    if (sequence == null) { result.Error = "响应不是对象或数组。"; return result; }
    foreach (object item in sequence) items.Add(item);
    result.Notes.Add("响应为裸数组，缺少 meta。");
   }
   if (items.Count == 0) {
    if (!result.PreviewChecked) { result.Error = "事件数组为空。"; return result; }
    result.Notes.Add("站点事件数组为空，只采用它自己的预告字段。");
   }
   if (items.Count > 1000) { result.Error = "事件数组过大，已拒绝解析。"; return result; }

   ResetParseResult scratch = new ResetParseResult();
   for (int i = 0; i < items.Count; i++) {
    ResetEntry entry = ParseEntryObject(items[i], now, scratch, "events[]", false, false);
    if (entry != null) result.Entries.Add(entry);
   }
   result.Skipped = scratch.Skipped;
   result.Notes.AddRange(scratch.Notes);
   if (result.Entries.Count == 0 && !result.PreviewChecked) { result.Error = "事件数组中没有可用条目（全部缺少有效 ID 或时间）。"; return result; }
   result.Ok = true;
   return result;
  }

  // The site's "scheduled" card: a reset announced for a stated time (scheduled_for). The time is
  // a deadline, never proof of completion; a passed deadline stays pending and unconfirmed.
  static ResetPreview ParseScheduledPreview(object value, DateTimeOffset now, ResetListResult result) {
   Dictionary<string, object> map = AsMap(value);
   if (map == null) {
    string textOnly = StrOf(value);
    if (String.IsNullOrWhiteSpace(textOnly)) return null;
    ResetPreview simple = new ResetPreview();
    simple.FieldName = "scheduled";
    simple.Text = Clip(textOnly, 400);
    simple.Kind = ResetPreviewKind.Unknown;
    result.Notes.Add("scheduled 只有文本，没有时间：仅保留原文，不推算时间。");
    return simple;
   }
   ResetPreview preview = new ResetPreview();
   preview.FieldName = "scheduled";
   preview.Id = Clip(Str(map, "tweet_id") ?? Str(map, "id"), 128);
   preview.Text = Clip(Str(map, "display_text") ?? Str(map, "text") ?? LocalizedText(Get(map, "summary")) ?? LocalizedText(Get(map, "title")), 400);
   preview.SourceUrl = SanitizeUrl(Str(map, "tweet_url") ?? Str(map, "sourceUrl") ?? Str(map, "source_url") ?? Str(map, "url"), delegate(string text) { result.Notes.Add(text); }, "scheduled.url");
   preview.StatusText = Clip(Str(map, "status") ?? Str(map, "state"), 60);
   string resetType = Str(map, "reset_type") ?? Str(map, "resetType") ?? Str(map, "kind") ?? Str(map, "type");
   preview.Banked = ParseKind(resetType) == ResetKind.Banked;
   DateTimeOffset? publishedAt = ParseTime(Str(map, "announced_at") ?? Str(map, "announcedAt") ?? Str(map, "observed_at"), "scheduled.announced_at", result);
   if (publishedAt.HasValue) preview.PublishedAtUtc = publishedAt.Value;

   bool dateOnly = false;
   DateTime dateValue = DateTime.MinValue;
   DateTimeOffset? scheduledFor = ReadPreviewTime(map, "scheduled_for", "scheduledAt", "scheduled_at", "scheduledFor", result, "scheduled", out dateOnly, out dateValue);
   preview.StartUtc = scheduledFor;
   if (scheduledFor.HasValue) {
    preview.Kind = ResetPreviewKind.ExplicitTime;
    if (now >= scheduledFor.Value) {
     preview.Overdue = true;
     result.Notes.Add("scheduled：已到公告时间但站点仍将其列为待执行，未视为已完成。");
    }
   } else if (dateOnly) {
    preview.DateOnly = dateValue;
    preview.Kind = ResetPreviewKind.DateOnly;
    if (IsDateDefinitelyPast(dateValue, now)) {
     preview.Kind = ResetPreviewKind.Expired;
     result.Notes.Add("scheduled：只给出日期且在所有时区均已过去，按过期处理（未视为完成）。");
    }
   } else {
    preview.Kind = ResetPreviewKind.Unknown;
    result.Notes.Add("scheduled：站点有排期但未给出带时区的明确时间（仅保留原文，不推算）。");
   }
   // Only an explicit upstream status may end a scheduled card; a passed time may not.
   string status = preview.StatusText;
   if (IsExpiredStatus(status) || IsDoneStatus(status)) {
    preview.Kind = ResetPreviewKind.Expired;
    preview.Overdue = false;
    result.Notes.Add("scheduled：站点已把该预告标记为结束，按结束处理，且不视为确认的直接重置。");
   }
   return preview;
  }

  // The site's "reset watch" card: a probability signal with a forecast window. It is never a
  // scheduled time and never a completion claim.
  static ResetPreview ParseWatchPreview(object value, DateTimeOffset now, ResetListResult result) {
   Dictionary<string, object> map = AsMap(value);
   if (map == null) {
    string textOnly = StrOf(value);
    if (String.IsNullOrWhiteSpace(textOnly)) return null;
    result.Notes.Add("watch 不是对象，未采用。");
    return null;
   }
   ResetPreview preview = new ResetPreview();
   preview.FieldName = "watch";
   preview.Kind = ResetPreviewKind.Observation;
   preview.Id = Clip(Str(map, "tweet_id") ?? Str(map, "id"), 128);
   preview.WatchLevel = Clip(Str(map, "level") ?? Str(map, "signal"), 40);
   preview.ForecastWindow = Clip(Str(map, "forecast_window") ?? Str(map, "window"), 120);
   preview.Text = Clip(Str(map, "display_text") ?? Str(map, "text") ?? LocalizedText(Get(map, "excerpt")), 400);
   preview.SourceUrl = SanitizeUrl(Str(map, "tweet_url") ?? Str(map, "source_url") ?? Str(map, "sourceUrl"), delegate(string text) { result.Notes.Add(text); }, "watch.url");
   double? chance = Num(map, "reset_chance") ?? Num(map, "chance");
   if (chance.HasValue && chance.Value >= 0 && chance.Value <= 100) preview.ResetChance = (int)Math.Round(chance.Value);
   DateTimeOffset? observedAt = ParseTime(Str(map, "observed_at") ?? Str(map, "observedAt"), "watch.observed_at", result);
   if (observedAt.HasValue) { preview.ObservedAtUtc = observedAt.Value; preview.PublishedAtUtc = observedAt.Value; }
   DateTimeOffset? expiresAt = ParseTime(Str(map, "expires_at") ?? Str(map, "expiresAt"), "watch.expires_at", result);
   if (expiresAt.HasValue) {
    preview.EndUtc = expiresAt.Value;
    if (now >= expiresAt.Value) {
     preview.Kind = ResetPreviewKind.Expired;
     result.Notes.Add("watch：预测窗口已过，站点尚未确认完成；按过期显示，不算作已完成。");
    }
   } else {
    result.Notes.Add("watch：站点未给出窗口时间，不推算时间。");
   }
   if (String.IsNullOrEmpty(preview.WatchLevel)) return null;
   // A signal with no window, no text and no post carries no usable information: report nothing
   // rather than a placeholder forecast.
   if (!preview.EndUtc.HasValue && String.IsNullOrEmpty(preview.Text) && String.IsNullOrEmpty(preview.SourceUrl)) return null;
   return preview;
  }

  static DateTimeOffset? ReadPreviewTime(Dictionary<string, object> map, string key1, string key2, string key3, string key4, ResetListResult result, string field, out bool dateOnly, out DateTime dateValue) {
   dateOnly = false;
   dateValue = DateTime.MinValue;
   string[] keys = new string[] { key1, key2, key3, key4, "date", "dateOnly", "date_only" };
   for (int i = 0; i < keys.Length; i++) {
    if (String.IsNullOrEmpty(keys[i])) continue;
    object raw = Get(map, keys[i]);
    if (raw == null) continue;
    string text = StrOf(raw);
    if (String.IsNullOrEmpty(text)) continue;
    DateTimeOffset parsed;
    if (TryParseExplicitUtc(text, out parsed)) {
     if (IsSaneTime(parsed)) return parsed;
     result.Notes.Add(field + "." + keys[i] + "：时间超出合理范围，未采用。");
     continue;
    }
    DateTime onlyDate;
    if (TryParseDateOnly(text, out onlyDate)) { dateOnly = true; dateValue = onlyDate; return null; }
    result.Notes.Add(field + "." + keys[i] + "：时间缺少时区偏移，未采用。");
   }
   return null;
  }

  static ResetEntry ParseEntryObject(object value, DateTimeOffset now, object sink, string field, bool confirmedDesignated, bool fromPrimary) {
   ResetParseResult result = sink as ResetParseResult;
   ResetListResult list = sink as ResetListResult;
   Action<string> note = delegate(string text) { if (result != null) result.Notes.Add(text); else if (list != null) list.Notes.Add(text); };
   Action skip = delegate { if (result != null) result.Skipped++; else if (list != null) list.Skipped++; };
   if (value == null) { note(field + "：条目为空。"); skip(); return null; }
   Dictionary<string, object> map = AsMap(value);
   if (map == null) { note(field + "：条目不是对象。"); skip(); return null; }

   string id = Clip(Str(map, "id") ?? Str(map, "tweet_id") ?? Str(map, "tweetId"), 128);
   if (String.IsNullOrEmpty(id)) { note(field + "：缺少 ID，已跳过。"); skip(); return null; }

   ResetEntry entry = new ResetEntry();
   entry.Id = id;
   entry.FromPrimary = fromPrimary;
   entry.FromSecondary = !fromPrimary;
   entry.Kind = ParseKind(Str(map, "kind") ?? Str(map, "reset_type") ?? Str(map, "resetType") ?? Str(map, "type"));
   entry.Scope = ParseScope(Str(map, "scope") ?? Str(map, "applicability"));
   Dictionary<string, object> source = AsMap(Get(map, "source"));
   // The site endpoint sends "source" as a plain string (webhook/observed/backfill); the v1 API
   // sends it as an object with "type". Both are read without inferring anything else.
   string sourceKind = Str(map, "sourceKind") ?? Str(map, "source_kind") ?? StrOf(Get(map, "source")) ?? Str(source, "type") ?? Str(source, "kind");
   entry.Provenance = ParseProvenance(sourceKind);
   if (entry.Provenance == ResetProvenance.Unknown && id.StartsWith("observed-", StringComparison.OrdinalIgnoreCase)) entry.Provenance = ResetProvenance.Observed;
   if (entry.Provenance == ResetProvenance.Unknown && String.Equals(Str(map, "sourceKind"), "observed", StringComparison.OrdinalIgnoreCase)) entry.Provenance = ResetProvenance.Observed;

   entry.Title = Clip(LocalizedText(Get(map, "title")) ?? LocalizedText(Get(map, "headline")), 200);
   entry.Summary = Clip(LocalizedText(Get(map, "summary")) ?? LocalizedText(Get(map, "description")), 800);
   string rawText = Clip(Str(map, "text") ?? Str(map, "display_text") ?? Str(map, "source_text"), 800);
   entry.SourceExcerpt = Clip(LocalizedText(Get(map, "sourceExcerpt")) ?? LocalizedText(Get(map, "excerpt")) ?? rawText, 600);
   if (String.IsNullOrEmpty(entry.Summary) && !String.IsNullOrEmpty(rawText)) entry.Summary = rawText;

   string url = Str(map, "sourceUrl") ?? Str(map, "source_url") ?? Str(map, "url") ?? Str(map, "tweet_url") ?? Str(source, "url");
   entry.SourceUrl = SanitizeUrl(url, note, "来源链接");

   string published = Str(map, "announcedAt") ?? Str(map, "announced_at") ?? Str(map, "publishedAt") ?? Str(map, "published_at") ?? Str(map, "createdAt") ?? Str(map, "created_at") ?? Str(map, "observedAt") ?? Str(map, "observed_at");
   DateTimeOffset? publishedAt = ParseTime(published, field + ".announcedAt", sink);
   if (!publishedAt.HasValue) {
    entry.PublishedAtUtc = DateTimeOffset.MinValue;
    entry.Confidence = ResetConfidence.Ambiguous;
    entry.CompletionWording = false;
    note(field + "：" + id + " 缺少带时区的发布时间，按信息不足处理，不参与提示。");
    // A list entry that cannot be placed in time cannot be ordered or deduplicated safely.
    if (!fromPrimary) { skip(); return null; }
    return entry;
   }
   entry.PublishedAtUtc = publishedAt.Value;
   // A publication time in the future is a data error: keep the record visible but never trust it.
   if (entry.PublishedAtUtc > now.AddDays(1)) {
    entry.Confidence = ResetConfidence.Ambiguous;
    note(field + "：" + id + " 发布时间在未来，按数据异常处理，不参与提示。");
    return entry;
   }

   if (String.IsNullOrEmpty(entry.Title)) entry.Title = DefaultTitle(entry.Kind);

   ResetConfidence confidence;
   if (entry.Provenance == ResetProvenance.Observed) confidence = ResetConfidence.Observed;
   else confidence = ResetConfidence.Reported;
   if (confirmedDesignated && entry.Kind == ResetKind.Regular && entry.Provenance != ResetProvenance.Observed) {
    confidence = ResetConfidence.Confirmed;
   } else if (entry.Kind == ResetKind.Regular && entry.Provenance != ResetProvenance.Observed) {
    string wording = (entry.SourceExcerpt ?? "") + " " + (entry.Summary ?? "") + " " + (entry.Title ?? "");
    if (HasCompletionWording(wording)) {
     entry.CompletionWording = true;
     note(field + "：" + id + " 原帖措辞含完成表述，但上游未将其列为最新已确认重置，置信度保持“公告表述”。");
    }
   }
   entry.Confidence = confidence;
   return entry;
  }

  // Accepts only explicit ISO 8601 instants that carry Z or an explicit numeric offset.
  public static bool TryParseExplicitUtc(string text, out DateTimeOffset value) {
   value = DateTimeOffset.MinValue;
   if (String.IsNullOrWhiteSpace(text)) return false;
   string trimmed = text.Trim();
   if (trimmed.Length < 17 || trimmed.Length > 40) return false;
   if (!Char.IsDigit(trimmed[0]) || trimmed[4] != '-' || trimmed[7] != '-') return false;
   if (trimmed[10] != 'T' && trimmed[10] != 't' && trimmed[10] != ' ') return false;
   string tail = trimmed.Substring(10);
   int zoneIndex = -1;
   for (int i = tail.Length - 1; i >= 0; i--) {
    char c = tail[i];
    if (c == 'Z' || c == 'z') { zoneIndex = i; break; }
    if (c == '+' || c == '-') { zoneIndex = i; break; }
   }
   if (zoneIndex < 0) return false;
   string zone = tail.Substring(zoneIndex);
   bool zoneOk = false;
   if (zone.Length == 1 && (zone[0] == 'Z' || zone[0] == 'z')) zoneOk = true;
   else if (zone.Length == 6 && (zone[0] == '+' || zone[0] == '-') && zone[3] == ':' && Char.IsDigit(zone[1]) && Char.IsDigit(zone[2]) && Char.IsDigit(zone[4]) && Char.IsDigit(zone[5])) zoneOk = true;
   if (!zoneOk) return false;
   string body = tail.Substring(0, zoneIndex);
   if (body.IndexOf(':') < 0) return false;
   DateTimeOffset parsed;
   if (!DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return false;
   value = parsed.ToUniversalTime();
   return true;
  }

  // Pure date, no time component: kept vague on purpose.
  public static bool TryParseDateOnly(string text, out DateTime value) {
   value = DateTime.MinValue;
   if (String.IsNullOrWhiteSpace(text)) return false;
   string trimmed = text.Trim();
   if (trimmed.Length != 10) return false;
   if (trimmed[4] != '-' || trimmed[7] != '-') return false;
   if (!Char.IsDigit(trimmed[0]) || !Char.IsDigit(trimmed[1]) || !Char.IsDigit(trimmed[2]) || !Char.IsDigit(trimmed[3])) return false;
   if (!Char.IsDigit(trimmed[5]) || !Char.IsDigit(trimmed[6])) return false;
   if (!Char.IsDigit(trimmed[8]) || !Char.IsDigit(trimmed[9])) return false;
   return DateTime.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
  }

  // A bare date is ambiguous by up to +14/-12 hours, so it is only "definitely past" once the
  // entire calendar date has ended everywhere: date midnight UTC + 2 days.
  internal static bool IsDateDefinitelyPast(DateTime date, DateTimeOffset now) {
   DateTime deadline = new DateTime(date.Year, date.Month, date.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(2);
   return now.UtcDateTime >= deadline;
  }

  static bool IsSaneTime(DateTimeOffset value) {
   return value.Year >= 2000 && value.Year <= 2100;
  }

  static DateTimeOffset? ParseTime(string text, string field, object sink) {
   if (String.IsNullOrWhiteSpace(text)) return null;
   DateTimeOffset parsed;
   if (TryParseExplicitUtc(text, out parsed)) {
    if (!IsSaneTime(parsed)) {
     AddNote(sink, field + "：时间超出合理范围，未采用。");
     return null;
    }
    return parsed;
   }
   DateTime date;
   if (TryParseDateOnly(text, out date)) { AddNote(sink, field + "：只有日期没有时刻，未采用为精确时间。"); return null; }
   AddNote(sink, field + "：缺少时区偏移，未采用。");
   return null;
  }

  static void AddNote(object sink, string text) {
   ResetParseResult result = sink as ResetParseResult;
   if (result != null) { result.Notes.Add(text); return; }
   ResetListResult list = sink as ResetListResult;
   if (list != null) list.Notes.Add(text);
  }

  static string SanitizeUrl(string url, Action<string> note, string field) {
   if (String.IsNullOrWhiteSpace(url)) { note(field + "：缺少来源链接。"); return null; }
   string trimmed = url.Trim();
   if (trimmed.Length > 512) { note(field + "：链接过长，已忽略。"); return null; }
   Uri uri;
   if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri)) { note(field + "：链接无效，已忽略。"); return null; }
   if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) { note(field + "：链接协议不受支持，已忽略。"); return null; }
   if (!String.IsNullOrEmpty(uri.UserInfo)) { note(field + "：链接包含用户名信息，已忽略。"); return null; }
   return uri.AbsoluteUri;
  }

  static string DefaultTitle(ResetKind kind) {
   switch (kind) {
    case ResetKind.Regular: return "Codex 用量重置公告";
    case ResetKind.Banked: return "Codex 备用重置额度公告";
    case ResetKind.Compensation: return "Codex 定向补偿公告";
    case ResetKind.Mixed: return "Codex 重置与备用额度公告";
    default: return "Codex 公告";
   }
  }

  static ResetKind ParseKind(string text) {
   if (String.IsNullOrWhiteSpace(text)) return ResetKind.Unknown;
   string value = text.Trim().ToLowerInvariant();
   if (value == "regular" || value == "usage" || value == "usage_reset" || value == "reset" || value == "rate_limit" || value == "rate_limit_reset") return ResetKind.Regular;
   if (value == "banked" || value == "banked_credit" || value == "banked_reset" || value == "credit" || value == "saved" || value == "saved_credit") return ResetKind.Banked;
   if (value == "compensation" || value == "compensate" || value == "replacement") return ResetKind.Compensation;
   if (value == "mixed" || value == "both" || value == "reset_and_credit" || value == "reset_plus_credit") return ResetKind.Mixed;
   return ResetKind.Unknown;
  }

  static ResetScope ParseScope(string text) {
   if (String.IsNullOrWhiteSpace(text)) return ResetScope.Unspecified;
   string value = text.Trim().ToLowerInvariant();
   if (value == "broad" || value == "global" || value == "all" || value == "everyone") return ResetScope.Broad;
   if (value == "limited" || value == "targeted" || value == "partial" || value == "some" || value == "affected") return ResetScope.Limited;
   return ResetScope.Unspecified;
  }

  static ResetProvenance ParseProvenance(string text) {
   if (String.IsNullOrWhiteSpace(text)) return ResetProvenance.Unknown;
   string value = text.Trim().ToLowerInvariant();
   if (value == "observed" || value == "observation" || value == "archive_observed" || value == "archive") return ResetProvenance.Observed;
   if (value == "x_post" || value == "xpost" || value == "x" || value == "tweet" || value == "post" || value == "x_reply") return ResetProvenance.XPost;
   // The site endpoint ingests reviewed X posts through a webhook and backfills older ones.
   // Both are still X announcements, never an independent confirmation.
   if (value == "webhook" || value == "backfill" || value == "web" || value == "reviewed_x") return ResetProvenance.XPost;
   return ResetProvenance.Unknown;
  }

  static bool IsDelayedStatus(string status) {
   if (String.IsNullOrWhiteSpace(status)) return false;
   string value = status.Trim().ToLowerInvariant();
   return value == "delayed" || value == "stale" || value == "error" || value == "failed" || value == "blocked";
  }

  static bool IsExpiredStatus(string status) {
   if (String.IsNullOrWhiteSpace(status)) return false;
   string value = status.Trim().ToLowerInvariant();
   return value == "expired" || value == "cancelled" || value == "canceled" || value == "withdrawn" || value == "lapsed";
  }

  static bool IsDoneStatus(string status) {
   if (String.IsNullOrWhiteSpace(status)) return false;
   string value = status.Trim().ToLowerInvariant();
   return value == "completed" || value == "complete" || value == "done" || value == "delivered" || value == "finished";
  }

  // Completion wording is only used to *demote* trust, never to promote an entry to confirmed.
  internal static bool HasCompletionWording(string text) {
   if (String.IsNullOrWhiteSpace(text)) return false;
   string value = text.ToLowerInvariant();
   if (value.IndexOf("not complete", StringComparison.Ordinal) >= 0) return false;
   if (value.IndexOf("incomplete", StringComparison.Ordinal) >= 0) return false;
   string[] patterns = new string[] {
    "propagated", "is complete", "completed", "confirmed complete", "rollout confirmed", "rolled out",
    "landed across all accounts", "is live", "已推送", "推送完成", "已完成推送", "已全部推送", "全部传播",
    "已传播", "已到账", "已生效", "已落地"
   };
   for (int i = 0; i < patterns.Length; i++) if (value.IndexOf(patterns[i], StringComparison.Ordinal) >= 0) return true;
   return false;
  }

  static double? SanitizeDays(double? value) {
   if (!value.HasValue) return null;
   if (Double.IsNaN(value.Value) || Double.IsInfinity(value.Value)) return null;
   if (value.Value < 0 || value.Value > 100000) return null;
   return value;
  }

  static bool TryDeserializeMap(string json, out Dictionary<string, object> root, out string error) {
   root = null;
   error = null;
   if (String.IsNullOrWhiteSpace(json)) { error = "响应为空。"; return false; }
   object parsed;
   try {
    JavaScriptSerializer serializer = new JavaScriptSerializer();
    serializer.MaxJsonLength = MaxParseChars;
    parsed = serializer.DeserializeObject(json);
   } catch (Exception) { error = "返回内容不是有效 JSON。"; return false; }
   root = parsed as Dictionary<string, object>;
   if (root == null) { error = "返回内容不是 JSON 对象。"; return false; }
   return true;
  }

  internal static bool Has(Dictionary<string, object> map, string key) {
   if (map == null) return false;
   if (map.ContainsKey(key)) return true;
   foreach (KeyValuePair<string, object> pair in map) if (String.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)) return true;
   return false;
  }

  internal static object Get(Dictionary<string, object> map, string key) {
   if (map == null || key == null) return null;
   object value;
   if (map.TryGetValue(key, out value)) return value;
   foreach (KeyValuePair<string, object> pair in map) if (String.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)) return pair.Value;
   return null;
  }

  internal static Dictionary<string, object> AsMap(object value) { return value as Dictionary<string, object>; }

  internal static string Str(Dictionary<string, object> map, string key) { return StrOf(Get(map, key)); }

  internal static string StrOf(object value) {
   if (value == null) return null;
   string text = value as string;
   if (text != null) return text;
   if (value is int || value is long || value is double || value is decimal) return Convert.ToString(value, CultureInfo.InvariantCulture);
   if (value is bool) return ((bool)value) ? "true" : "false";
   return null;
  }

  internal static bool? Bool(Dictionary<string, object> map, string key) {
   object value = Get(map, key);
   if (value is bool) return (bool)value;
   string text = value as string;
   if (text == null) return null;
   if (String.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) return true;
   if (String.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) return false;
   return null;
  }

  internal static double? Num(Dictionary<string, object> map, string key) {
   object value = Get(map, key);
   if (value is int) return (int)value;
   if (value is long) return (long)value;
   if (value is double) return (double)value;
   if (value is decimal) return (double)(decimal)value;
   string text = value as string;
   double parsed;
   if (text != null && Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) return parsed;
   return null;
  }

  internal static string LocalizedText(object value) {
   if (value == null) return null;
   string direct = value as string;
   if (direct != null) return Clip(direct, 800);
   Dictionary<string, object> map = AsMap(value);
   if (map == null) return null;
   string localized = StrOf(Get(map, "zh"));
   if (String.IsNullOrWhiteSpace(localized)) localized = StrOf(Get(map, "en"));
   if (String.IsNullOrWhiteSpace(localized)) localized = StrOf(Get(map, "text"));
   if (String.IsNullOrWhiteSpace(localized)) localized = StrOf(Get(map, "value"));
   if (String.IsNullOrWhiteSpace(localized)) {
    foreach (KeyValuePair<string, object> pair in map) {
     string candidate = pair.Value as string;
     if (!String.IsNullOrWhiteSpace(candidate)) { localized = candidate; break; }
    }
   }
   return String.IsNullOrWhiteSpace(localized) ? null : Clip(localized, 800);
  }

  internal static string Clip(string text, int max) { return ResetFormat.Clip(text, max); }
 }

 public static class ResetScheduler {
  // Base interval, doubling on consecutive failures, capped. Never below one minute.
  public static TimeSpan NextDelay(int consecutiveFailures, ResetOptions options) {
   ResetOptions opt = options ?? new ResetOptions();
   double baseMinutes = opt.PollInterval.TotalMinutes;
   double capMinutes = opt.MaxPollInterval.TotalMinutes;
   if (baseMinutes < 1) baseMinutes = 1;
   if (capMinutes < baseMinutes) capMinutes = baseMinutes;
   if (consecutiveFailures < 0) consecutiveFailures = 0;
   if (consecutiveFailures > 30) consecutiveFailures = 30;
   double minutes = baseMinutes * Math.Pow(2, consecutiveFailures);
   if (minutes > capMinutes) minutes = capMinutes;
   return TimeSpan.FromMinutes(minutes);
  }
 }

 public static class ResetSnapshotBuilder {
  public static ResetSnapshot Compose(ResetParseResult status, ResetListResult list, ResetSnapshot previous, ResetOptions options, DateTimeOffset now) {
   ResetOptions opt = (options ?? new ResetOptions()).Clone().Validate();
   ResetSnapshot next = new ResetSnapshot();
   next.StaleAfter = opt.StaleAfter;
   next.BuiltAtUtc = now;
   next.LastCheckUtc = now;
   next.LastSuccessUtc = now;
   next.HasError = false;
   next.LastError = null;
   next.LastErrorUtc = null;
   next.ConsecutiveFailures = 0;
   if (previous != null) next.SecondaryError = previous.SecondaryError;

   bool statusOk = status != null && status.Ok;
   bool listOk = list != null && list.Ok;

   if (statusOk) {
    next.SourceFreshKnown = status.SourceFreshKnown;
    next.SourceFresh = status.SourceFresh;
    next.XSourceDelayed = status.XSourceDelayed;
    next.XSourceStatus = status.XSourceStatus;
    next.UpstreamCheckedAtUtc = status.UpstreamCheckedAtUtc;
    next.UpstreamGeneratedAtUtc = status.UpstreamGeneratedAtUtc;
    next.XSourceCheckedAtUtc = status.XSourceCheckedAtUtc;
    next.TotalAnnouncements = status.Total;
    next.AverageGapDays = status.AverageGapDays;
    next.LongestGapDays = status.LongestGapDays;
    for (int i = 0; i < status.Notes.Count; i++) next.Notes.Add(status.Notes[i]);
   } else if (previous != null) {
    next.SourceFreshKnown = previous.SourceFreshKnown;
    next.SourceFresh = previous.SourceFresh;
    next.XSourceDelayed = previous.XSourceDelayed;
    next.XSourceStatus = previous.XSourceStatus;
    next.UpstreamCheckedAtUtc = previous.UpstreamCheckedAtUtc;
    next.UpstreamGeneratedAtUtc = previous.UpstreamGeneratedAtUtc;
    next.XSourceCheckedAtUtc = previous.XSourceCheckedAtUtc;
    next.TotalAnnouncements = previous.TotalAnnouncements;
    next.AverageGapDays = previous.AverageGapDays;
    next.LongestGapDays = previous.LongestGapDays;
    next.PreviewChecked = previous.PreviewChecked;
   }

   List<ResetEntry> merged = new List<ResetEntry>();
   Dictionary<string, ResetEntry> byId = new Dictionary<string, ResetEntry>(StringComparer.Ordinal);
   if (statusOk) Merge(merged, byId, status.Entries);
   if (listOk) Merge(merged, byId, list.Entries);
   if (listOk) for (int i = 0; i < list.Notes.Count; i++) next.Notes.Add(list.Notes[i]);
   // Site statistics describe the same history the site renders; they are display-only and are
   // never used to predict a reset.
   if (listOk) {
    if (list.Total > 0) next.TotalAnnouncements = list.Total;
    if (list.AverageGapDays.HasValue) next.AverageGapDays = list.AverageGapDays;
   }

   if (merged.Count == 0 && previous != null && previous.RecentEntries != null) {
    for (int i = 0; i < previous.RecentEntries.Count; i++) {
     ResetEntry clone = previous.RecentEntries[i].Clone();
     if (!byId.ContainsKey(clone.Id)) { byId[clone.Id] = clone; merged.Add(clone); }
    }
    if (merged.Count > 0) next.Notes.Add("本次响应没有条目，已保留上一次可信记录。");
   } else if (!statusOk && previous != null && previous.RecentEntries != null) {
    // The primary source is unusable this round; keep its previously trusted records instead of
    // letting a partial response silently erase them.
    int carried = 0;
    for (int i = 0; i < previous.RecentEntries.Count; i++) {
     ResetEntry clone = previous.RecentEntries[i].Clone();
     if (byId.ContainsKey(clone.Id)) continue;
     byId[clone.Id] = clone;
     merged.Add(clone);
     carried++;
    }
    if (carried > 0) next.Notes.Add("记录来源本次不可用，已用上一次可信记录补全 " + carried.ToString(CultureInfo.InvariantCulture) + " 条。");
   }

   merged.Sort(delegate(ResetEntry a, ResetEntry b) {
    bool aValid = a.HasPublishTime;
    bool bValid = b.HasPublishTime;
    if (aValid != bValid) return aValid ? -1 : 1;
    if (!aValid) return String.CompareOrdinal(a.Id, b.Id);
    return b.PublishedAtUtc.CompareTo(a.PublishedAtUtc);
   });

   for (int i = 0; i < merged.Count && i < opt.MaxEntries; i++) next.RecentEntries.Add(merged[i]);
   for (int i = 0; i < merged.Count; i++) if (merged[i].FromPrimary && merged[i].FromSecondary) next.SharedAcrossProviders = true;

   ResetEntry confirmed = null;
   if (statusOk && status.LastConfirmedDirectReset != null && status.LastConfirmedDirectReset.HasPublishTime
    && status.LastConfirmedDirectReset.IsConfirmedDirectReset) {
    ResetEntry existing;
    confirmed = byId.TryGetValue(status.LastConfirmedDirectReset.Id, out existing) ? existing : status.LastConfirmedDirectReset;
   }
   if (confirmed == null) confirmed = FindFirst(next.RecentEntries, ResetEntryFilter.ConfirmedDirect);
   if (confirmed == null && previous != null && previous.LastConfirmedDirectReset != null
    && previous.LastConfirmedDirectReset.HasPublishTime && previous.LastConfirmedDirectReset.IsConfirmedDirectReset)
    confirmed = previous.LastConfirmedDirectReset;
   next.LastConfirmedDirectReset = confirmed;

   ResetEntry banked = FindFirst(next.RecentEntries, ResetEntryFilter.BankedOrMixed);
   if (banked == null && previous != null) banked = previous.LastBankedReset;
   next.LastBankedReset = banked;

   ResetEntry broad = null;
   if (statusOk && status.LatestBroadReset != null) {
    ResetEntry existing;
    broad = byId.TryGetValue(status.LatestBroadReset.Id, out existing) ? existing : status.LatestBroadReset;
   }
   if (broad == null) broad = FindFirst(next.RecentEntries, ResetEntryFilter.BroadRegular);
   if (broad == null && previous != null) broad = previous.LatestBroadReset;
   next.LatestBroadReset = broad;

   ResetEntry update = null;
   if (statusOk && status.LatestUpdate != null) {
    ResetEntry existing;
    update = byId.TryGetValue(status.LatestUpdate.Id, out existing) ? existing : status.LatestUpdate;
   }
   if (update == null && next.RecentEntries.Count > 0) update = next.RecentEntries[0];
   if (update == null && previous != null) update = previous.LatestUpdate;
   next.LatestUpdate = update;

   // The preview has exactly one basis: the codex-resets.com payload (its scheduled/watch fields).
   // A status payload, a failed fetch or a payload without forecast fields may neither invent a
   // preview nor silently clear one.
   bool forecastAnswered = listOk && list.PreviewChecked;
   next.PreviewSourceFailed = !forecastAnswered;
   if (forecastAnswered) {
    next.PreviewChecked = true;
    next.PreviewCheckedAtUtc = now;
    next.Preview = list.Preview;
    if (next.Preview == null) {
     if (previous != null && previous.Preview != null) next.Notes.Add("预告来源本次明确没有预告，已清除上一次的预告。");
     else next.Notes.Add("预告来源本次明确没有预告（scheduled 与 watch 均为空）。");
    }
   } else if (previous != null) {
    next.PreviewChecked = previous.PreviewChecked;
    next.PreviewCheckedAtUtc = previous.PreviewCheckedAtUtc;
    next.Preview = previous.Preview == null ? null : previous.Preview.Clone();
    if (previous.Preview != null) next.Notes.Add("预告来源本次不可用，已保留上一次的可信预告（不代表上游已取消）。");
   }

   // Conservative conflict detection: a newer announcement exists that upstream has not
   // designated as its latest confirmed reset. We keep the confirmed record as-is.
   if (confirmed != null && update != null && update.HasPublishTime && confirmed.HasPublishTime) {
    if (update.PublishedAtUtc > confirmed.PublishedAtUtc && update.Confidence < ResetConfidence.Confirmed && update.Kind == ResetKind.Regular) {
     next.UpstreamConflict = true;
     next.Notes.Add("latest_update 比 latest_confirmed_reset 更新：保留上游确认记录作为“上次确认”，较新公告只作公告表述。");
    }
   }
   if (confirmed != null) {
    for (int i = 0; i < next.RecentEntries.Count; i++) {
     ResetEntry entry = next.RecentEntries[i];
     if (entry.CompletionWording && entry.HasPublishTime && entry.PublishedAtUtc > confirmed.PublishedAtUtc) {
      next.UpstreamConflict = true;
      next.Notes.Add("有较新条目措辞含完成表述（" + entry.Id + "），上游未确认，已保持保守置信度。");
      break;
     }
    }
   }

   next.HasData = next.RecentEntries.Count > 0 || next.LatestUpdate != null || next.LastConfirmedDirectReset != null || next.Preview != null
    || (previous != null && previous.HasData);
   if (!statusOk) {
    // Secondary entries may enrich the list, but they cannot establish overall freshness,
    // a confirmed reset or a cleared schedule.
    if (listOk) next.Notes.Add("记录来源本次不可用：仅 codex-resets.com 可用，已用它补充公告记录，但新鲜度沿用上一次可信状态。");
   }
   if (next.SharedAcrossProviders) next.Notes.Add("两个站点返回了相同公告 ID：同源数据，不构成相互独立证实。");
   if (next.Notes.Count > 12) next.Notes.RemoveRange(12, next.Notes.Count - 12);
   return next;
  }

  static void Merge(List<ResetEntry> merged, Dictionary<string, ResetEntry> byId, List<ResetEntry> entries) {
   if (entries == null) return;
   for (int i = 0; i < entries.Count; i++) {
    ResetEntry entry = entries[i];
    if (entry == null || String.IsNullOrEmpty(entry.Id)) continue;
    ResetEntry existing;
    if (byId.TryGetValue(entry.Id, out existing)) {
     existing.SharedAcrossProviders = true;
     existing.FromPrimary = existing.FromPrimary || entry.FromPrimary;
     existing.FromSecondary = existing.FromSecondary || entry.FromSecondary;
     if (String.IsNullOrEmpty(existing.Title)) existing.Title = entry.Title;
     if (String.IsNullOrEmpty(existing.Summary)) existing.Summary = entry.Summary;
     if (String.IsNullOrEmpty(existing.SourceExcerpt)) existing.SourceExcerpt = entry.SourceExcerpt;
     if (String.IsNullOrEmpty(existing.SourceUrl)) existing.SourceUrl = entry.SourceUrl;
     if (entry.Confidence > existing.Confidence) existing.Confidence = entry.Confidence;
     existing.CompletionWording = existing.CompletionWording || entry.CompletionWording;
     continue;
    }
    byId[entry.Id] = entry;
    merged.Add(entry);
   }
  }

  static ResetEntry FindFirst(List<ResetEntry> entries, int filter) {
   if (entries == null) return null;
   ResetEntry best = null;
   for (int i = 0; i < entries.Count; i++) {
    ResetEntry entry = entries[i];
    if (entry == null || !entry.HasPublishTime) continue;
    bool match;
    if (filter == ResetEntryFilter.ConfirmedDirect) match = entry.IsConfirmedDirectReset;
    else if (filter == ResetEntryFilter.BankedOrMixed) match = entry.Kind == ResetKind.Banked || entry.Kind == ResetKind.Mixed;
    else match = entry.Kind == ResetKind.Regular && entry.Scope == ResetScope.Broad && !entry.IsObserved;
    if (!match) continue;
    if (best == null || entry.PublishedAtUtc > best.PublishedAtUtc) best = entry;
   }
   return best;
  }
 }

 internal static class ResetEntryFilter {
  public const int ConfirmedDirect = 1;
  public const int BankedOrMixed = 2;
  public const int BroadRegular = 3;
 }

 internal sealed class CachedSeen {
  public string Key { get; set; }
  public string Value { get; set; }
 }

 internal sealed class CachedEntry {
  public string Id { get; set; }
  public int Kind { get; set; }
  public int Scope { get; set; }
  public int Provenance { get; set; }
  public int Confidence { get; set; }
  public string PublishedAtUtc { get; set; }
  public string Title { get; set; }
  public string Summary { get; set; }
  public string SourceExcerpt { get; set; }
  public string SourceUrl { get; set; }
  public bool CompletionWording { get; set; }
  public bool SharedAcrossProviders { get; set; }
  public bool FromPrimary { get; set; }
  public bool FromSecondary { get; set; }
 }

 internal sealed class CachedPreview {
  public int Kind { get; set; }
  public string StartUtc { get; set; }
  public string EndUtc { get; set; }
  public string DateOnly { get; set; }
  public string FieldName { get; set; }
  public string Text { get; set; }
  public string Id { get; set; }
  public string StatusText { get; set; }
  public string PublishedAtUtc { get; set; }
  public string SourceUrl { get; set; }
  public bool Overdue { get; set; }
  public bool Banked { get; set; }
  public string WatchLevel { get; set; }
  public int ResetChance { get; set; }
  public string ForecastWindow { get; set; }
  public string ObservedAtUtc { get; set; }
 }

 internal sealed class CachedState {
  public int Version { get; set; }
  public string SavedAtUtc { get; set; }
  public string LastCheckUtc { get; set; }
  public string LastSuccessUtc { get; set; }
  public List<CachedEntry> Entries { get; set; }
  public CachedPreview Preview { get; set; }
  public bool PreviewChecked { get; set; }
  public bool SourceFreshKnown { get; set; }
  public bool SourceFresh { get; set; }
  public bool XSourceDelayed { get; set; }
  public string XSourceStatus { get; set; }
  public string UpstreamCheckedAtUtc { get; set; }
  public string UpstreamGeneratedAtUtc { get; set; }
  public string XSourceCheckedAtUtc { get; set; }
  public int Total { get; set; }
  public string AverageGapDays { get; set; }
  public string LongestGapDays { get; set; }
  public bool SharedAcrossProviders { get; set; }
  public bool UpstreamConflict { get; set; }
  public string PreviewCheckedAtUtc { get; set; }
  public bool PreviewSourceFailed { get; set; }
  public bool BaselineDone { get; set; }
  public List<CachedSeen> Seen { get; set; }
 }

 internal static class ResetCacheCodec {
  // v2: the preview also carries its signal metadata and the time the forecast source answered.
  public const int Version = 2;
  public const int MaxSeen = 400;

  public static CachedState ToCache(ResetSnapshot snapshot, List<CachedSeen> seen, DateTimeOffset now) {
   CachedState state = new CachedState();
   state.Version = Version;
   state.SavedAtUtc = snapshot.BuiltAtUtc.ToString("o", CultureInfo.InvariantCulture);
   state.LastCheckUtc = Iso(snapshot.LastCheckUtc);
   state.LastSuccessUtc = Iso(snapshot.LastSuccessUtc);
   state.Entries = new List<CachedEntry>();
   for (int i = 0; i < snapshot.RecentEntries.Count; i++) {
    ResetEntry entry = snapshot.RecentEntries[i];
    CachedEntry cached = new CachedEntry();
    cached.Id = entry.Id; cached.Kind = (int)entry.Kind; cached.Scope = (int)entry.Scope;
    cached.Provenance = (int)entry.Provenance; cached.Confidence = (int)entry.Confidence;
    cached.PublishedAtUtc = Iso(entry.PublishedAtUtc);
    cached.Title = ResetFormat.Clip(entry.Title, 200); cached.Summary = ResetFormat.Clip(entry.Summary, 800);
    cached.SourceExcerpt = ResetFormat.Clip(entry.SourceExcerpt, 600); cached.SourceUrl = entry.SourceUrl;
    cached.CompletionWording = entry.CompletionWording; cached.SharedAcrossProviders = entry.SharedAcrossProviders;
    cached.FromPrimary = entry.FromPrimary; cached.FromSecondary = entry.FromSecondary;
    state.Entries.Add(cached);
   }
   if (snapshot.Preview != null) {
    CachedPreview preview = new CachedPreview();
    preview.Kind = (int)snapshot.Preview.Kind;
    preview.StartUtc = Iso(snapshot.Preview.StartUtc);
    preview.EndUtc = Iso(snapshot.Preview.EndUtc);
    preview.DateOnly = snapshot.Preview.DateOnly.HasValue ? snapshot.Preview.DateOnly.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    preview.FieldName = snapshot.Preview.FieldName; preview.Text = ResetFormat.Clip(snapshot.Preview.Text, 400);
    preview.Id = snapshot.Preview.Id; preview.StatusText = snapshot.Preview.StatusText;
    preview.PublishedAtUtc = Iso(snapshot.Preview.PublishedAtUtc);
    preview.SourceUrl = snapshot.Preview.SourceUrl; preview.Overdue = snapshot.Preview.Overdue;
    preview.Banked = snapshot.Preview.Banked; preview.WatchLevel = snapshot.Preview.WatchLevel;
    preview.ResetChance = snapshot.Preview.ResetChance; preview.ForecastWindow = snapshot.Preview.ForecastWindow;
    preview.ObservedAtUtc = Iso(snapshot.Preview.ObservedAtUtc);
    state.Preview = preview;
   }
   state.PreviewChecked = snapshot.PreviewChecked;
   state.PreviewCheckedAtUtc = Iso(snapshot.PreviewCheckedAtUtc);
   state.PreviewSourceFailed = snapshot.PreviewSourceFailed;
   state.SourceFreshKnown = snapshot.SourceFreshKnown; state.SourceFresh = snapshot.SourceFresh;
   state.XSourceDelayed = snapshot.XSourceDelayed; state.XSourceStatus = snapshot.XSourceStatus;
   state.UpstreamCheckedAtUtc = Iso(snapshot.UpstreamCheckedAtUtc);
   state.UpstreamGeneratedAtUtc = Iso(snapshot.UpstreamGeneratedAtUtc);
   state.XSourceCheckedAtUtc = Iso(snapshot.XSourceCheckedAtUtc);
   state.Total = snapshot.TotalAnnouncements;
   state.AverageGapDays = snapshot.AverageGapDays.HasValue ? snapshot.AverageGapDays.Value.ToString("R", CultureInfo.InvariantCulture) : null;
   state.LongestGapDays = snapshot.LongestGapDays.HasValue ? snapshot.LongestGapDays.Value.ToString("R", CultureInfo.InvariantCulture) : null;
   state.SharedAcrossProviders = snapshot.SharedAcrossProviders;
   state.UpstreamConflict = snapshot.UpstreamConflict;
   state.Seen = new List<CachedSeen>(seen);
   return state;
  }

  public static CachedState Validate(CachedState state) {
   if (state == null || state.Version != Version) return null;
   if (state.Entries == null) state.Entries = new List<CachedEntry>();
   if (state.Entries.Count > 1000) return null;
   List<CachedEntry> cleanEntries = new List<CachedEntry>();
   for (int i = 0; i < state.Entries.Count; i++) {
    CachedEntry entry = state.Entries[i];
    if (entry == null) continue;
    if (String.IsNullOrEmpty(entry.Id) || entry.Id.Length > 128) continue;
    DateTimeOffset parsed;
    if (!ResetParser.TryParseExplicitUtc(entry.PublishedAtUtc, out parsed)) continue;
    if (entry.Kind < 0 || entry.Kind > 4) continue;
    if (entry.Scope < 0 || entry.Scope > 2) continue;
    if (entry.Provenance < 0 || entry.Provenance > 2) continue;
    if (entry.Confidence < 0 || entry.Confidence > 4) continue;
    entry.Title = ResetFormat.Clip(entry.Title, 200);
    entry.Summary = ResetFormat.Clip(entry.Summary, 800);
    entry.SourceExcerpt = ResetFormat.Clip(entry.SourceExcerpt, 600);
    if (!String.IsNullOrEmpty(entry.SourceUrl) && entry.SourceUrl.Length > 512) entry.SourceUrl = null;
    cleanEntries.Add(entry);
   }
   state.Entries = cleanEntries;
   if (state.Preview != null) {
    if (state.Preview.Kind < 0 || state.Preview.Kind > 4) state.Preview = null;
    else {
     state.Preview.Text = ResetFormat.Clip(state.Preview.Text, 400);
     state.Preview.WatchLevel = ResetFormat.Clip(state.Preview.WatchLevel, 40);
     state.Preview.ForecastWindow = ResetFormat.Clip(state.Preview.ForecastWindow, 120);
     if (state.Preview.ResetChance < 0 || state.Preview.ResetChance > 100) state.Preview.ResetChance = 0;
     if (!String.IsNullOrEmpty(state.Preview.SourceUrl) && state.Preview.SourceUrl.Length > 512) state.Preview.SourceUrl = null;
     DateTimeOffset validated;
     if (!String.IsNullOrEmpty(state.Preview.StartUtc) && !ResetParser.TryParseExplicitUtc(state.Preview.StartUtc, out validated)) state.Preview.StartUtc = null;
     if (!String.IsNullOrEmpty(state.Preview.EndUtc) && !ResetParser.TryParseExplicitUtc(state.Preview.EndUtc, out validated)) state.Preview.EndUtc = null;
     DateTime dateOnly;
     if (!String.IsNullOrEmpty(state.Preview.DateOnly) && !ResetParser.TryParseDateOnly(state.Preview.DateOnly, out dateOnly)) state.Preview.DateOnly = null;
    }
   }
   if (state.Seen == null) state.Seen = new List<CachedSeen>();
   if (state.Seen.Count > MaxSeen) state.Seen.RemoveRange(0, state.Seen.Count - MaxSeen);
   List<CachedSeen> cleanSeen = new List<CachedSeen>();
   for (int i = 0; i < state.Seen.Count; i++) {
    CachedSeen seen = state.Seen[i];
    if (seen == null || String.IsNullOrEmpty(seen.Key) || seen.Key.Length > 200) continue;
    if (seen.Value != null && seen.Value.Length > 200) seen.Value = seen.Value.Substring(0, 200);
    cleanSeen.Add(seen);
   }
   state.Seen = cleanSeen;
   if (state.Total < 0 || state.Total > 1000000) state.Total = 0;
   if (state.LastSuccessUtc != null) {
    DateTimeOffset parsed;
    if (!ResetParser.TryParseExplicitUtc(state.LastSuccessUtc, out parsed)) state.LastSuccessUtc = null;
   }
   if (state.LastCheckUtc != null) {
    DateTimeOffset parsed;
    if (!ResetParser.TryParseExplicitUtc(state.LastCheckUtc, out parsed)) state.LastCheckUtc = null;
   }
   if (state.PreviewCheckedAtUtc != null) {
    DateTimeOffset parsed;
    if (!ResetParser.TryParseExplicitUtc(state.PreviewCheckedAtUtc, out parsed)) state.PreviewCheckedAtUtc = null;
   }
   return state;
  }

  public static ResetSnapshot FromCache(CachedState state, TimeSpan staleAfter) {
   ResetSnapshot snapshot = new ResetSnapshot();
   snapshot.StaleAfter = staleAfter;
   snapshot.PreviewChecked = state.PreviewChecked;
   snapshot.SourceFreshKnown = state.SourceFreshKnown;
   snapshot.SourceFresh = state.SourceFresh;
   snapshot.XSourceDelayed = state.XSourceDelayed;
   snapshot.XSourceStatus = state.XSourceStatus;
   snapshot.UpstreamCheckedAtUtc = ParseIso(state.UpstreamCheckedAtUtc);
   snapshot.UpstreamGeneratedAtUtc = ParseIso(state.UpstreamGeneratedAtUtc);
   snapshot.XSourceCheckedAtUtc = ParseIso(state.XSourceCheckedAtUtc);
   snapshot.LastCheckUtc = ParseIso(state.LastCheckUtc);
   snapshot.LastSuccessUtc = ParseIso(state.LastSuccessUtc);
   snapshot.TotalAnnouncements = state.Total;
   double parsed;
   if (!String.IsNullOrEmpty(state.AverageGapDays) && Double.TryParse(state.AverageGapDays, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) snapshot.AverageGapDays = parsed;
   if (!String.IsNullOrEmpty(state.LongestGapDays) && Double.TryParse(state.LongestGapDays, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) snapshot.LongestGapDays = parsed;
   snapshot.SharedAcrossProviders = state.SharedAcrossProviders;
   snapshot.UpstreamConflict = state.UpstreamConflict;
   for (int i = 0; i < state.Entries.Count; i++) {
    CachedEntry cached = state.Entries[i];
    ResetEntry entry = new ResetEntry();
    entry.Id = cached.Id; entry.Kind = (ResetKind)cached.Kind; entry.Scope = (ResetScope)cached.Scope;
    entry.Provenance = (ResetProvenance)cached.Provenance; entry.Confidence = (ResetConfidence)cached.Confidence;
    DateTimeOffset publishedAt;
    entry.PublishedAtUtc = ResetParser.TryParseExplicitUtc(cached.PublishedAtUtc, out publishedAt) ? publishedAt : DateTimeOffset.MinValue;
    entry.Title = cached.Title; entry.Summary = cached.Summary; entry.SourceExcerpt = cached.SourceExcerpt;
    entry.SourceUrl = cached.SourceUrl; entry.CompletionWording = cached.CompletionWording;
    entry.SharedAcrossProviders = cached.SharedAcrossProviders; entry.FromPrimary = cached.FromPrimary;
    entry.FromSecondary = cached.FromSecondary;
    snapshot.RecentEntries.Add(entry);
   }
   if (snapshot.RecentEntries.Count > 0) {
    snapshot.LatestUpdate = snapshot.RecentEntries[0];
    for (int i = 0; i < snapshot.RecentEntries.Count; i++) {
     ResetEntry entry = snapshot.RecentEntries[i];
     if (entry.IsConfirmedDirectReset && snapshot.LastConfirmedDirectReset == null) snapshot.LastConfirmedDirectReset = entry;
     if ((entry.Kind == ResetKind.Banked || entry.Kind == ResetKind.Mixed) && snapshot.LastBankedReset == null) snapshot.LastBankedReset = entry;
     if (entry.Kind == ResetKind.Regular && entry.Scope == ResetScope.Broad && !entry.IsObserved && snapshot.LatestBroadReset == null) snapshot.LatestBroadReset = entry;
    }
   }
   if (state.Preview != null) {
    ResetPreview preview = new ResetPreview();
    preview.Kind = (ResetPreviewKind)state.Preview.Kind;
    preview.StartUtc = ParseIso(state.Preview.StartUtc);
    preview.EndUtc = ParseIso(state.Preview.EndUtc);
    DateTime dateOnly;
    if (!String.IsNullOrEmpty(state.Preview.DateOnly) && ResetParser.TryParseDateOnly(state.Preview.DateOnly, out dateOnly)) preview.DateOnly = dateOnly;
    preview.FieldName = state.Preview.FieldName; preview.Text = state.Preview.Text; preview.Id = state.Preview.Id;
    preview.StatusText = state.Preview.StatusText; preview.PublishedAtUtc = ParseIso(state.Preview.PublishedAtUtc) ?? DateTimeOffset.MinValue;
    preview.SourceUrl = state.Preview.SourceUrl; preview.Overdue = state.Preview.Overdue;
    preview.Banked = state.Preview.Banked; preview.WatchLevel = state.Preview.WatchLevel;
    preview.ResetChance = state.Preview.ResetChance; preview.ForecastWindow = state.Preview.ForecastWindow;
    preview.ObservedAtUtc = ParseIso(state.Preview.ObservedAtUtc) ?? DateTimeOffset.MinValue;
    snapshot.Preview = preview;
   }
   snapshot.PreviewCheckedAtUtc = ParseIso(state.PreviewCheckedAtUtc);
   snapshot.PreviewSourceFailed = state.PreviewSourceFailed;
   snapshot.BuiltAtUtc = ParseIso(state.SavedAtUtc) ?? DateTimeOffset.MinValue;
   snapshot.HasData = snapshot.RecentEntries.Count > 0 || snapshot.Preview != null;
   snapshot.Notes.Add("本地缓存：以下时间为上次成功刷新时保存的状态。");
   return snapshot;
  }

  static string Iso(DateTimeOffset? value) {
   if (!value.HasValue || value.Value <= DateTimeOffset.MinValue.AddYears(20)) return null;
   return value.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
  }

  static DateTimeOffset? ParseIso(string text) {
   DateTimeOffset parsed;
   if (ResetParser.TryParseExplicitUtc(text, out parsed)) return parsed;
   return null;
  }
 }

 internal sealed class ResetCacheStore {
  readonly string path;
  readonly string tempPath;
  readonly int maxBytes;

  public ResetCacheStore(string directory, int maxBytes) {
   this.maxBytes = maxBytes < 4096 ? 4096 : maxBytes;
   if (!String.IsNullOrWhiteSpace(directory)) {
    path = Path.Combine(directory, "reset-state.json");
    tempPath = path + ".tmp";
   }
  }

  public bool Enabled { get { return path != null; } }

  public CachedState Load() {
   if (path == null) return null;
   try {
    if (!File.Exists(path)) return null;
    FileInfo info = new FileInfo(path);
    if (info.Length <= 0 || info.Length > maxBytes) return null;
    string text = File.ReadAllText(path, Encoding.UTF8);
    JavaScriptSerializer serializer = new JavaScriptSerializer();
    serializer.MaxJsonLength = maxBytes;
    CachedState state = serializer.Deserialize<CachedState>(text);
    return ResetCacheCodec.Validate(state);
   } catch (Exception) {
    return null;
   }
  }

  public bool Save(CachedState state) {
   if (path == null || state == null) return false;
   try {
    string json = new JavaScriptSerializer { MaxJsonLength = maxBytes }.Serialize(state);
    byte[] data = Encoding.UTF8.GetBytes(json);
    if (data.Length > maxBytes) return false;
    string directory = Path.GetDirectoryName(path);
    if (!String.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
    File.WriteAllBytes(tempPath, data);
    if (File.Exists(path)) File.Replace(tempPath, path, null);
    else File.Move(tempPath, path);
    return true;
   } catch (Exception) {
    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (Exception) { }
    return false;
   }
  }
 }

 public sealed class ResetReminderService : IDisposable {
  // Records + confirmation marker (nextreset.net). Never a forecast source.
  public const string StatusUrl = ResetSources.StatusUrl;
  // The single forecast source: codex-resets.com site data (scheduled/watch/events/stats).
  public const string ResetsUrl = ResetSources.ResetsUrl;

  readonly ResetOptions options;
  readonly IResetFetcher fetcher;
  readonly ResetCacheStore store;
  readonly object sync = new object();
  readonly Dictionary<string, string> seen = new Dictionary<string, string>(StringComparer.Ordinal);
  readonly List<string> seenOrder = new List<string>();

  Timer timer;
  CancellationTokenSource activeRequest;
  ResetSnapshot snapshot;
  bool baselineDone;
  bool disposed;
  bool running;
  bool busy;
  DateTimeOffset? lastAttemptUtc;
  TimeSpan nextDueDelay;

  public ResetReminderService(ResetOptions options) : this(options, null) { }

  public ResetReminderService(ResetOptions options, IResetFetcher fetcher) {
   this.options = (options ?? new ResetOptions()).Clone().Validate();
   this.fetcher = fetcher ?? new HttpResetFetcher(this.options);
   this.store = new ResetCacheStore(this.options.CacheDirectory, this.options.MaxPayloadBytes);
   this.nextDueDelay = this.options.PollInterval;
   this.snapshot = new ResetSnapshot();
   this.snapshot.StaleAfter = this.options.StaleAfter;
   CachedState cached = store.Load();
   if (cached != null) {
    ResetSnapshot restored = ResetCacheCodec.FromCache(cached, this.options.StaleAfter);
    this.snapshot = restored;
    this.baselineDone = cached.BaselineDone;
    if (cached.Seen != null) {
     for (int i = 0; i < cached.Seen.Count; i++) {
      CachedSeen entry = cached.Seen[i];
      if (entry == null || String.IsNullOrEmpty(entry.Key)) continue;
      seen[entry.Key] = entry.Value;
      seenOrder.Add(entry.Key);
     }
    }
   }
  }

  public ResetSnapshot Snapshot { get { return Volatile.Read(ref snapshot); } }
  public ResetOptions Options { get { return options; } }
  public bool IsRunning { get { return running; } }
  public bool Busy { get { return busy; } }
  public TimeSpan NextDueDelay { get { return nextDueDelay; } }
  public DateTimeOffset? NextPollUtc { get { lock (sync) { return nextPollUtcField; } } }
  DateTimeOffset? nextPollUtcField;

  public event EventHandler<ResetAnnouncementEventArgs> NewAnnouncement;

  // Raised after every completed poll cycle (success or failure, baseline or not).
  // Raised on the polling thread; the UI must marshal to its dispatcher.
  public event EventHandler Changed;

  // Explicit start. The first successful poll after a start with no cached baseline is a
  // silent baseline: historical announcements never produce a notification.
  public void Start() {
   if (disposed) return;
   lock (sync) {
    if (running) return;
    running = true;
    if (timer == null) timer = new Timer(OnTimerTick, null, Timeout.Infinite, Timeout.Infinite);
    nextDueDelay = options.PollInterval;
    timer.Change(0, Timeout.Infinite);
    nextPollUtcField = options.Clock.UtcNow;
   }
  }

  public void Stop() {
   lock (sync) {
    running = false;
    nextPollUtcField = null;
    if (timer != null) timer.Change(Timeout.Infinite, Timeout.Infinite);
   }
  }

  void OnTimerTick(object state) {
   if (disposed) return;
   RunCycleAsync(true, true).ContinueWith(delegate { }, TaskContinuationOptions.ExecuteSynchronously);
  }

  // One explicit poll. Returns true when a notification was raised.
  public Task<bool> RefreshOnceAsync() { return RunCycleAsync(true, false); }

  // Cooldown-guarded manual refresh. Returns false and performs no network access when cooling down.
  public Task<bool> ForceRefreshAsync() {
   if (disposed) return Task.FromResult(false);
   DateTimeOffset now = options.Clock.UtcNow;
   lock (sync) {
    if (lastAttemptUtc.HasValue && now - lastAttemptUtc.Value < options.ForceRefreshCooldown) return Task.FromResult(false);
   }
   return RunCycleAsync(true, false);
  }

  async Task<bool> RunCycleAsync(bool ignoreCooldown, bool reschedule) {
   if (disposed) return false;
   if (Interlocked.CompareExchange(ref busyFlag, 1, 0) != 0) return false;
   busy = true;
   bool notified = false;
   CancellationTokenSource cts = new CancellationTokenSource((int)options.RequestBudget.TotalMilliseconds);
   try {
    lock (sync) { activeRequest = cts; }
    CancellationToken token = cts.Token;
    DateTimeOffset startedAt = options.Clock.UtcNow;

    ResetParseResult status = null;
    ResetListResult list = null;
    string primaryError = null;
    string secondaryError = null;

    try {
     string body = await fetcher.FetchAsync(StatusUrl, token).ConfigureAwait(false);
     status = ResetParser.ParseStatus(body, options.Clock.UtcNow);
     if (!status.Ok) primaryError = String.IsNullOrEmpty(status.Error) ? "记录来源解析失败。" : status.Error;
    } catch (OperationCanceledException) { primaryError = "记录来源请求超时或已取消。"; }
    catch (ResetFetchException ex) { primaryError = ex.Message; }
    catch (Exception ex) { primaryError = "记录来源请求失败：" + ex.Message; }

    if (!disposed) {
     try {
      string body = await fetcher.FetchAsync(ResetsUrl, token).ConfigureAwait(false);
      list = ResetParser.ParseResets(body, options.Clock.UtcNow);
      if (!list.Ok) secondaryError = String.IsNullOrEmpty(list.Error) ? "预告来源（codex-resets.com）解析失败。" : list.Error;
     } catch (OperationCanceledException) { secondaryError = "预告来源请求超时或已取消。"; }
     catch (ResetFetchException ex) { secondaryError = ex.Message; }
     catch (Exception ex) { secondaryError = "预告来源请求失败：" + ex.Message; }
    }
    ResetAnnouncementEventArgs pending = null;
    lock (sync) {
     if (disposed) return false;
     lastAttemptUtc = startedAt;
     bool anySuccess = (status != null && status.Ok) || (list != null && list.Ok);
     if (!anySuccess) {
      ResetSnapshot failure = snapshot.Clone();
      failure.LastCheckUtc = startedAt;
      failure.HasError = true;
      failure.LastError = primaryError ?? secondaryError ?? "公开来源暂不可用。";
      failure.LastErrorUtc = startedAt;
      failure.ConsecutiveFailures = failure.ConsecutiveFailures + 1;
      failure.StaleAfter = options.StaleAfter;
      failure.SecondaryError = secondaryError;
      snapshot = failure;
     } else {
      ResetSnapshot next = ResetSnapshotBuilder.Compose(status, list, snapshot, options, startedAt);
      next.SecondaryError = secondaryError;
      if (status != null && status.Ok) {
       next.HasError = false;
       next.LastError = null;
       next.LastErrorUtc = null;
       next.ConsecutiveFailures = 0;
       next.LastSuccessUtc = startedAt;
      } else {
       // Only the secondary source answered. That may enrich records, but it must not be
       // reported as a fresh primary check or clear a real primary failure.
       ResetSnapshot prior = snapshot;
       next.HasError = true;
       next.LastError = primaryError ?? "记录来源本次不可用。";
       next.LastErrorUtc = startedAt;
       next.ConsecutiveFailures = (prior != null ? prior.ConsecutiveFailures : 0) + 1;
       next.LastSuccessUtc = prior != null ? prior.LastSuccessUtc : null;
       if (prior != null) {
        next.SourceFreshKnown = prior.SourceFreshKnown;
        next.SourceFresh = prior.SourceFresh;
        next.UpstreamCheckedAtUtc = prior.UpstreamCheckedAtUtc;
        next.UpstreamGeneratedAtUtc = prior.UpstreamGeneratedAtUtc;
        next.XSourceDelayed = prior.XSourceDelayed;
        next.XSourceStatus = prior.XSourceStatus;
        next.XSourceCheckedAtUtc = prior.XSourceCheckedAtUtc;
       }
       next.Notes.Add("记录来源失败：整体新鲜度沿用上一次可信检查时间。");
      }
      next.LastCheckUtc = startedAt;
      bool baseline = !baselineDone;
      if (!baseline) pending = BuildNotification(next, startedAt);
      baselineDone = true;
      MarkSeen(next);
      snapshot = next;
      PersistLocked(startedAt);
     }
     ScheduleLocked(startedAt, reschedule && running);
    }
    if (pending != null) {
     notified = true;
     EventHandler<ResetAnnouncementEventArgs> handler = NewAnnouncement;
     if (handler != null) {
      try { handler(this, pending); } catch (Exception) { }
     }
    }
    return notified;
   } finally {
    lock (sync) { if (ReferenceEquals(activeRequest, cts)) activeRequest = null; }
    try { cts.Dispose(); } catch (Exception) { }
    busy = false;
    Interlocked.Exchange(ref busyFlag, 0);
    RaiseChanged();
   }
  }

  int busyFlag;

  void RaiseChanged() {
   EventHandler handler = Changed;
   if (handler == null) return;
   try { handler(this, EventArgs.Empty); } catch (Exception) { }
  }

  void ScheduleLocked(DateTimeOffset now, bool active) {
   int failures = snapshot != null ? snapshot.ConsecutiveFailures : 0;
   nextDueDelay = ResetScheduler.NextDelay(failures, options);
   if (nextDueDelay < TimeSpan.FromMinutes(1)) nextDueDelay = TimeSpan.FromMinutes(1);
   if (active && timer != null) {
    nextPollUtcField = now + nextDueDelay;
    timer.Change((long)nextDueDelay.TotalMilliseconds, Timeout.Infinite);
   } else {
    nextPollUtcField = null;
   }
  }

  void PersistLocked(DateTimeOffset now) {
   if (!store.Enabled || snapshot == null || !snapshot.HasData) return;
   List<CachedSeen> pairs = new List<CachedSeen>();
   for (int i = 0; i < seenOrder.Count; i++) {
    CachedSeen pair = new CachedSeen();
    pair.Key = seenOrder[i];
    pair.Value = seen[seenOrder[i]];
    pairs.Add(pair);
   }
   CachedState state = ResetCacheCodec.ToCache(snapshot, pairs, now);
   state.BaselineDone = baselineDone;
   store.Save(state);
  }

  ResetAnnouncementEventArgs BuildNotification(ResetSnapshot next, DateTimeOffset now) {
   string reason = null;
   ResetEntry focus = null;
   ResetPreview previewFocus = null;

   ResetEntry confirmed = next.LastConfirmedDirectReset;
   if (confirmed != null && IsCredible(confirmed) && confirmed.Confidence == ResetConfidence.Confirmed) {
    string key = "e:" + confirmed.Id;
    string signature = EntrySignature(confirmed);
    string previous;
    if (!seen.TryGetValue(key, out previous) || !String.Equals(previous, signature, StringComparison.Ordinal)) {
     reason = "delivery-confirmed";
     focus = confirmed;
    }
   }
   if (reason == null && next.Preview != null && next.Preview.Kind != ResetPreviewKind.Expired) {
    string key = "p:" + PreviewIdentity(next.Preview);
    string signature = PreviewSignature(next.Preview);
    string previous;
    bool known = seen.TryGetValue(key, out previous);
    if (!known || !String.Equals(previous, signature, StringComparison.Ordinal)) {
     if (next.Preview.Kind == ResetPreviewKind.Observation) reason = known ? "changed-watch" : "new-watch";
     else reason = known ? "changed-schedule" : "new-schedule";
     previewFocus = next.Preview;
    }
   }
   if (reason == null && next.LatestUpdate != null && IsCredible(next.LatestUpdate)
    && (next.LatestUpdate.Kind == ResetKind.Regular || next.LatestUpdate.Kind == ResetKind.Mixed)) {
    string key = "e:" + next.LatestUpdate.Id;
    string signature = EntrySignature(next.LatestUpdate);
    string previous;
    bool known = seen.TryGetValue(key, out previous);
    if (!known || !String.Equals(previous, signature, StringComparison.Ordinal)) {
     reason = known ? "changed-update" : "new-update";
     focus = next.LatestUpdate;
    }
   }
   if (reason == null) return null;

   ResetAnnouncementEventArgs args = new ResetAnnouncementEventArgs();
   args.Reason = reason;
   args.Snapshot = next.Clone();
   args.Entry = focus == null ? null : focus.Clone();
   args.Preview = previewFocus == null ? null : previewFocus.Clone();
   string prefix;
   switch (reason) {
    case "delivery-confirmed": prefix = "上游确认一次直接重置已完成"; break;
    case "new-schedule": prefix = "新的 Codex 重置预告"; break;
    case "changed-schedule": prefix = "Codex 重置预告有变化"; break;
    case "new-watch": prefix = "Codex 重置观察站出现新信号"; break;
    case "changed-watch": prefix = "Codex 重置观察站信号有变化"; break;
    case "changed-update": prefix = "Codex 重置公告有更新"; break;
    default: prefix = "新的 Codex 重置公告"; break;
   }
   args.Title = ResetFormat.Clip(prefix + " · " + next.GetTitle(now), 160);
   StringBuilder detail = new StringBuilder();
   detail.AppendLine(prefix + "（公告/预测时间，非账户实际重置时间）");
   if (previewFocus != null) {
    if (previewFocus.Kind == ResetPreviewKind.ExplicitTime) detail.AppendLine("预告时间：" + ResetFormat.Fmt(previewFocus.StartUtc));
    else if (previewFocus.Kind == ResetPreviewKind.DateOnly) detail.AppendLine("预告日期：" + ResetFormat.ShortDate(previewFocus.DateOnly) + "（仅日期，未给时间）");
    else if (previewFocus.Kind == ResetPreviewKind.Observation) {
     detail.AppendLine("观察信号：" + (String.IsNullOrEmpty(previewFocus.LevelLabel) ? "信号" : previewFocus.LevelLabel) + (previewFocus.ResetChance > 0 ? "，可能概率 " + previewFocus.ResetChance.ToString(CultureInfo.InvariantCulture) + "%" : ""));
     detail.AppendLine("预测窗口：" + (previewFocus.EndUtc.HasValue ? "截止 " + ResetFormat.Fmt(previewFocus.EndUtc) : "站点未给出时间") + (String.IsNullOrEmpty(previewFocus.ForecastWindow) ? "" : "（原文：“" + ResetFormat.Clip(previewFocus.ForecastWindow, 80) + "”）"));
     detail.AppendLine("说明：这是站点的预测信号，不是已排期的重置。");
    }
    else detail.AppendLine("预告：上游未给出具体时间。");
    detail.AppendLine("预告来源：" + ResetPreview.SourceHost);
    if (!String.IsNullOrEmpty(previewFocus.Text)) detail.AppendLine(ResetFormat.Clip(previewFocus.Text, 240));
   }
   if (focus != null) {
    detail.AppendLine("公告发布时间：" + ResetFormat.Fmt(focus.PublishedAtUtc));
    detail.AppendLine("分类：" + focus.Relation);
    if (!String.IsNullOrEmpty(focus.SourceUrl)) detail.AppendLine("来源：" + focus.SourceUrl);
   }
   detail.AppendLine(next.GetDetail(now));
   args.Detail = ResetFormat.Clip(detail.ToString(), 1600);
   return args;
  }

  static bool IsCredible(ResetEntry entry) {
   if (entry == null) return false;
   if (String.IsNullOrEmpty(entry.Id)) return false;
   if (!entry.HasPublishTime) return false;
   if (String.IsNullOrEmpty(entry.SourceUrl)) return false;
   if (entry.Provenance == ResetProvenance.Observed) return false;
   if (entry.Confidence < ResetConfidence.Reported) return false;
   return true;
  }

  static string EntrySignature(ResetEntry entry) {
   StringBuilder sb = new StringBuilder();
   sb.Append(((int)entry.Kind).ToString(CultureInfo.InvariantCulture)).Append('|');
   sb.Append(((int)entry.Scope).ToString(CultureInfo.InvariantCulture)).Append('|');
   sb.Append(((int)entry.Provenance).ToString(CultureInfo.InvariantCulture)).Append('|');
   sb.Append(((int)entry.Confidence).ToString(CultureInfo.InvariantCulture)).Append('|');
   sb.Append(ResetFormat.Ticks(entry.PublishedAtUtc));
   return sb.ToString();
  }

  static string PreviewIdentity(ResetPreview preview) {
   if (!String.IsNullOrEmpty(preview.Id)) return preview.Id;
   if (!String.IsNullOrEmpty(preview.SourceUrl)) return preview.SourceUrl;
   return "field:" + (preview.FieldName ?? "scheduled");
  }

  static string PreviewSignature(ResetPreview preview) {
   StringBuilder sb = new StringBuilder();
   sb.Append(((int)preview.Kind).ToString(CultureInfo.InvariantCulture)).Append('|');
   sb.Append(ResetFormat.Ticks(preview.StartUtc)).Append('|');
   sb.Append(ResetFormat.Ticks(preview.EndUtc)).Append('|');
   sb.Append(preview.DateOnly.HasValue ? preview.DateOnly.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "-");
   if (preview.Kind == ResetPreviewKind.Observation) {
    sb.Append('|').Append(preview.ResetChance.ToString(CultureInfo.InvariantCulture));
    sb.Append('|').Append(preview.WatchLevel ?? "-");
   }
   return sb.ToString();
  }

  void MarkSeen(ResetSnapshot next) {
   if (next.LastConfirmedDirectReset != null && !String.IsNullOrEmpty(next.LastConfirmedDirectReset.Id))
    AddSeen("e:" + next.LastConfirmedDirectReset.Id, EntrySignature(next.LastConfirmedDirectReset));
   if (next.LatestUpdate != null && !String.IsNullOrEmpty(next.LatestUpdate.Id))
    AddSeen("e:" + next.LatestUpdate.Id, EntrySignature(next.LatestUpdate));
   if (next.LatestBroadReset != null && !String.IsNullOrEmpty(next.LatestBroadReset.Id))
    AddSeen("e:" + next.LatestBroadReset.Id, EntrySignature(next.LatestBroadReset));
   if (next.LastBankedReset != null && !String.IsNullOrEmpty(next.LastBankedReset.Id))
    AddSeen("e:" + next.LastBankedReset.Id, EntrySignature(next.LastBankedReset));
   if (next.Preview != null) AddSeen("p:" + PreviewIdentity(next.Preview), PreviewSignature(next.Preview));
   for (int i = 0; i < next.RecentEntries.Count; i++) {
    ResetEntry entry = next.RecentEntries[i];
    if (entry == null || String.IsNullOrEmpty(entry.Id)) continue;
    AddSeen("e:" + entry.Id, EntrySignature(entry));
   }
  }

  void AddSeen(string key, string signature) {
   if (String.IsNullOrEmpty(key)) return;
   if (!seen.ContainsKey(key)) seenOrder.Add(key);
   seen[key] = signature;
   while (seenOrder.Count > ResetCacheCodec.MaxSeen) {
    string oldest = seenOrder[0];
    seenOrder.RemoveAt(0);
    seen.Remove(oldest);
   }
  }

  public void Dispose() {
   CancellationTokenSource cts = null;
   lock (sync) {
    if (disposed) return;
    disposed = true;
    running = false;
    if (timer != null) { timer.Change(Timeout.Infinite, Timeout.Infinite); timer.Dispose(); timer = null; }
    cts = activeRequest;
    activeRequest = null;
   }
   if (cts != null) {
    try { cts.Cancel(); } catch (Exception) { }
   }
  }
 }
}
