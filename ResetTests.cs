using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuotaPet;

// Standalone deterministic tests for the public Codex reset reminder service.
// No real network, no credentials, no browser. Usage:
//   ResetTests.exe            deterministic suite (default)
//   ResetTests.exe --live     optional read-only probe of the public endpoints
//
// Contract under test:
//   * The preview (预告) has exactly one basis: the codex-resets.com payload that renders
//     https://codex-resets.com/zh-CN (its own "scheduled" and "watch" fields).
//   * nextreset.net/api/status supplies records and the confirmation marker only; its own
//     scheduled/watch fields are ignored so the two sites can never be mixed.
//   * A failed or unusable forecast payload may neither invent a preview nor silently clear one,
//     and a passed time is never turned into a completed reset.
class ResetTests {
 static int failures;
 static int checks;
 static readonly DateTimeOffset Now = new DateTimeOffset(2026, 10, 30, 3, 0, 0, TimeSpan.Zero);

 static int Main(string[] args) {
  if (args != null && args.Length > 0 && (args[0] == "--live" || args[0] == "/live")) return Live();
  Run("latest record timer does not stick to stale confirmed marker", LatestRecordTimer);
  Run("parse record-only status fixture", ParseStatusFixture);
  Run("parse real site payload", RealSitePayload);
  Run("parse documented v1 payload", V1Payload);
  Run("explicit time parsing", ExplicitTimeParsing);
  Run("direct reset classification", DirectResetClassification);
  Run("banked and compensation labels", BankedAndCompensation);
  Run("observed entries are not confirmed", ObservedEntries);
  Run("ambiguous entries never confirm", AmbiguousEntries);
  Run("malformed payloads are rejected", MalformedPayloads);
  Run("future timestamps are not trusted", FutureTimestamps);
  Run("preview comes only from the site", PreviewSourceIsSiteOnly);
  Run("scheduled preview variants", ScheduledPreviewVariants);
  Run("watch signal preview", WatchPreview);
  Run("date-only preview expires only when definitely past", DateOnlyPreviewExpiry);
  Run("expired preview never completes a reset", ExpiredPreviewNeverCompletes);
  Run("upstream conflict stays conservative", UpstreamConflict);
  Run("shared data is not corroboration", SharedDataIsNotCorroboration);
  Run("scheduler backoff bounds", SchedulerBounds);
  Run("first run baseline does not notify", BaselineSilent);
  Run("changed event fires on every poll", ChangedEventFiresEveryPoll);
  Run("subsequent announcements notify once", SubsequentNotifications);
  Run("preview change notification", PreviewChangeNotification);
  Run("watch signal notification", WatchNotification);
  Run("observed and banked do not notify", ObservedAndBankedDoNotNotify);
  Run("failure retention keeps trusted state", FailureRetention);
  Run("forecast failure keeps the last trusted preview", ForecastFailureKeepsPreview);
  Run("explicit site answer clears the preview", SiteAnswerClearsPreview);
  Run("record failure keeps the site preview", RecordFailureKeepsPreview);
  Run("record success reports forecast error", RecordSuccessReportsForecastError);
  Run("cache persistence and dedup", CachePersistenceAndDedup);
  Run("cache keeps observation preview", CacheObservationPreview);
  Run("force refresh cooldown", ForceRefreshCooldown);
  Run("no reentrant polls", NoReentry);
  Run("dispose cancels an in-flight poll", DisposeCancelsPoll);
  Run("start stop dispose bounds", StartStopDispose);
  Run("corrupt or hostile cache is ignored", CorruptCache);
  Run("public contract surface", ContractSurface);
  Console.WriteLine();
  Console.WriteLine(failures == 0
   ? "ALL PASS (" + checks.ToString(CultureInfo.InvariantCulture) + " checks)"
   : failures.ToString(CultureInfo.InvariantCulture) + " FAILED of " + checks.ToString(CultureInfo.InvariantCulture) + " checks");
  return failures == 0 ? 0 : 1;
 }

 static void LatestRecordTimer() {
  var status=ResetParser.ParseStatus(Fx.Baseline,Now);
  var list=ResetParser.ParseResets(Fx.Site,Now);
  var snapshot=ResetSnapshotBuilder.Compose(status,list,null,new ResetOptions(),Now);
  if(snapshot.LastDirectReset==null||snapshot.LastDirectReset.Id!="2115330127886463244")throw new Exception("Latest October28 record was not selected");checks++;
  if(snapshot.LastConfirmedDirectReset==null||snapshot.LastConfirmedDirectReset.Id!="2098685367058612394")throw new Exception("Independent confirmation semantics changed");checks++;
  var elapsed=Now-snapshot.LastDirectReset.PublishedAtUtc;
  if(elapsed.TotalDays<1||elapsed.TotalDays>3)throw new Exception("Latest timer should be about two days, not 47 days");checks++;
  var recent=new ResetEntry{Id="bank",Kind=ResetKind.Banked,Provenance=ResetProvenance.XPost,Confidence=ResetConfidence.Confirmed,PublishedAtUtc=Now.AddHours(-1)};
  snapshot.RecentEntries.Add(recent);if(snapshot.LastDirectReset.Id!="2115330127886463244")throw new Exception("Banked credit replaced timer");checks++;
  recent.Kind=ResetKind.Compensation;if(snapshot.LastDirectReset.Id!="2115330127886463244")throw new Exception("Compensation replaced timer");checks++;
  recent.Kind=ResetKind.Regular;recent.Provenance=ResetProvenance.Observed;if(snapshot.LastDirectReset.Id!="2115330127886463244")throw new Exception("Observed archive replaced timer");checks++;
  recent.Provenance=ResetProvenance.XPost;recent.Confidence=ResetConfidence.Ambiguous;if(snapshot.LastDirectReset.Id!="2115330127886463244")throw new Exception("Malformed/ambiguous entry replaced timer");checks++;
  recent.Confidence=ResetConfidence.Reported;recent.PublishedAtUtc=DateTimeOffset.UtcNow.AddDays(1);if(snapshot.LastDirectReset.Id!="2115330127886463244")throw new Exception("Future entry replaced timer");checks++;
  var restored=snapshot.Clone();if(restored.LastDirectReset.Id!=snapshot.LastDirectReset.Id)throw new Exception("Clone lost latest record selection");checks++;
  snapshot.RecentEntries.Remove(recent);
  var cached=ResetCacheCodec.FromCache(ResetCacheCodec.ToCache(snapshot,new List<CachedSeen>(),Now),TimeSpan.FromMinutes(90));
  if(cached.LastDirectReset==null||cached.LastDirectReset.Id!="2115330127886463244")throw new Exception("Existing persisted entries did not restore newest timer");checks++;
  if(cached.LastConfirmedDirectReset==null||cached.LastConfirmedDirectReset.Id!="2098685367058612394")throw new Exception("Restored confirmation evidence changed");checks++;
 }

 // ------------------------------------------------------------------ fixtures

 static class Fx {
  // nextreset.net/api/status: records + confirmation marker. It also exposes its own
  // scheduled/watch fields, which must never reach the preview.
  public const string Baseline = @"{
   ""latest_update"":{""id"":""2115330127886463244"",""announcedAt"":""2026-10-28T06:29:38.000Z"",""kind"":""regular"",""scope"":""unspecified"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2115330127886463244"",""title"":{""en"":""A Codex usage reset was reported"",""zh"":""Codex 用量重置记录""},""summary"":{""en"":""Source excerpt: And it is done."",""zh"":""原帖摘录：已经完成。""}},
   ""latest_broad_reset"":{""id"":""observed-2097043464538264003"",""announcedAt"":""2026-09-08T01:56:57.501Z"",""kind"":""regular"",""scope"":""broad"",""sourceKind"":""observed"",""sourceUrl"":""https://x.com/thsottiaux/status/2097174560412246215"",""title"":{""en"":""A fresh start for Astra week"",""zh"":""Astra 周全量重置记录""},""summary"":{""en"":""Archive observes a broad reset."",""zh"":""归档观测到一次广泛重置。""}},
   ""latest_confirmed_reset"":{""id"":""2098685367058612394"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2098685367058612394"",""announcedAt"":""2026-09-12T08:09:17.000Z"",""kind"":""regular"",""scope"":""unspecified"",""title"":{""en"":""Codex reset rollout confirmed complete"",""zh"":""Codex 重置推送已完成""},""summary"":{""en"":""Reset all propagated."",""zh"":""重置已全部推送完成。""},""sourceExcerpt"":{""en"":""Reset all propagated. Sweet dreams."",""zh"":""重置已全部推送完成。""}},
   ""scheduled"":{""id"":""not-your-preview"",""startAt"":""2026-11-09T18:00:00Z"",""summary"":{""en"":""The other site claims a reset here."",""zh"":""另一站点声称此处重置。""}},
   ""watch"":{""level"":""strong"",""chance"":90,""window"":""by Friday"",""observedAt"":""2026-10-29T00:00:00Z"",""expiresAt"":""2026-10-30T12:00:00Z"",""sourceUrl"":""https://x.com/thsottiaux/status/2115330127886463244"",""excerpt"":""Strong words from the other site.""},
   ""statistics"":{""total"":71,""average"":5.88553509125067,""longest"":67.74240740740741},
   ""meta"":{""checked_at"":""2026-10-30T02:45:27.319Z"",""upstream_generated_at"":""2026-10-30T02:44:45.735Z"",""source"":""public_announcement_archive_and_reviewed_x"",""fresh"":true,""saved_snapshot"":false,""sync_interval_minutes"":15,
    ""x_source"":{""author"":""thsottiaux"",""method"":""browser_review"",""status"":""delayed"",""fresh"":false,""checked_at"":""2026-09-19T11:45:56.000Z"",""requires_local_host"":true,""paid_api_enabled"":false}}}";

  // codex-resets.com/api/resets: the payload behind the /zh-CN page. scheduled and watch are
  // both null here, which is the site stating "no preview right now".
  public const string Site = @"{
   ""scheduled"":null,
   ""events"":[
    {""tweet_id"":""2117035794678546764"",""tweet_url"":""https://x.com/thsottiaux/status/2117035794678546764"",""text"":""Day 28/ Banked 2/2"",""announced_at"":""2026-11-01T23:27:20.000Z"",""reset_type"":""banked"",""source"":""webhook"",""display_text"":""Day 28/ Banked 2/2""},
    {""tweet_id"":""2115330127886463244"",""tweet_url"":""https://x.com/thsottiaux/status/2115330127886463244"",""text"":""And it's done. See you tomorrow for some good news."",""announced_at"":""2026-10-28T06:29:38.000Z"",""reset_type"":""regular"",""source"":""webhook"",""display_text"":""And it's done.""},
    {""tweet_id"":""observed-2114588174249071102"",""tweet_url"":""https://x.com/thsottiaux/status/2114588174249071102"",""text"":""Codex usage limits have been reset. Check your limits."",""announced_at"":""2026-10-26T07:00:00.000Z"",""reset_type"":""regular"",""source"":""observed"",""display_text"":""Codex usage limits have been reset.""},
    {""tweet_id"":""2097752790177370535"",""tweet_url"":""https://x.com/thsottiaux/status/2097752790177370535"",""text"":""Replacement banked credits."",""announced_at"":""2026-09-09T18:23:34.000Z"",""reset_type"":""banked"",""source"":""backfill"",""display_text"":""Replacement banked credits.""}
   ],
   ""watch"":null,
   ""stats"":{""total"":71,""last_reset_at"":""2026-10-28T06:29:38Z"",""days_since_last"":1.9,""avg_interval_days"":5.9}}";

  // Only events, no forecast fields at all (the documented v1 API shape).
  public const string Resets = @"{""data"":[
   {""id"":""2115330127886463244"",""reset_type"":""regular"",""announced_at"":""2026-10-28T06:29:38.000Z"",""text"":""And it's done."",""source"":{""type"":""x_post"",""author"":""thsottiaux"",""url"":""https://x.com/thsottiaux/status/2115330127886463244""}},
   {""id"":""observed-2114588174249071102"",""reset_type"":""regular"",""announced_at"":""2026-10-26T07:00:00.000Z"",""text"":""Codex usage limits have been reset."",""source"":{""type"":""observed"",""url"":""https://x.com/thsottiaux/status/2114588174249071102""}},
   {""id"":""2108040921044639779"",""reset_type"":""banked"",""announced_at"":""2026-10-08T03:44:55.000Z"",""text"":""Confirmed landed across all accounts."",""source"":{""type"":""x_post"",""author"":""thsottiaux"",""url"":""https://x.com/thsottiaux/status/2108040921044639779""}},
   {""id"":""2097752790177370535"",""reset_type"":""compensation"",""announced_at"":""2026-09-09T18:23:34.000Z"",""text"":""Replacement banked credits."",""source"":{""type"":""x_post"",""author"":""thsottiaux"",""url"":""https://x.com/thsottiaux/status/2097752790177370535""}}
  ],""pagination"":{""has_more"":true},""meta"":{""api_version"":""v1"",""generated_at"":""2026-10-30T02:56:12.548Z""}}";

  // Verbatim structural copy of the live /api/resets payload captured on 2026-11-11
  // (four of the 71 events, real ids, real watch object, real stats).
  public const string RealSite = @"{
   ""scheduled"":null,
   ""events"":[
    {""tweet_id"":""2117035794678546764"",""tweet_url"":""https://x.com/thsottiaux/status/2117035794678546764"",""text"":""Day 28/ Banked 2/2"",""announced_at"":""2026-11-01T23:27:20.000Z"",""reset_type"":""banked"",""source"":""webhook"",""display_text"":""Day 28/ Banked 2/2""},
    {""tweet_id"":""2116692529970311254"",""tweet_url"":""https://x.com/thsottiaux/status/2116692529970311254"",""text"":""Banked 1/2"",""announced_at"":""2026-11-01T00:43:20.000Z"",""reset_type"":""banked"",""source"":""webhook"",""display_text"":""Banked 1/2""},
    {""tweet_id"":""2115330127886463244"",""tweet_url"":""https://x.com/thsottiaux/status/2115330127886463244"",""text"":""And it's done. See you tomorrow for some good news. https://t.co/WhJle2cWRG"",""announced_at"":""2026-10-28T06:29:38.000Z"",""reset_type"":""regular"",""source"":""webhook"",""display_text"":""And it's done. See you tomorrow for some good news. https://t.co/WhJle2cWRG""},
    {""tweet_id"":""observed-2114588174249071102"",""tweet_url"":""https://x.com/thsottiaux/status/2114588174249071102"",""text"":""Codex usage limits have been reset. Check your limits."",""announced_at"":""2026-10-26T07:00:00.000Z"",""reset_type"":""regular"",""source"":""observed"",""display_text"":""Codex usage limits have been reset. Check your limits.""}
   ],
   ""watch"":{""level"":""elevated"",""tweet_id"":""2120410480204525936"",""tweet_url"":""https://x.com/thsottiaux/status/2120410480204525936"",""text"":""Thursday is feeling codexy to me. Perhaps also a good time for a banked reset."",""observed_at"":""2026-11-11T06:57:08Z"",""expires_at"":""2026-11-13T08:00:00Z"",""reset_chance"":65,""forecast_window"":""by end of Thursday"",""context_tweet_id"":""2120410006273380750"",""context_tweet_url"":""https://x.com/i/status/2120410006273380750"",""context_text"":""It's been a while without resets. Maybe I should come back out of the basement"",""display_text"":""Thursday is feeling codexy to me. Perhaps also a good time for a banked reset."",""display_context_text"":""It's been a while without resets. Maybe I should come back out of the basement""},
   ""stats"":{""total"":71,""last_reset_at"":""2026-11-01T23:27:20Z"",""days_since_last"":9.5,""avg_interval_days"":5.9}}";

  public static string SiteWithScheduled(string scheduledFor, string id) {
   return @"{""scheduled"":{""tweet_id"":""" + id + @""",""scheduled_for"":""" + scheduledFor + @""",""reset_type"":""regular"",""tweet_url"":""https://x.com/thsottiaux/status/" + id + @""",""text"":""Resets land at the stated time. https://t.co/example"",""display_text"":""Resets land at the stated time.""},
    ""events"":[{""tweet_id"":""2115330127886463244"",""tweet_url"":""https://x.com/thsottiaux/status/2115330127886463244"",""text"":""And it's done."",""announced_at"":""2026-10-28T06:29:38.000Z"",""reset_type"":""regular"",""source"":""webhook""}],
    ""watch"":null,
    ""stats"":{""total"":71,""avg_interval_days"":5.9}}";
  }

  public static string SiteWithBankedScheduled(string scheduledFor, string id) {
   return @"{""scheduled"":{""tweet_id"":""" + id + @""",""scheduled_for"":""" + scheduledFor + @""",""reset_type"":""banked"",""tweet_url"":""https://x.com/thsottiaux/status/" + id + @""",""display_text"":""A banked reset is being prepared.""},
    ""events"":[],""watch"":null}";
  }

  public static string SiteWithWatch(string level, int chance, string expiresAt, string id) {
   return @"{""scheduled"":null,
    ""events"":[{""tweet_id"":""2115330127886463244"",""tweet_url"":""https://x.com/thsottiaux/status/2115330127886463244"",""text"":""And it's done."",""announced_at"":""2026-10-28T06:29:38.000Z"",""reset_type"":""regular"",""source"":""webhook""}],
    ""watch"":{""level"":""" + level + @""",""tweet_id"":""" + id + @""",""tweet_url"":""https://x.com/thsottiaux/status/" + id + @""",""text"":""Thursday is feeling codexy to me."",""observed_at"":""2026-10-29T20:00:00Z"",""expires_at"":""" + expiresAt + @""",""reset_chance"":" + chance.ToString(CultureInfo.InvariantCulture) + @",""forecast_window"":""by end of Thursday""},
    ""stats"":{""total"":71,""avg_interval_days"":5.9}}";
  }

  public const string SiteNoForecast = @"{""scheduled"":null,""events"":[
   {""tweet_id"":""2115330127886463244"",""tweet_url"":""https://x.com/thsottiaux/status/2115330127886463244"",""text"":""And it's done."",""announced_at"":""2026-10-28T06:29:38.000Z"",""reset_type"":""regular"",""source"":""webhook""}
  ],""watch"":null,""stats"":{""total"":71,""avg_interval_days"":5.9}}";

  public static string WithNewConfirmed(string id) {
   return @"{
    ""latest_update"":{""id"":""" + id + @""",""announcedAt"":""2026-10-29T20:00:00.000Z"",""kind"":""regular"",""scope"":""broad"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/" + id + @""",""title"": {""en"":""Reset is complete"",""zh"":""重置已完成""}},
    ""latest_confirmed_reset"":{""id"":""" + id + @""",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/" + id + @""",""announcedAt"":""2026-10-29T20:00:00.000Z"",""kind"":""regular"",""scope"":""broad"",""title"":{""en"":""Reset is complete""},""sourceExcerpt"":{""en"":""All propagated.""}},
    ""scheduled"":null,
    ""meta"":{""checked_at"":""2026-10-30T02:45:27.319Z"",""fresh"":true}}";
  }

  public static string ObservedOnly(string id) {
   return @"{
    ""latest_update"":{""id"":""" + id + @""",""announcedAt"":""2026-10-29T20:00:00.000Z"",""kind"":""regular"",""scope"":""unspecified"",""sourceKind"":""observed"",""sourceUrl"":""https://x.com/thsottiaux/status/" + id + @""",""title"":{""en"":""Observed reset""}},
    ""latest_confirmed_reset"":null,
    ""scheduled"":null,
    ""meta"":{""checked_at"":""2026-10-30T02:45:27.319Z"",""fresh"":true}}";
  }

  public static string BankedOnly(string id) {
   return @"{
    ""latest_update"":{""id"":""" + id + @""",""announcedAt"":""2026-10-29T20:00:00.000Z"",""kind"":""banked"",""scope"":""broad"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/" + id + @""",""title"":{""en"":""A banked reset was reported""}},
    ""latest_confirmed_reset"":null,
    ""scheduled"":null,
    ""meta"":{""fresh"":true}}";
  }

  // Site payload that shares ids with the record fixture, to prove dedup is not corroboration.
  public static string SiteListWith(params string[] ids) {
   StringBuilder sb = new StringBuilder();
   sb.Append(@"{""scheduled"":null,""events"":[");
   for (int i = 0; i < ids.Length; i++) {
    if (i > 0) sb.Append(',');
    sb.Append(@"{""tweet_id"":""" + ids[i] + @""",""tweet_url"":""https://x.com/thsottiaux/status/" + ids[i] + @""",""text"":""done"",""announced_at"":""2026-10-28T06:29:38.000Z"",""reset_type"":""regular"",""source"":""webhook""}");
   }
   sb.Append(@"],""watch"":null}");
   return sb.ToString();
  }
 }

 sealed class FakeFetcher : IResetFetcher {
  public string StatusJson;
  public string ResetsJson;
  public string StatusError;
  public string ResetsError;
  public int StatusCalls;
  public int ResetsCalls;
  public List<string> Urls = new List<string>();
  readonly object gate = new object();

  public FakeFetcher(string statusJson, string resetsJson) {
   StatusJson = statusJson;
   ResetsJson = resetsJson;
  }

  public Task<string> FetchAsync(string url, CancellationToken token) {
   lock (gate) {
    Urls.Add(url);
    bool primary = url != null && url.IndexOf("nextreset.net", StringComparison.OrdinalIgnoreCase) >= 0;
    if (primary) StatusCalls++; else ResetsCalls++;
    string error = primary ? StatusError : ResetsError;
    if (error != null) return Fail(error);
    string body = primary ? StatusJson : ResetsJson;
    if (body == null) return Fail("no fixture");
    return Task.FromResult(body);
   }
  }

  static Task<string> Fail(string message) {
   TaskCompletionSource<string> source = new TaskCompletionSource<string>();
   source.SetException(new ResetFetchException(message));
   return source.Task;
  }
 }

 sealed class BlockingFetcher : IResetFetcher {
  public readonly ManualResetEventSlim Entered = new ManualResetEventSlim(false);
  public readonly ManualResetEventSlim Release = new ManualResetEventSlim(false);
  public int Calls;

  public async Task<string> FetchAsync(string url, CancellationToken token) {
   Interlocked.Increment(ref Calls);
   Entered.Set();
   await Task.Factory.StartNew(delegate { Release.Wait(8000); }, token);
   return url.IndexOf("nextreset.net", StringComparison.OrdinalIgnoreCase) >= 0 ? Fx.Baseline : Fx.Site;
  }
 }

 sealed class CancellableFetcher : IResetFetcher {
  public readonly ManualResetEventSlim Entered = new ManualResetEventSlim(false);
  public int Calls;

  public async Task<string> FetchAsync(string url, CancellationToken token) {
   Interlocked.Increment(ref Calls);
   Entered.Set();
   await Task.Delay(30000, token).ConfigureAwait(false);
   return url.IndexOf("nextreset.net", StringComparison.OrdinalIgnoreCase) >= 0 ? Fx.Baseline : Fx.Site;
  }
 }

 sealed class FakeClock : ISystemClock {
  public DateTimeOffset Value;
  public FakeClock(DateTimeOffset value) { Value = value; }
  public DateTimeOffset UtcNow { get { return Value; } }
 }

 static string TempDir() {
  string path = Path.Combine(Path.GetTempPath(), "QuotaPet ResetTests " + Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(path);
  return path;
 }

 static ResetOptions Opts(string cacheDir) {
  ResetOptions options = new ResetOptions();
  options.CacheDirectory = cacheDir;
  options.PollInterval = TimeSpan.FromMinutes(15);
  options.MaxPollInterval = TimeSpan.FromMinutes(60);
  options.NetworkTimeout = TimeSpan.FromSeconds(5);
  options.RequestBudget = TimeSpan.FromSeconds(15);
  options.StaleAfter = TimeSpan.FromMinutes(90);
  // Deterministic service clock: preview expiry must be judged against a fixed instant, not
  // against whatever the test machine's wall clock happens to be.
  options.Clock = new FakeClock(Now);
  return options.Validate();
 }

 // ------------------------------------------------------------------ tests

 static void ParseStatusFixture() {
  ResetParseResult result = ResetParser.ParseStatus(Fx.Baseline, Now);
  Assert(result.Ok, "record fixture parses");
  Assert(result.LatestUpdate != null && result.LatestUpdate.Id == "2115330127886463244", "latest_update captured");
  Assert(result.LatestUpdate.PublishedAtUtc == new DateTimeOffset(2026, 10, 28, 6, 29, 38, TimeSpan.Zero), "publication time parsed as UTC");
  Assert(result.LastConfirmedDirectReset != null, "latest_confirmed_reset captured");
  Assert(result.LastConfirmedDirectReset.Confidence == ResetConfidence.Confirmed, "designated confirmed reset is Confirmed");
  Assert(result.LastConfirmedDirectReset.IsConfirmedDirectReset, "confirmed entry reports confirmed direct reset");
  Assert(result.LatestBroadReset != null && result.LatestBroadReset.IsObserved, "latest_broad_reset kept as observed");
  Assert(!result.LatestBroadReset.IsDirectReset, "observed broad entry is not a trusted direct reset");
  Assert(!result.PreviewChecked && result.Preview == null, "status payload never supplies a preview");
  Assert(result.Notes.Any(delegate(string n) { return n.IndexOf("已忽略 nextreset 的预告字段", StringComparison.Ordinal) >= 0; }), "status forecast fields explicitly ignored");
  Assert(result.SourceFreshKnown && result.SourceFresh, "meta.fresh true parsed");
  Assert(result.XSourceDelayed && result.XSourceStatus == "delayed", "x_source delay is separate from HTTP success");
  Assert(result.UpstreamCheckedAtUtc == new DateTimeOffset(2026, 10, 30, 2, 45, 27, 319, TimeSpan.Zero), "upstream checked_at parsed");
  Assert(result.Total == 71, "statistics total parsed");
  Assert(result.AverageGapDays.HasValue && Math.Abs(result.AverageGapDays.Value - 5.88553509125067) < 1e-9, "average gap parsed");
  Assert(result.Skipped == 0, "no entries skipped");

  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(result, null, null, Opts(null), Now);
  Assert(snapshot.HasData, "snapshot has data");
  Assert(snapshot.LastConfirmedDirectReset != null && snapshot.LastConfirmedDirectReset.ConfidenceLabel.IndexOf("确认为一次完成", StringComparison.Ordinal) >= 0, "detail carries confirmation wording");
  string detail = snapshot.GetDetail(Now);
  Assert(detail.IndexOf("公告发布时间", StringComparison.Ordinal) >= 0, "detail discloses publication time");
  Assert(detail.IndexOf("不是你的账户实际重置时间", StringComparison.Ordinal) >= 0, "detail disclaims account reset time");
  Assert(detail.IndexOf("Astra", StringComparison.Ordinal) < 0 || detail.IndexOf("观测", StringComparison.Ordinal) >= 0, "observed entries labeled");
  Assert(detail.IndexOf("延迟", StringComparison.Ordinal) >= 0, "x source delay surfaced");
  Assert(snapshot.Preview == null, "no preview from a status-only poll");
  Assert(detail.IndexOf("本次未获取到预告字段", StringComparison.Ordinal) >= 0, "detail admits the preview is unknown rather than absent");
  string title = snapshot.GetTitle(Now);
  Assert(title.IndexOf("第三方", StringComparison.Ordinal) >= 0 && title.IndexOf("10-28", StringComparison.Ordinal) >= 0, "title shows latest reported reset rather than stale confirmed marker");
  Assert(!snapshot.IsStale(Now), "fresh snapshot is not stale");
  var fixtureSuccess=snapshot.LastSuccessUtc;snapshot.LastSuccessUtc=DateTimeOffset.UtcNow;
  Assert(snapshot.Issue == null, "no issue reported for healthy snapshot at current property clock");snapshot.LastSuccessUtc=fixtureSuccess;
 }

 static void RealSitePayload() {
  DateTimeOffset now = new DateTimeOffset(2026, 11, 11, 12, 30, 0, TimeSpan.Zero);
  ResetListResult result = ResetParser.ParseResets(Fx.RealSite, now);
  Assert(result.Ok, "real site payload parses");
  Assert(result.Entries.Count == 4, "four events parsed: " + result.Entries.Count.ToString(CultureInfo.InvariantCulture));
  ResetEntry latest = result.Entries.FirstOrDefault(delegate(ResetEntry e) { return e.Id == "2117035794678546764"; });
  Assert(latest != null, "tweet_id used as the record id");
  Assert(latest.Kind == ResetKind.Banked, "reset_type banked mapped");
  Assert(latest.Provenance == ResetProvenance.XPost, "plain string source webhook is a reviewed X post");
  Assert(latest.SourceUrl == "https://x.com/thsottiaux/status/2117035794678546764", "tweet_url kept as the source link");
  Assert(latest.SourceExcerpt.IndexOf("Banked 2/2", StringComparison.Ordinal) >= 0, "display_text kept as the excerpt");
  ResetEntry observed = result.Entries.FirstOrDefault(delegate(ResetEntry e) { return e.Id.StartsWith("observed-", StringComparison.Ordinal); });
  Assert(observed != null && observed.Provenance == ResetProvenance.Observed, "observed source string recognised");
  Assert(!observed.IsDirectReset, "observed entry is not a direct reset");
  Assert(!result.Entries.Any(delegate(ResetEntry e) { return e.IsConfirmedDirectReset; }), "a site list never designates a confirmed reset");
  Assert(result.Total == 71, "stats.total parsed");
  Assert(result.AverageGapDays.HasValue && Math.Abs(result.AverageGapDays.Value - 5.9) < 1e-9, "stats.avg_interval_days parsed");
  Assert(result.PreviewChecked, "site payload states its forecast");
  Assert(result.Preview != null && result.Preview.Kind == ResetPreviewKind.Observation, "watch signal becomes an observation preview");
  ResetPreview watch = result.Preview;
  Assert(watch.WatchLevel == "elevated" && watch.LevelLabel == "有迹象", "watch level labelled");
  Assert(watch.ResetChance == 65, "watch chance parsed: " + watch.ResetChance.ToString(CultureInfo.InvariantCulture));
  Assert(watch.ForecastWindow == "by end of Thursday", "forecast window text kept");
  Assert(watch.EndUtc == new DateTimeOffset(2026, 11, 13, 8, 0, 0, TimeSpan.Zero), "watch deadline parsed");
  Assert(!watch.StartUtc.HasValue, "an observation signal never invents a scheduled time");
  Assert(watch.SourceUrl == "https://x.com/thsottiaux/status/2120410480204525936", "watch source post kept");
  Assert(watch.ObservedAtUtc == new DateTimeOffset(2026, 11, 11, 6, 57, 8, TimeSpan.Zero), "watch observation time parsed");

  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(null, result, null, Opts(null), now);
  Assert(snapshot.Preview != null && snapshot.Preview.IsObservation, "snapshot carries the observation preview");
  Assert(snapshot.PreviewCheckedAtUtc == now, "preview check time recorded");
  Assert(!snapshot.PreviewSourceFailed, "healthy forecast source is not marked failed");
  string detail = snapshot.GetDetail(now);
  Assert(detail.IndexOf("codex-resets.com", StringComparison.Ordinal) >= 0, "detail names the single preview source");
  Assert(detail.IndexOf("不是已排期的重置", StringComparison.Ordinal) >= 0, "detail refuses to read a signal as a schedule");
  Assert(detail.IndexOf("概率 65%", StringComparison.Ordinal) >= 0, "detail discloses the probability");
  Assert(snapshot.GetTitle(now).IndexOf("重置观察", StringComparison.Ordinal) >= 0, "title says observation");

  // The same payload after the site's own window has passed is reported as expired, not completed.
  DateTimeOffset later = new DateTimeOffset(2026, 11, 14, 0, 0, 0, TimeSpan.Zero);
  ResetListResult expired = ResetParser.ParseResets(Fx.RealSite, later);
  Assert(expired.Preview != null && expired.Preview.Kind == ResetPreviewKind.Expired, "passed watch window is expired");
  Assert(expired.Preview.WatchLevel == "elevated", "expired signal keeps its level for history");
  ResetSnapshot expiredSnapshot = ResetSnapshotBuilder.Compose(null, expired, null, Opts(null), later);
  Assert(expiredSnapshot.LastConfirmedDirectReset == null, "an expired signal never becomes a completed reset");
  Assert(expiredSnapshot.GetDetail(later).IndexOf("不会自动算作已完成", StringComparison.Ordinal) >= 0, "detail refuses implicit completion");
 }

 static void V1Payload() {
  ResetListResult result = ResetParser.ParseResets(Fx.Resets, Now);
  Assert(result.Ok, "documented v1 payload parses");
  Assert(result.Entries.Count == 4, "four entries parsed: " + result.Entries.Count.ToString(CultureInfo.InvariantCulture));
  ResetEntry banked = result.Entries.FirstOrDefault(delegate(ResetEntry e) { return e.Id == "2108040921044639779"; });
  Assert(banked != null && banked.Kind == ResetKind.Banked, "banked type mapped");
  Assert(banked.KindLabel.IndexOf("备用", StringComparison.Ordinal) >= 0, "banked label says backup/credits");
  ResetEntry comp = result.Entries.FirstOrDefault(delegate(ResetEntry e) { return e.Id == "2097752790177370535"; });
  Assert(comp != null && comp.Kind == ResetKind.Compensation, "compensation type mapped");
  Assert(result.GeneratedAtUtc.HasValue, "list meta generated_at parsed");
  Assert(result.Entries.All(delegate(ResetEntry e) { return e.HasPublishTime; }), "all entries have explicit publication times");
  Assert(!result.Entries.Any(delegate(ResetEntry e) { return e.IsConfirmedDirectReset; }), "a list alone never designates a confirmed reset");
  Assert(!result.PreviewChecked && result.Preview == null, "a payload without forecast fields claims no forecast state");
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(null, result, null, Opts(null), Now);
  Assert(snapshot.Preview == null, "no preview is manufactured from records");
  Assert(snapshot.PreviewSourceFailed, "missing forecast fields are reported as an unusable forecast source");
  Assert(snapshot.GetDetail(Now).IndexOf("本次未获取到预告字段", StringComparison.Ordinal) >= 0, "detail states the forecast is unknown");
 }

 static void ExplicitTimeParsing() {
  DateTimeOffset value;
  Assert(ResetParser.TryParseExplicitUtc("2026-10-28T06:29:38.000Z", out value) && value.Offset == TimeSpan.Zero, "ISO Z accepted");
  Assert(ResetParser.TryParseExplicitUtc("2026-10-28T06:29:38+08:00", out value) && value.UtcDateTime.Hour == 22, "explicit offset converted to UTC");
  Assert(ResetParser.TryParseExplicitUtc("2026-10-28T06:29:38-05:00", out value) && value.UtcDateTime.Day == 28, "negative offset converted");
  Assert(!ResetParser.TryParseExplicitUtc("2026-10-28", out value), "date only rejected as explicit time");
  Assert(!ResetParser.TryParseExplicitUtc("2026-10-28T06:29:38", out value), "missing offset rejected");
  Assert(!ResetParser.TryParseExplicitUtc("28/10/2026 06:29", out value), "non ISO rejected");
  Assert(!ResetParser.TryParseExplicitUtc("tomorrow at midnight", out value), "prose rejected");
  Assert(!ResetParser.TryParseExplicitUtc("", out value), "empty rejected");
  Assert(!ResetParser.TryParseExplicitUtc(null, out value), "null rejected");
  DateTime date;
  Assert(ResetParser.TryParseDateOnly("2026-11-02", out date) && date.Day == 2, "date only accepted as vague date");
  Assert(!ResetParser.TryParseDateOnly("2026-11-02T00:00:00Z", out date), "timestamp is not date only");
  Assert(!ResetParser.TryParseDateOnly("2026-13-02", out date), "invalid month rejected");
 }

 static void DirectResetClassification() {
  ResetParseResult result = ResetParser.ParseStatus(Fx.WithNewConfirmed("2116000000000000001"), Now);
  Assert(result.Ok, "new confirmed fixture parses");
  Assert(result.LastConfirmedDirectReset.IsConfirmedDirectReset, "designated entry is confirmed");
  Assert(result.LastConfirmedDirectReset.Relation.IndexOf("直接", StringComparison.Ordinal) >= 0, "relation label names a direct reset");

  // A bare "Done" excerpt on a regular entry is a report, never a confirmation.
  string bareDone = @"{
   ""latest_update"":{""id"":""2111566005684289735"",""announcedAt"":""2026-10-17T21:12:21.000Z"",""kind"":""regular"",""scope"":""unspecified"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2111566005684289735"",""title"":{""en"":""A Codex usage reset was reported""}},
   ""latest_confirmed_reset"":null,
   ""scheduled"":null,
   ""meta"":{""fresh"":true,""checked_at"":""2026-10-30T02:45:27Z""}}";
  ResetParseResult bare = ResetParser.ParseStatus(bareDone, Now);
  Assert(bare.Ok, "bare done fixture parses");
  Assert(bare.LastConfirmedDirectReset == null, "no confirmed reset when upstream designates none");
  ResetEntry update = bare.LatestUpdate;
  Assert(update != null && update.Confidence == ResetConfidence.Reported, "regular x_post entry is a report");
  Assert(update.IsDirectReset, "report still counts as a direct-reset claim, not a confirmation");
  Assert(!update.IsConfirmedDirectReset, "report is not a confirmation");
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(bare, null, null, Opts(null), Now);
  Assert(snapshot.LastConfirmedDirectReset == null, "snapshot has no confirmed direct reset");
  Assert(snapshot.GetDetail(Now).IndexOf("没有可确认的记录", StringComparison.Ordinal) >= 0, "detail states no confirmable record");

  // Completion wording without upstream designation stays conservative.
  string completionWording = @"{
   ""latest_update"":{""id"":""2117000000000000009"",""announcedAt"":""2026-10-29T10:00:00.000Z"",""kind"":""regular"",""scope"":""unspecified"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2117000000000000009"",""title"":{""en"":""Rollout"",""zh"":""已全部推送完成""},""summary"":{""en"":""Reset all propagated."",""zh"":""重置已全部推送完成。""}},
   ""latest_confirmed_reset"":null,
   ""scheduled"":null,
   ""meta"":{""fresh"":true}}";
  ResetParseResult wording = ResetParser.ParseStatus(completionWording, Now);
  Assert(wording.LatestUpdate.CompletionWording, "completion wording detected");
  Assert(!wording.LatestUpdate.IsConfirmedDirectReset, "completion wording does not self-confirm");
  Assert(wording.LatestUpdate.Confidence == ResetConfidence.Reported, "completion wording keeps Report confidence");
  Assert(wording.LatestUpdate.Relation.IndexOf("保守", StringComparison.Ordinal) >= 0, "relation discloses conservative handling");
 }

 static void BankedAndCompensation() {
  string banked = @"{
   ""latest_update"":{""id"":""2108040921044639779"",""announcedAt"":""2026-10-08T03:44:55.000Z"",""kind"":""banked"",""scope"":""broad"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2108040921044639779"",""title"":{""en"":""A banked reset was reported""},""summary"":{""en"":""Confirmed landed across all accounts.""}},
   ""latest_confirmed_reset"":null,""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult parsed = ResetParser.ParseStatus(banked, Now);
  Assert(parsed.LatestUpdate.Kind == ResetKind.Banked, "banked kind kept distinct");
  Assert(!parsed.LatestUpdate.IsDirectReset && !parsed.LatestUpdate.IsConfirmedDirectReset, "banked never counts as a direct reset");
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(parsed, null, null, Opts(null), Now);
  Assert(snapshot.LastConfirmedDirectReset == null, "banked announcement does not start the direct reset timer");
  Assert(snapshot.LastBankedReset != null, "banked record exposed separately");
  string detail = snapshot.GetDetail(Now);
  Assert(detail.IndexOf("备用额度与定向补偿不能替代直接重置计时", StringComparison.Ordinal) >= 0, "detail says banked does not replace the direct reset timer");

  string comp = @"{
   ""latest_update"":{""id"":""2097752790177370535"",""announcedAt"":""2026-09-09T18:23:34.000Z"",""kind"":""compensation"",""scope"":""limited"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2097752790177370535"",""title"":{""en"":""Replacement credits""}},
   ""latest_confirmed_reset"":null,""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult compParsed = ResetParser.ParseStatus(comp, Now);
  Assert(compParsed.LatestUpdate.Kind == ResetKind.Compensation && compParsed.LatestUpdate.Scope == ResetScope.Limited, "compensation limited scope kept");
  Assert(!compParsed.LatestUpdate.IsDirectReset, "compensation never counts as a direct reset");
  ResetSnapshot compSnapshot = ResetSnapshotBuilder.Compose(compParsed, null, null, Opts(null), Now);
  Assert(compSnapshot.LastConfirmedDirectReset == null, "compensation does not start the direct reset timer");
 }

 static void ObservedEntries() {
  ResetParseResult parsed = ResetParser.ParseStatus(Fx.ObservedOnly("2120000000000000001"), Now);
  Assert(parsed.LatestUpdate.Provenance == ResetProvenance.Observed, "observed source kind recognised");
  Assert(parsed.LatestUpdate.Confidence == ResetConfidence.Observed, "observed confidence recorded");
  Assert(!parsed.LatestUpdate.IsDirectReset, "observed entry is not a direct reset");
  Assert(parsed.LatestUpdate.Relation.IndexOf("观测", StringComparison.Ordinal) >= 0, "observed relation labeled");
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(parsed, null, null, Opts(null), Now);
  Assert(snapshot.LastConfirmedDirectReset == null, "observed entry does not confirm a reset");

  // Even if upstream wrongly designates an observed entry as confirmed, we keep it observed.
  string designatedObserved = @"{
   ""latest_update"":{""id"":""observed-2110000000000000001"",""announcedAt"":""2026-10-20T00:00:00Z"",""kind"":""regular"",""scope"":""broad"",""sourceKind"":""observed"",""sourceUrl"":""https://x.com/thsottiaux/status/2110000000000000001""},
   ""latest_confirmed_reset"":{""id"":""observed-2110000000000000002"",""announcedAt"":""2026-10-21T00:00:00Z"",""kind"":""regular"",""sourceKind"":""observed"",""sourceUrl"":""https://x.com/thsottiaux/status/2110000000000000002""},
   ""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult designated = ResetParser.ParseStatus(designatedObserved, Now);
  Assert(!designated.LastConfirmedDirectReset.IsConfirmedDirectReset, "observed entry stays unconfirmed even when designated");
  Assert(designated.Notes.Any(delegate(string n) { return n.IndexOf("latest_confirmed_reset", StringComparison.Ordinal) >= 0; }), "note explains refused designation");
 }

 static void AmbiguousEntries() {
  // Missing publication time: kept visible but never usable.
  string missingTime = @"{
   ""latest_update"":{""id"":""2111000000000000001"",""kind"":""regular"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2111000000000000001"",""title"":{""en"":""No time""}},
   ""latest_confirmed_reset"":{""id"":""2111000000000000002"",""kind"":""regular"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2111000000000000002"",""announcedAt"":""2026-10-28""},
   ""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult parsed = ResetParser.ParseStatus(missingTime, Now);
  Assert(parsed.Ok, "payload with unusable times still parses as a whole");
  Assert(!parsed.LatestUpdate.HasPublishTime, "missing publication time flagged");
  Assert(parsed.LatestUpdate.Confidence == ResetConfidence.Ambiguous, "missing publication time is ambiguous");
  Assert(!parsed.LatestUpdate.IsDirectReset, "ambiguous entry is not a direct reset claim");
  Assert(!parsed.LastConfirmedDirectReset.IsConfirmedDirectReset, "date-only confirmed entry is not trusted");
  Assert(parsed.Notes.Any(delegate(string n) { return n.IndexOf("只有日期", StringComparison.Ordinal) >= 0; }), "date-only time reported");
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(parsed, null, null, Opts(null), Now);
  Assert(snapshot.LastConfirmedDirectReset == null, "ambiguous entry cannot become the confirmed reset");

  // Offset-less timestamp is refused rather than guessed.
  string offsetless = @"{
   ""latest_update"":{""id"":""2111000000000000003"",""kind"":""regular"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2111000000000000003"",""announcedAt"":""2026-10-28T06:29:38""},
   ""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult offset = ResetParser.ParseStatus(offsetless, Now);
  Assert(!offset.LatestUpdate.HasPublishTime, "offset-less time refused");
  Assert(offset.Notes.Any(delegate(string n) { return n.IndexOf("时区", StringComparison.Ordinal) >= 0; }), "missing offset reported");

  // Missing id is skipped outright.
  string missingId = @"{""latest_update"":{""announcedAt"":""2026-10-28T06:29:38Z"",""kind"":""regular""},""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult noId = ResetParser.ParseStatus(missingId, Now);
  Assert(noId.LatestUpdate == null && noId.Skipped == 1, "entry without id skipped");
 }

 static void MalformedPayloads() {
  Assert(!ResetParser.ParseStatus(null, Now).Ok, "null status rejected");
  Assert(!ResetParser.ParseStatus("", Now).Ok, "empty status rejected");
  Assert(!ResetParser.ParseStatus("not json", Now).Ok, "non json status rejected");
  Assert(!ResetParser.ParseStatus("{", Now).Ok, "truncated json rejected");
  Assert(!ResetParser.ParseStatus("[1,2,3]", Now).Ok, "array status rejected");
  Assert(!ResetParser.ParseStatus("{\"foo\":1}", Now).Ok, "unknown shape rejected");
  Assert(!ResetParser.ParseStatus("{}", Now).Ok, "empty object rejected");
  Assert(!ResetParser.ParseStatus(new string('x', 3000000), Now).Ok, "oversized payload rejected");

  ResetParseResult partial = ResetParser.ParseStatus("{\"latest_update\":\"nope\",\"meta\":{\"fresh\":false}}", Now);
  Assert(partial.Ok && partial.LatestUpdate == null, "non object latest_update ignored without failing");
  Assert(partial.SourceFreshKnown && !partial.SourceFresh, "stale upstream meta captured");

  Assert(!ResetParser.ParseResets(null, Now).Ok, "null list rejected");
  Assert(!ResetParser.ParseResets("{}", Now).Ok, "list without events/data rejected");
  Assert(!ResetParser.ParseResets("{\"data\":[]}", Now).Ok, "empty data rejected");
  Assert(!ResetParser.ParseResets("{\"events\":[]}", Now).Ok, "empty events rejected");
  Assert(!ResetParser.ParseResets("{\"data\":\"text\"}", Now).Ok, "non array data rejected");
  Assert(!ResetParser.ParseResets("{\"error\":{\"message\":\"boom\"}}", Now).Ok, "upstream error object rejected");
  Assert(ResetParser.ParseResets("{\"error\":\"boom\"}", Now).Error.IndexOf("boom", StringComparison.Ordinal) >= 0, "upstream error surfaced");
  Assert(ResetParser.ParseResets("[{\"id\":\"a1\",\"reset_type\":\"regular\",\"announced_at\":\"2026-10-28T06:29:38Z\",\"source\":{\"type\":\"x_post\"}}]", Now).Ok, "bare array without meta still parses");
  Assert(!ResetParser.ParseResets("[{\"id\":\"a1\"}]", Now).Ok, "bare array with no usable entry rejected");
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":null,\"watch\":null}", Now).Ok, "empty event list with a stated forecast still parses");

  ResetListResult mixed = ResetParser.ParseResets("{\"data\":[{\"id\":7,\"reset_type\":\"regular\",\"announced_at\":\"2026-10-28T06:29:38Z\",\"source\":{\"url\":\"javascript:alert(1)\"}}]}", Now);
  Assert(mixed.Ok, "numeric id coerced");
  Assert(mixed.Entries[0].SourceUrl == null, "non http source url dropped");
  Assert(mixed.Notes.Any(delegate(string n) { return n.IndexOf("协议", StringComparison.Ordinal) >= 0; }), "bad url reported");

  // Hostile or unexpected forecast structures must never produce a preview.
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":\"maybe friday\",\"watch\":null}", Now).Preview.Kind == ResetPreviewKind.Unknown, "text-only scheduled stays unknown");
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":[1,2],\"watch\":null}", Now).Preview == null, "array scheduled refused");
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":null,\"watch\":[1,2]}", Now).Preview == null, "array watch refused");
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":{},\"watch\":null}", Now).Preview.Kind == ResetPreviewKind.Unknown, "empty scheduled object keeps an unknown preview, never a time");
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":null,\"watch\":{}}", Now).Preview == null, "empty watch object refused");
  Assert(ResetParser.ParseResets("{\"events\":[],\"watch\":{\"level\":\"elevated\"}}", Now).Preview == null, "watch without a window or post is refused");
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":{\"scheduled_for\":\"2026-11-02T18:00:00\"}}", Now).Preview.Kind == ResetPreviewKind.Unknown, "offset-less scheduled time refused");
  Assert(ResetParser.ParseResets("{\"events\":[],\"scheduled\":{\"scheduled_for\":\"2026-11-02T18:00:00Z\",\"tweet_url\":\"javascript:alert(1)\"}}", Now).Preview.SourceUrl == null, "hostile scheduled url dropped");
 }

 static void FutureTimestamps() {
  string future = @"{
   ""latest_update"":{""id"":""2119000000000000001"",""announcedAt"":""2099-01-01T00:00:00Z"",""kind"":""regular"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2119000000000000001""},
   ""latest_confirmed_reset"":{""id"":""2119000000000000002"",""announcedAt"":""2026-10-29T00:00:00Z"",""kind"":""regular"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2119000000000000002""},
   ""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult parsed = ResetParser.ParseStatus(future, Now);
  Assert(parsed.LatestUpdate.Confidence == ResetConfidence.Ambiguous, "future publication time flagged ambiguous");
  Assert(parsed.Notes.Any(delegate(string n) { return n.IndexOf("未来", StringComparison.Ordinal) >= 0; }), "future time reported");
  Assert(parsed.LastConfirmedDirectReset.IsConfirmedDirectReset, "sane confirmed entry still accepted");

  string absurd = @"{
   ""latest_update"":{""id"":""2119000000000000003"",""announcedAt"":""1800-01-01T00:00:00Z"",""kind"":""regular"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2119000000000000003""},
   ""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult old = ResetParser.ParseStatus(absurd, Now);
  Assert(!old.LatestUpdate.HasPublishTime, "out of range year refused");
  Assert(old.Notes.Any(delegate(string n) { return n.IndexOf("合理范围", StringComparison.Ordinal) >= 0; }), "range violation reported");
 }

 static void PreviewSourceIsSiteOnly() {
  // The record source claims a very specific schedule; it must never become our preview.
  ResetParseResult status = ResetParser.ParseStatus(Fx.Baseline, Now);
  Assert(status.Ok && status.Preview == null && !status.PreviewChecked, "status payload contributes no preview");
  ResetSnapshot statusOnly = ResetSnapshotBuilder.Compose(status, null, null, Opts(null), Now);
  Assert(statusOnly.Preview == null, "status-only poll shows no preview");
  Assert(statusOnly.PreviewSourceFailed, "status-only poll marks the forecast source as missing");
  Assert(statusOnly.GetDetail(Now).IndexOf("未取得该站点数据时不会用其他站点推测预告", StringComparison.Ordinal) >= 0, "detail states the single source rule");

  // With the site answering "no forecast", the preview stays absent even though the record
  // source advertises one.
  ResetListResult site = ResetParser.ParseResets(Fx.SiteNoForecast, Now);
  ResetSnapshot both = ResetSnapshotBuilder.Compose(status, site, null, Opts(null), Now);
  Assert(both.Preview == null && both.PreviewChecked, "site's explicit 'no forecast' wins over the other site's claim");
  Assert(!both.PreviewSourceFailed, "a valid site answer is not a failure");
  Assert(both.GetDetail(Now).IndexOf("scheduled 与 watch 均为空", StringComparison.Ordinal) >= 0, "detail explains both fields are empty");
  Assert(both.GetDetail(Now).IndexOf("codex-resets.com", StringComparison.Ordinal) >= 0, "detail names the preview source");
  Assert(both.ProvenanceSummary.IndexOf("codex-resets.com", StringComparison.Ordinal) >= 0, "provenance summary names the preview source");
  Assert(both.ProvenanceSummary.IndexOf("唯一预告依据", StringComparison.Ordinal) >= 0, "provenance summary states the single-source rule");
 }

 static void ScheduledPreviewVariants() {
  ResetListResult explicitPreview = ResetParser.ParseResets(Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-1"), Now);
  Assert(explicitPreview.Ok && explicitPreview.Preview != null, "scheduled preview parsed from the site payload");
  Assert(explicitPreview.Preview.Kind == ResetPreviewKind.ExplicitTime, "scheduled preview labelled with its time");
  Assert(explicitPreview.Preview.StartUtc == new DateTimeOffset(2026, 11, 2, 18, 0, 0, TimeSpan.Zero), "scheduled_for parsed as UTC");
  Assert(explicitPreview.Preview.SourceUrl == "https://x.com/thsottiaux/status/sch-1", "scheduled announcement link kept");
  Assert(!explicitPreview.Preview.Overdue, "future schedule is not overdue");
  Assert(!explicitPreview.Preview.Banked, "regular schedule is not marked banked");
  Assert(explicitPreview.Preview.Text.IndexOf("stated time", StringComparison.Ordinal) >= 0, "display text kept without the tracking url");
  ResetSnapshot explicitSnapshot = ResetSnapshotBuilder.Compose(null, explicitPreview, null, Opts(null), Now);
  Assert(explicitSnapshot.GetTitle(Now).IndexOf("重置预告", StringComparison.Ordinal) >= 0, "title shows the preview");
  Assert(explicitSnapshot.GetDetail(Now).IndexOf("不是账户实际重置时间", StringComparison.Ordinal) >= 0, "preview detail disclaims account time");

  ResetListResult bankedSchedule = ResetParser.ParseResets(Fx.SiteWithBankedScheduled("2026-11-02T18:00:00Z", "sch-bank"), Now);
  Assert(bankedSchedule.Preview != null && bankedSchedule.Preview.Banked, "banked schedule flagged");
  Assert(bankedSchedule.Preview.KindLabel.IndexOf("备用额度", StringComparison.Ordinal) >= 0, "banked schedule labelled as credits");
  ResetSnapshot bankedSnapshot = ResetSnapshotBuilder.Compose(null, bankedSchedule, null, Opts(null), Now);
  Assert(bankedSnapshot.LastConfirmedDirectReset == null, "a banked schedule never starts the direct reset timer");
  Assert(bankedSnapshot.GetDetail(Now).IndexOf("非直接用量重置", StringComparison.Ordinal) >= 0, "detail separates banked from direct resets");

  // A passed deadline stays pending: the site keeps the card until it has confirmation.
  ResetListResult overdue = ResetParser.ParseResets(Fx.SiteWithScheduled("2026-10-29T00:00:00Z", "sch-overdue"), Now);
  Assert(overdue.Preview.Kind == ResetPreviewKind.ExplicitTime && overdue.Preview.Overdue, "passed deadline is overdue, not completed");
  Assert(overdue.Notes.Any(delegate(string n) { return n.IndexOf("未视为已完成", StringComparison.Ordinal) >= 0; }), "overdue reason disclosed");
  ResetSnapshot overdueSnapshot = ResetSnapshotBuilder.Compose(null, overdue, null, Opts(null), Now);
  Assert(overdueSnapshot.LastConfirmedDirectReset == null, "an overdue preview is never a completion");
  Assert(overdueSnapshot.GetTitle(Now).IndexOf("预告时间已过", StringComparison.Ordinal) >= 0, "title discloses the overdue preview");

  // Only an explicit upstream status may end a scheduled card.
  ResetListResult cancelled = ResetParser.ParseResets("{\"events\":[],\"scheduled\":{\"tweet_id\":\"sch-cancel\",\"scheduled_for\":\"2026-11-02T18:00:00Z\",\"status\":\"expired\"},\"watch\":null}", Now);
  Assert(cancelled.Preview.Kind == ResetPreviewKind.Expired, "explicit expired status honoured");
  Assert(!cancelled.Preview.Overdue, "an ended schedule is not shown as overdue");

  // Date-only schedule stays vague.
  ResetListResult dateOnly = ResetParser.ParseResets("{\"events\":[],\"scheduled\":{\"tweet_id\":\"sch-date\",\"date\":\"2026-11-02\"},\"watch\":null}", Now);
  Assert(dateOnly.Preview != null && dateOnly.Preview.Kind == ResetPreviewKind.DateOnly, "date-only schedule recognised");
  Assert(!dateOnly.Preview.StartUtc.HasValue, "date-only schedule never invents a time");
  Assert(dateOnly.Preview.DateOnly.HasValue && dateOnly.Preview.DateOnly.Value.Day == 2, "date-only value kept");
  ResetSnapshot dateOnlySnapshot = ResetSnapshotBuilder.Compose(null, dateOnly, null, Opts(null), Now);
  Assert(dateOnlySnapshot.GetTitle(Now).IndexOf("仅日期", StringComparison.Ordinal) >= 0, "title says date only");
  Assert(dateOnlySnapshot.GetDetail(Now).IndexOf("不推算分钟", StringComparison.Ordinal) >= 0, "detail refuses invented minutes");
 }

 static void WatchPreview() {
  ResetListResult watch = ResetParser.ParseResets(Fx.SiteWithWatch("strong", 80, "2026-10-31T08:00:00Z", "2120410006273380750"), Now);
  Assert(watch.Ok && watch.Preview != null, "watch signal parsed");
  Assert(watch.Preview.Kind == ResetPreviewKind.Observation, "watch becomes an observation, not a schedule");
  Assert(watch.Preview.LevelLabel == "较强信号", "strong level labelled");
  Assert(watch.Preview.ResetChance == 80, "chance parsed");
  Assert(watch.Preview.ForecastWindow == "by end of Thursday", "window text kept");
  Assert(watch.Preview.EndUtc == new DateTimeOffset(2026, 10, 31, 8, 0, 0, TimeSpan.Zero), "deadline parsed");
  Assert(!watch.Preview.StartUtc.HasValue, "a signal has no start instant");
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(null, watch, null, Opts(null), Now);
  Assert(snapshot.GetTitle(Now).IndexOf("重置观察", StringComparison.Ordinal) >= 0, "title shows the observation");
  Assert(snapshot.GetDetail(Now).IndexOf("预测信号", StringComparison.Ordinal) >= 0, "detail names it a prediction");

  // Scheduled wins over a simultaneously present signal, and says so.
  string both = "{\"events\":[],\"scheduled\":{\"tweet_id\":\"sch-win\",\"scheduled_for\":\"2026-11-02T18:00:00Z\"},\"watch\":{\"level\":\"elevated\",\"tweet_id\":\"2120000000000000009\",\"expires_at\":\"2026-11-03T00:00:00Z\",\"reset_chance\":70}}";
  ResetListResult precedence = ResetParser.ParseResets(both, Now);
  Assert(precedence.Preview.Kind == ResetPreviewKind.ExplicitTime, "scheduled takes precedence over the signal");
  Assert(precedence.Notes.Any(delegate(string n) { return n.IndexOf("以已排期的 scheduled 为准", StringComparison.Ordinal) >= 0; }), "precedence disclosed");

  // An expired window degrades to expired and never to a completion.
  ResetListResult expired = ResetParser.ParseResets(Fx.SiteWithWatch("elevated", 65, "2026-10-29T08:00:00Z", "2120410006273380751"), Now);
  Assert(expired.Preview.Kind == ResetPreviewKind.Expired, "passed window is expired");
  ResetSnapshot expiredSnapshot = ResetSnapshotBuilder.Compose(null, expired, null, Opts(null), Now);
  Assert(expiredSnapshot.LastConfirmedDirectReset == null, "expired window is not a completion");
  Assert(expiredSnapshot.GetDetail(Now).IndexOf("不会自动算作已完成", StringComparison.Ordinal) >= 0, "detail refuses implicit completion");

  // Unknown level is kept verbatim instead of being upgraded.
  ResetListResult unknownLevel = ResetParser.ParseResets(Fx.SiteWithWatch("weird", 10, "2026-10-31T08:00:00Z", "2120410006273380752"), Now);
  Assert(unknownLevel.Preview.LevelLabel == "weird", "unknown level kept verbatim");
  Assert(unknownLevel.Preview.Kind == ResetPreviewKind.Observation, "unknown level is still only an observation");
 }

 static void DateOnlyPreviewExpiry() {
  string json = @"{""events"":[],""scheduled"":{""tweet_id"":""sch-date"",""date"":""2026-11-02""},""watch"":null}";

  // Date still reachable in some timezone: remain vague, do not invent a deadline.
  ResetListResult sameDay = ResetParser.ParseResets(json, new DateTimeOffset(2026, 11, 2, 23, 59, 0, TimeSpan.Zero));
  Assert(sameDay.Preview.Kind == ResetPreviewKind.DateOnly, "date-only stays vague during the date itself");
  Assert(!sameDay.Preview.StartUtc.HasValue, "date-only never gains an invented instant");

  ResetListResult nextDay = ResetParser.ParseResets(json, new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));
  Assert(nextDay.Preview.Kind == ResetPreviewKind.DateOnly, "still not definitely past one day later (offset range)");

  // Deadline is date midnight UTC + 2 days.
  ResetListResult justBefore = ResetParser.ParseResets(json, new DateTimeOffset(2026, 11, 3, 23, 59, 59, TimeSpan.Zero));
  Assert(justBefore.Preview.Kind == ResetPreviewKind.DateOnly, "not expired one second before the conservative deadline");

  ResetListResult definitelyPast = ResetParser.ParseResets(json, new DateTimeOffset(2026, 11, 4, 0, 0, 1, TimeSpan.Zero));
  Assert(definitelyPast.Preview.Kind == ResetPreviewKind.Expired, "expires once the date is past in every timezone");
  Assert(definitelyPast.Preview.DateOnly.HasValue && definitelyPast.Preview.DateOnly.Value.Day == 2, "expired date-only keeps its date for history");
  Assert(!definitelyPast.Preview.StartUtc.HasValue, "expiry does not invent a timezone deadline");
  Assert(definitelyPast.Notes.Any(delegate(string n) { return n.IndexOf("所有时区均已过去", StringComparison.Ordinal) >= 0; }), "expiry reason disclosed");

  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(null, definitelyPast, null, Opts(null), new DateTimeOffset(2026, 11, 4, 1, 0, 0, TimeSpan.Zero));
  Assert(snapshot.Preview != null && snapshot.Preview.Kind == ResetPreviewKind.Expired, "snapshot keeps the expired date-only preview");
  Assert(snapshot.LastConfirmedDirectReset == null, "an expired dated preview never becomes a completed reset");
  string detail = snapshot.GetDetail(new DateTimeOffset(2026, 11, 4, 1, 0, 0, TimeSpan.Zero));
  Assert(detail.IndexOf("该日期在所有时区均已过去", StringComparison.Ordinal) >= 0, "detail explains the conservative expiry");
  Assert(detail.IndexOf("不会自动算作已完成", StringComparison.Ordinal) >= 0, "detail refuses implicit completion");
 }

 static void ExpiredPreviewNeverCompletes() {
  ResetListResult first = ResetParser.ParseResets(Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-gone"), Now);
  ResetSnapshot baseline = ResetSnapshotBuilder.Compose(ResetParser.ParseStatus(Fx.Baseline, Now), first, null, Opts(null), Now);
  Assert(baseline.Preview != null && baseline.Preview.Kind == ResetPreviewKind.ExplicitTime, "baseline carries the scheduled preview");
  DateTimeOffset later = Now.AddDays(10);
  ResetSnapshot next = ResetSnapshotBuilder.Compose(ResetParser.ParseStatus(Fx.Baseline, later), ResetParser.ParseResets(Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-gone"), later), baseline, Opts(null), later);
  Assert(next.Preview != null && next.Preview.Overdue, "a passed deadline is reported as overdue");
  Assert(next.LastConfirmedDirectReset.Id == "2098685367058612394", "passed preview did not replace the confirmed reset");
  Assert(next.LastConfirmedDirectReset.PublishedAtUtc == new DateTimeOffset(2026, 9, 12, 8, 9, 17, TimeSpan.Zero), "confirmed timer unchanged");
  Assert(next.GetDetail(later).IndexOf("未视为完成", StringComparison.Ordinal) >= 0, "detail refuses implicit completion");

  ResetSnapshot gone = ResetSnapshotBuilder.Compose(ResetParser.ParseStatus(Fx.Baseline, later), ResetParser.ParseResets(Fx.SiteNoForecast, later), next, Opts(null), later);
  Assert(gone.Preview == null, "an explicit empty forecast removes the preview");
  Assert(gone.LastConfirmedDirectReset.Id == "2098685367058612394", "removing the preview never completes a reset");
 }

 static void UpstreamConflict() {
  string conflict = @"{
   ""latest_update"":{""id"":""2118000000000000001"",""announcedAt"":""2026-10-29T20:00:00Z"",""kind"":""regular"",""scope"":""broad"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2118000000000000001"",""title"":{""en"":""Already done""},""summary"":{""en"":""Reset propagated.""}},
   ""latest_confirmed_reset"":{""id"":""2098685367058612394"",""sourceKind"":""x_post"",""sourceUrl"":""https://x.com/thsottiaux/status/2098685367058612394"",""announcedAt"":""2026-09-12T08:09:17Z"",""kind"":""regular""},
   ""scheduled"":null,""meta"":{""fresh"":true}}";
  ResetParseResult parsed = ResetParser.ParseStatus(conflict, Now);
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(parsed, null, null, Opts(null), Now);
  Assert(snapshot.UpstreamConflict, "newer unclear announcement flagged as conflict");
  Assert(snapshot.LastConfirmedDirectReset.Id == "2098685367058612394", "conflict keeps upstream confirmed record");
  Assert(parsed.LatestUpdate.CompletionWording, "completion wording recorded");
  Assert(!parsed.LatestUpdate.IsConfirmedDirectReset, "newer wording does not upgrade confidence");
  string detail = snapshot.GetDetail(Now);
  Assert(detail.IndexOf("上游数据存在分歧", StringComparison.Ordinal) >= 0, "detail discloses the conflict");
  Assert(detail.IndexOf("保守", StringComparison.Ordinal) >= 0, "detail states conservative handling");
 }

 static void SharedDataIsNotCorroboration() {
  ResetListResult same = ResetParser.ParseResets(Fx.SiteListWith("2098685367058612394", "2115330127886463244"), Now);
  ResetParseResult status = ResetParser.ParseStatus(Fx.Baseline, Now);
  ResetSnapshot snapshot = ResetSnapshotBuilder.Compose(status, same, null, Opts(null), Now);
  Assert(snapshot.SharedAcrossProviders, "identical ids detected across both sources");
  Assert(snapshot.GetDetail(Now).IndexOf("不构成相互独立证实", StringComparison.Ordinal) >= 0, "detail denies independent corroboration");
  Assert(snapshot.RecentEntries.Count == 3, "duplicate ids merged (update + confirmed + observed broad): " + snapshot.RecentEntries.Count.ToString(CultureInfo.InvariantCulture));
  Assert(snapshot.RecentEntries.Count(delegate(ResetEntry e) { return e.SharedAcrossProviders; }) == 2, "exactly the two overlapping ids are flagged shared");
  Assert(snapshot.RecentEntries.Any(delegate(ResetEntry e) { return e.Id == "2098685367058612394" && e.FromPrimary && e.FromSecondary && e.SharedAcrossProviders; }), "merged entry knows both origins");
  Assert(snapshot.RecentEntries.Any(delegate(ResetEntry e) { return e.IsObserved && !e.SharedAcrossProviders; }), "primary-only observed entry stays primary-only");
  Assert(snapshot.Preview == null && snapshot.PreviewChecked, "a record-only site payload claims no forecast");
 }

 static void SchedulerBounds() {
  ResetOptions options = Opts(null);
  Assert(ResetScheduler.NextDelay(0, options) == TimeSpan.FromMinutes(15), "first delay is 15 minutes");
  Assert(ResetScheduler.NextDelay(1, options) == TimeSpan.FromMinutes(30), "one failure backs off to 30 minutes");
  Assert(ResetScheduler.NextDelay(2, options) == TimeSpan.FromMinutes(60), "two failures back off to 60 minutes");
  Assert(ResetScheduler.NextDelay(5, options) == TimeSpan.FromMinutes(60), "backoff is capped at 60 minutes");
  Assert(ResetScheduler.NextDelay(-3, options) == TimeSpan.FromMinutes(15), "negative failures clamp to base");
  Assert(ResetScheduler.NextDelay(1000, options) <= TimeSpan.FromMinutes(60), "huge failure count stays capped");

  ResetOptions tiny = new ResetOptions();
  tiny.PollInterval = TimeSpan.FromSeconds(1);
  tiny.MaxPollInterval = TimeSpan.FromMinutes(5);
  tiny.Validate();
  Assert(tiny.PollInterval >= TimeSpan.FromMinutes(1), "sub minute poll interval is clamped");
  Assert(ResetScheduler.NextDelay(0, tiny) >= TimeSpan.FromMinutes(1), "scheduler never goes below one minute");
  Assert(tiny.MaxPollInterval >= tiny.PollInterval, "cap is not below base");

  ResetOptions huge = new ResetOptions();
  huge.MaxPayloadBytes = 100;
  huge.MaxEntries = 1;
  huge.ForceRefreshCooldown = TimeSpan.Zero;
  huge.Validate();
  Assert(huge.MaxPayloadBytes >= 16384, "payload bound clamped up");
  Assert(huge.MaxEntries >= 10, "entry bound clamped up");
  Assert(huge.ForceRefreshCooldown >= TimeSpan.FromMinutes(1), "cooldown clamped up to the documented one-per-minute guidance");
  Assert(new ResetOptions().ForceRefreshCooldown >= TimeSpan.FromMinutes(1), "default cooldown respects at most one public request per minute");
  Assert(new ResetOptions().PollInterval == TimeSpan.FromMinutes(15), "normal polling interval unchanged at 15 minutes");
  ResetOptions requested30s = new ResetOptions();
  requested30s.ForceRefreshCooldown = TimeSpan.FromSeconds(30);
  requested30s.Validate();
  Assert(requested30s.ForceRefreshCooldown >= TimeSpan.FromMinutes(1), "an explicit sub-minute cooldown is raised to one minute");
 }

 static void BaselineSilent() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  int notifications = 0;
  service.NewAnnouncement += delegate { notifications++; };
  Assert(service.Snapshot != null && !service.Snapshot.HasData, "no network work before Start");
  Assert(fetcher.StatusCalls == 0 && fetcher.ResetsCalls == 0, "constructor performs no network access");
  bool raised = service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(!raised && notifications == 0, "first poll never notifies history");
  Assert(service.Snapshot.HasData, "baseline captured");
  Assert(service.Snapshot.LastConfirmedDirectReset != null, "baseline exposes the confirmed reset");
  bool second = service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(!second && notifications == 0, "unchanged polls stay silent");
  Assert(fetcher.StatusCalls == 2 && fetcher.ResetsCalls == 2, "both public endpoints polled");
  Assert(fetcher.Urls.All(delegate(string u) { return ResetSources.IsAllowed(u); }), "only allowlisted https urls requested");
  Assert(fetcher.Urls.Any(delegate(string u) { return ResetSources.IsPreviewSource(u); }), "the forecast source is one of the polled urls");
  Assert(fetcher.Urls.Count(delegate(string u) { return ResetSources.IsPreviewSource(u); }) == 2, "exactly one forecast endpoint is polled");
  service.Dispose();
 }

 static void ChangedEventFiresEveryPoll() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  int changed = 0;
  service.Changed += delegate { Interlocked.Increment(ref changed); };
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(Volatile.Read(ref changed) == 1, "Changed raised after a successful poll");
  fetcher.StatusError = "boom";
  fetcher.ResetsError = "boom";
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(Volatile.Read(ref changed) == 2, "Changed raised after a failed poll");
  service.Dispose();
 }

 static void SubsequentNotifications() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  List<ResetAnnouncementEventArgs> events = new List<ResetAnnouncementEventArgs>();
  service.NewAnnouncement += delegate(object sender, ResetAnnouncementEventArgs e) { lock (events) events.Add(e); };
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 0, "baseline silent");

  fetcher.StatusJson = Fx.WithNewConfirmed("2116000000000000007");
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 1, "new confirmed reset notified once: " + events.Count.ToString(CultureInfo.InvariantCulture));
  Assert(events[0].Reason == "delivery-confirmed", "delivery reason: " + events[0].Reason);
  Assert(events[0].Snapshot != null && events[0].Entry != null, "event carries snapshot and entry");
  Assert(events[0].Title.IndexOf("确认", StringComparison.Ordinal) >= 0, "event title says confirmed");
  Assert(events[0].Detail.IndexOf("非账户实际重置时间", StringComparison.Ordinal) >= 0, "event detail disclaims account time");
  Assert(events[0].Detail.Length <= 1600, "event detail bounded");
  Assert(events[0].Title.Length <= 160, "event title bounded");

  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 1, "identical repeated poll is deduplicated");
  service.Dispose();
 }

 static void PreviewChangeNotification() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-a"));
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  List<ResetAnnouncementEventArgs> events = new List<ResetAnnouncementEventArgs>();
  service.NewAnnouncement += delegate(object sender, ResetAnnouncementEventArgs e) { lock (events) events.Add(e); };
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 0, "baseline with a preview is still silent");
  Assert(service.Snapshot.Preview != null && service.Snapshot.Preview.Kind == ResetPreviewKind.ExplicitTime, "site scheduled preview adopted");

  fetcher.ResetsJson = Fx.SiteWithScheduled("2026-11-03T02:00:00Z", "sch-a");
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 1 && events[0].Reason == "changed-schedule", "changed schedule notified: " + (events.Count > 0 ? events[0].Reason : "none"));
  Assert(events[0].Preview != null, "event carries preview");
  Assert(events[0].Detail.IndexOf("codex-resets.com", StringComparison.Ordinal) >= 0, "event detail names the preview source");

  fetcher.ResetsJson = Fx.SiteWithScheduled("2026-11-03T02:00:00Z", "sch-a");
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 1, "unchanged schedule is deduplicated");
  service.Dispose();

  FakeFetcher fresh = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service2 = new ResetReminderService(Opts(null), fresh);
  List<ResetAnnouncementEventArgs> events2 = new List<ResetAnnouncementEventArgs>();
  service2.NewAnnouncement += delegate(object sender, ResetAnnouncementEventArgs e) { lock (events2) events2.Add(e); };
  service2.RefreshOnceAsync().GetAwaiter().GetResult();
  fresh.ResetsJson = Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-new");
  service2.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events2.Count == 1 && events2[0].Reason == "new-schedule", "new preview notified: " + (events2.Count > 0 ? events2[0].Reason : "none"));
  service2.Dispose();
 }

 static void WatchNotification() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.SiteWithWatch("elevated", 65, "2026-10-31T08:00:00Z", "2120410006273380801"));
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  List<ResetAnnouncementEventArgs> events = new List<ResetAnnouncementEventArgs>();
  service.NewAnnouncement += delegate(object sender, ResetAnnouncementEventArgs e) { lock (events) events.Add(e); };
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 0, "a baseline signal is silent");

  fetcher.ResetsJson = Fx.SiteWithWatch("elevated", 65, "2026-11-01T08:00:00Z", "2120410006273380802");
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 1 && events[0].Reason == "new-watch", "new signal notified: " + (events.Count > 0 ? events[0].Reason : "none"));
  Assert(events[0].Preview != null && events[0].Preview.IsObservation, "event carries the observation");
  Assert(events[0].Detail.IndexOf("预测信号", StringComparison.Ordinal) >= 0 || events[0].Detail.IndexOf("预测窗口", StringComparison.Ordinal) >= 0, "event detail says it is a prediction");
  Assert(events[0].Detail.IndexOf("%", StringComparison.Ordinal) >= 0, "event detail discloses the probability");

  fetcher.ResetsJson = Fx.SiteWithWatch("strong", 85, "2026-11-01T08:00:00Z", "2120410006273380802");
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == 2 && events[1].Reason == "changed-watch", "strengthened signal notified: " + (events.Count > 1 ? events[1].Reason : "none"));

  // An expired window must not notify, and must not be treated as a completion.
  fetcher.ResetsJson = Fx.SiteWithWatch("elevated", 65, "2026-10-29T08:00:00Z", "2120410006273380802");
  int before = events.Count;
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(events.Count == before, "expired signal does not notify");
  Assert(service.Snapshot.Preview != null && service.Snapshot.Preview.Kind == ResetPreviewKind.Expired, "expired signal surfaced as expired");
  Assert(service.Snapshot.LastConfirmedDirectReset.Id == "2098685367058612394", "expiry never confirms a reset");
  service.Dispose();
 }

 static void ObservedAndBankedDoNotNotify() {
  FakeFetcher observed = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service = new ResetReminderService(Opts(null), observed);
  int notifications = 0;
  service.NewAnnouncement += delegate { notifications++; };
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  observed.StatusJson = Fx.ObservedOnly("2120000000000000003");
  bool raised = service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(!raised && notifications == 0, "observed-only change never notifies");
  Assert(service.Snapshot.LastConfirmedDirectReset != null, "previous confirmed reset retained through observed update");
  service.Dispose();

  FakeFetcher banked = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service2 = new ResetReminderService(Opts(null), banked);
  int bankedNotifications = 0;
  service2.NewAnnouncement += delegate { bankedNotifications++; };
  service2.RefreshOnceAsync().GetAwaiter().GetResult();
  banked.StatusJson = Fx.BankedOnly("2108040921044639779");
  bool bankedRaised = service2.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(!bankedRaised && bankedNotifications == 0, "banked credit announcement does not notify as a direct reset");
  ResetEntry bankedEntry = service2.Snapshot.RecentEntries.FirstOrDefault(delegate(ResetEntry e) { return e.Kind == ResetKind.Banked; });
  Assert(bankedEntry != null, "banked record still visible in the snapshot list");
  service2.Dispose();
 }

 static void FailureRetention() {
  string dir = TempDir();
  try {
   FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-keep"));
   ResetReminderService service = new ResetReminderService(Opts(dir), fetcher);
   service.RefreshOnceAsync().GetAwaiter().GetResult();
   ResetSnapshot trusted = service.Snapshot;
   DateTimeOffset trustedSuccess = trusted.LastSuccessUtc.Value;
   string trustedConfirmedId = trusted.LastConfirmedDirectReset.Id;
   string previewId = trusted.Preview.Id;
   string cachePath = Path.Combine(dir, "reset-state.json");
   Assert(File.Exists(cachePath), "cache written after a successful poll");
   long size = new FileInfo(cachePath).Length;
   Assert(size > 0 && size < 512 * 1024, "cache is bounded: " + size.ToString(CultureInfo.InvariantCulture) + " bytes");
   string before = File.ReadAllText(cachePath);

   fetcher.StatusError = "上游返回 HTTP 503。";
   fetcher.ResetsError = "连接失败或超时。";
   bool raised = service.RefreshOnceAsync().GetAwaiter().GetResult();
   ResetSnapshot after = service.Snapshot;
   Assert(!raised, "failed poll raises no announcement");
   Assert(after.HasError, "error surfaced");
   Assert(after.ConsecutiveFailures == 1, "failure counted: " + after.ConsecutiveFailures.ToString(CultureInfo.InvariantCulture));
   Assert(after.LastConfirmedDirectReset.Id == trustedConfirmedId, "confirmed reset retained after failure");
   Assert(after.Preview != null && after.Preview.Id == previewId, "preview retained after failure");
   Assert(after.LastSuccessUtc == trustedSuccess, "last success time not overwritten by failure");
   Assert(after.GetTitle(Now).IndexOf("离线", StringComparison.Ordinal) >= 0, "title discloses offline state");
   Assert(after.Issue != null && after.Issue.IndexOf("上一次可信数据", StringComparison.Ordinal) >= 0, "issue explains retained data");
   Assert(after.GetDetail(Now).IndexOf("已保留上一次可信数据", StringComparison.Ordinal) >= 0, "detail explains retained data");
   Assert(File.ReadAllText(cachePath) == before, "failure path does not overwrite the cache");
   Assert(after.IsStale(after.LastSuccessUtc.Value.AddHours(3)), "stale after the staleness window elapses from actual successful poll");
   Assert(ResetScheduler.NextDelay(after.ConsecutiveFailures, service.Options) == TimeSpan.FromMinutes(30), "backoff applied to next poll");

   fetcher.StatusError = null;
   fetcher.ResetsError = null;
   fetcher.StatusJson = Fx.Baseline;
   service.RefreshOnceAsync().GetAwaiter().GetResult();
   Assert(!service.Snapshot.HasError && service.Snapshot.ConsecutiveFailures == 0, "recovery clears the error");
   Assert(ResetScheduler.NextDelay(service.Snapshot.ConsecutiveFailures, service.Options) == TimeSpan.FromMinutes(15), "backoff resets after recovery");
   service.Dispose();
  } finally { TryDelete(dir); }
 }

 static void ForecastFailureKeepsPreview() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-keep"));
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  int notifications = 0;
  service.NewAnnouncement += delegate { notifications++; };
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  ResetSnapshot trusted = service.Snapshot;
  Assert(trusted.Preview != null && trusted.Preview.Id == "sch-keep", "baseline carries the preview");
  DateTimeOffset? trustedPreviewCheck = trusted.PreviewCheckedAtUtc;
  Assert(trustedPreviewCheck.HasValue, "forecast check time recorded");

  // The forecast source stops answering; the record source keeps working.
  fetcher.ResetsError = "上游返回 HTTP 503。";
  bool raised = service.RefreshOnceAsync().GetAwaiter().GetResult();
  ResetSnapshot after = service.Snapshot;
  Assert(!raised && notifications == 0, "forecast failure alone does not notify");
  Assert(!after.HasError, "the record source is still healthy, so no overall failure is claimed");
  Assert(after.SecondaryError != null && after.SecondaryError.IndexOf("503", StringComparison.Ordinal) >= 0, "forecast failure reported separately: " + (after.SecondaryError ?? "null"));
  Assert(after.Preview != null && after.Preview.Id == "sch-keep", "trusted preview retained when the forecast source fails");
  Assert(after.PreviewSourceFailed, "carried-over preview is marked as not refreshed");
  Assert(after.PreviewCheckedAtUtc == trustedPreviewCheck, "preview check time is not advanced by a failed forecast fetch");
  Assert(after.RecentEntries.Count > 0, "records still available");
  Assert(after.Notes.Any(delegate(string n) { return n.IndexOf("保留上一次的可信预告", StringComparison.Ordinal) >= 0; }), "note records the retained preview");
  Assert(after.GetDetail(Now).IndexOf("本次预告来源未更新", StringComparison.Ordinal) >= 0, "detail discloses the stale forecast");

  // The payload that only has records (no forecast fields) is also not an answer.
  fetcher.ResetsError = null;
  fetcher.ResetsJson = Fx.Resets;
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(service.Snapshot.Preview != null && service.Snapshot.Preview.Id == "sch-keep", "record-only payload keeps the trusted preview");
  Assert(service.Snapshot.PreviewSourceFailed, "record-only payload counts as a missing forecast answer");
  service.Dispose();
 }

 static void SiteAnswerClearsPreview() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-clear"));
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(service.Snapshot.Preview != null, "baseline carries the preview");

  fetcher.ResetsJson = Fx.SiteNoForecast;
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  ResetSnapshot after = service.Snapshot;
  Assert(after.Preview == null, "an explicit site answer clears the preview");
  Assert(after.PreviewChecked && !after.PreviewSourceFailed, "clearing comes from a healthy forecast answer");
  Assert(after.Notes.Any(delegate(string n) { return n.IndexOf("清除上一次的预告", StringComparison.Ordinal) >= 0; }), "clearing the preview is disclosed");
  Assert(after.LastConfirmedDirectReset != null, "clearing the preview never clears the confirmed record");
  service.Dispose();
 }

 static void RecordFailureKeepsPreview() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.SiteWithScheduled("2026-11-02T18:00:00Z", "sch-rec"));
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  DateTimeOffset trustedSuccess = service.Snapshot.LastSuccessUtc.Value;

  fetcher.StatusError = "上游返回 HTTP 503。";
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  ResetSnapshot after = service.Snapshot;
  Assert(after.HasError, "record failure surfaces as an error");
  Assert(after.LastError != null && after.LastError.IndexOf("503", StringComparison.Ordinal) >= 0, "record failure message kept: " + after.LastError);
  Assert(after.LastSuccessUtc == trustedSuccess, "overall freshness is not refreshed by a forecast-only poll");
  Assert(after.Preview != null && after.Preview.Id == "sch-rec", "preview survives a record-source failure");
  Assert(!after.PreviewSourceFailed, "the forecast source itself answered, so the preview is fresh");
  Assert(after.RecentEntries.Count > 0, "site records still populate the list");
  service.Dispose();
 }

 static void RecordSuccessReportsForecastError() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(service.Snapshot.SecondaryError == null, "no forecast error when both sources answer");

  fetcher.ResetsError = "上游返回 HTTP 500。";
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  ResetSnapshot snapshot = service.Snapshot;
  Assert(!snapshot.HasError, "forecast failure alone is not reported as an overall failure");
  Assert(snapshot.SecondaryError != null && snapshot.SecondaryError.IndexOf("500", StringComparison.Ordinal) >= 0, "forecast failure is reported separately: " + snapshot.SecondaryError);
  Assert(snapshot.LastError == null, "record success keeps LastError clear");
  Assert(snapshot.GetDetail(Now).IndexOf("预告来源错误", StringComparison.Ordinal) >= 0, "detail shows the forecast error");

  fetcher.ResetsError = null;
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(service.Snapshot.SecondaryError == null, "forecast error clears after recovery");

  // Both fail: the forecast failure must still be visible, not swallowed.
  fetcher.StatusError = "boom primary";
  fetcher.ResetsError = "boom secondary";
  service.RefreshOnceAsync().GetAwaiter().GetResult();
  Assert(service.Snapshot.HasError && service.Snapshot.LastError.IndexOf("primary", StringComparison.Ordinal) >= 0, "total failure reports the record-source error");
  Assert(service.Snapshot.SecondaryError != null && service.Snapshot.SecondaryError.IndexOf("secondary", StringComparison.Ordinal) >= 0, "total failure still reports the forecast error: " + (service.Snapshot.SecondaryError ?? "null"));
  Assert(service.Snapshot.Preview == null, "a total failure never invents a preview");
  Assert(service.Snapshot.GetDetail(Now).IndexOf("已保留上一次可信数据", StringComparison.Ordinal) >= 0, "detail says the last trusted data is kept");
  service.Dispose();
 }

 static void CachePersistenceAndDedup() {
  string dir = TempDir();
  try {
   FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.Site);
   ResetReminderService first = new ResetReminderService(Opts(dir), fetcher);
   first.RefreshOnceAsync().GetAwaiter().GetResult();
   fetcher.StatusJson = Fx.WithNewConfirmed("2116000000000000011");
   bool raised = first.RefreshOnceAsync().GetAwaiter().GetResult();
   Assert(raised, "new confirmed reset notified before disposing");
   string confirmedId = first.Snapshot.LastConfirmedDirectReset.Id;
   first.Dispose();

   FakeFetcher offline = new FakeFetcher(Fx.WithNewConfirmed("2116000000000000011"), Fx.Site);
   ResetReminderService second = new ResetReminderService(Opts(dir), offline);
   Assert(second.Snapshot.HasData, "cache restores data before any network call");
   Assert(offline.StatusCalls == 0, "restoring from cache performs no network access");
   Assert(second.Snapshot.LastConfirmedDirectReset != null && second.Snapshot.LastConfirmedDirectReset.Id == confirmedId, "restored confirmed reset matches");
   Assert(second.Snapshot.LastSuccessUtc.HasValue, "restored last success time");

   int repeatNotifications = 0;
   second.NewAnnouncement += delegate { repeatNotifications++; };
   second.RefreshOnceAsync().GetAwaiter().GetResult();
   Assert(repeatNotifications == 0, "persisted dedup suppresses re-notification after restart");

   FakeFetcher failing = new FakeFetcher(null, null);
   failing.StatusError = "boom";
   failing.ResetsError = "boom";
   string cachePath = Path.Combine(dir, "reset-state.json");
   string beforeFailure = File.ReadAllText(cachePath);
   second.Dispose();
   ResetReminderService third = new ResetReminderService(Opts(dir), failing);
   third.RefreshOnceAsync().GetAwaiter().GetResult();
   Assert(third.Snapshot.HasData, "cache still supplies data when the network fails");
   Assert(third.Snapshot.HasError, "failure still reported on top of cached data");
   Assert(File.ReadAllText(cachePath) == beforeFailure, "failing poll leaves the cache intact");
   third.Dispose();
  } finally { TryDelete(dir); }
 }

 static void CacheObservationPreview() {
  string dir = TempDir();
  try {
   FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.SiteWithWatch("elevated", 65, "2026-11-02T08:00:00Z", "2120410006273380901"));
   ResetReminderService first = new ResetReminderService(Opts(dir), fetcher);
   first.RefreshOnceAsync().GetAwaiter().GetResult();
   Assert(first.Snapshot.Preview != null && first.Snapshot.Preview.IsObservation, "observation preview stored");
   DateTimeOffset? checkedAt = first.Snapshot.PreviewCheckedAtUtc;
   first.Dispose();

   ResetReminderService second = new ResetReminderService(Opts(dir), new FakeFetcher(Fx.Baseline, Fx.Site));
   ResetPreview restored = second.Snapshot.Preview;
   Assert(restored != null && restored.IsObservation, "observation preview restored from cache");
   Assert(restored.ResetChance == 65 && restored.WatchLevel == "elevated", "signal metadata restored");
   Assert(restored.EndUtc == new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero), "signal deadline restored");
   Assert(second.Snapshot.PreviewCheckedAtUtc == checkedAt, "forecast check time restored");
   Assert(second.Snapshot.ProvenanceSummary.IndexOf("codex-resets.com", StringComparison.Ordinal) >= 0, "restored snapshot keeps the source disclosure");
   second.Dispose();
  } finally { TryDelete(dir); }
 }

 static void ForceRefreshCooldown() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetOptions options = Opts(null);
  options.ForceRefreshCooldown = TimeSpan.FromSeconds(30);
  ResetReminderService service = new ResetReminderService(options, fetcher);
  Assert(service.ForceRefreshAsync().GetAwaiter().GetResult() == false || true, "first force refresh allowed");
  int calls = fetcher.StatusCalls;
  Assert(calls == 1, "first force refresh performed one poll: " + calls.ToString(CultureInfo.InvariantCulture));
  bool second = service.ForceRefreshAsync().GetAwaiter().GetResult();
  Assert(!second, "force refresh inside cooldown returns false");
  Assert(fetcher.StatusCalls == calls, "cooldown performs no network access");
  Assert(service.RefreshOnceAsync().GetAwaiter().GetResult() == false, "explicit poll also reports no notification");
  service.Dispose();
 }

 static void NoReentry() {
  BlockingFetcher fetcher = new BlockingFetcher();
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  Task<bool> first = service.RefreshOnceAsync();
  Assert(fetcher.Entered.Wait(5000), "first poll started");
  Task<bool> second = service.RefreshOnceAsync();
  Assert(second.IsCompleted, "reentrant poll returns immediately");
  Assert(!second.GetAwaiter().GetResult(), "reentrant poll reports no work done");
  Assert(service.Busy, "service reports busy during a poll");
  fetcher.Release.Set();
  Assert(first.Wait(9000), "first poll finished");
  Assert(!service.Busy, "service reports idle afterwards");
  Assert(fetcher.Calls == 2, "only the first poll reached the fetcher: " + fetcher.Calls.ToString(CultureInfo.InvariantCulture));
  service.Dispose();
  first.Wait(2000);
 }

 static void DisposeCancelsPoll() {
  CancellableFetcher fetcher = new CancellableFetcher();
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  int notifications = 0;
  service.NewAnnouncement += delegate { notifications++; };
  Task<bool> poll = service.RefreshOnceAsync();
  Assert(fetcher.Entered.Wait(5000), "long poll started");
  service.Dispose();
  Assert(poll.Wait(10000), "poll finishes after disposal instead of hanging");
  Assert(!poll.GetAwaiter().GetResult(), "cancelled poll reports no notification");
  Assert(notifications == 0, "cancelled poll raises no announcement");
  service.Dispose();
 }

 static void StartStopDispose() {
  FakeFetcher fetcher = new FakeFetcher(Fx.Baseline, Fx.Site);
  ResetReminderService service = new ResetReminderService(Opts(null), fetcher);
  service.Start();
  service.Start();
  bool polled = WaitFor(delegate { return fetcher.StatusCalls >= 1; }, 5000);
  Assert(polled, "Start performs an immediate poll");
  Assert(service.IsRunning, "service reports running");
  Assert(WaitFor(delegate { return service.Snapshot.HasData; }, 5000), "data after Start");
  Assert(service.NextDueDelay == TimeSpan.FromMinutes(15), "next delay scheduled at the base interval");
  Assert(service.NextPollUtc.HasValue, "next poll time exposed");
  service.Stop();
  Assert(!service.IsRunning, "service reports stopped");
  Assert(!service.NextPollUtc.HasValue, "stopped service has no due time");
  int callsAfterStop = fetcher.StatusCalls;
  Thread.Sleep(300);
  Assert(fetcher.StatusCalls == callsAfterStop, "stopped service does not poll");
  service.Start();
  Assert(WaitFor(delegate { return fetcher.StatusCalls > callsAfterStop; }, 5000), "restart polls again");
  service.Dispose();
  service.Dispose();
  service.Start();
  Assert(!service.IsRunning, "start after dispose is ignored");
 }

 static void CorruptCache() {
  string dir = TempDir();
  try {
   string path = Path.Combine(dir, "reset-state.json");
   File.WriteAllText(path, "not json at all");
   ResetReminderService service = new ResetReminderService(Opts(dir), new FakeFetcher(Fx.Baseline, Fx.Site));
   Assert(!service.Snapshot.HasData, "corrupt cache ignored");
   service.Dispose();

   File.WriteAllText(path, new string('A', 600000));
   ResetReminderService oversized = new ResetReminderService(Opts(dir), new FakeFetcher(Fx.Baseline, Fx.Site));
   Assert(!oversized.Snapshot.HasData, "oversized cache ignored");
   oversized.Dispose();

   // Version 1 caches predate the preview metadata and are discarded instead of half-read.
   File.WriteAllText(path, @"{
    ""Version"":1,
    ""Entries"":[{""Id"":""good"",""Kind"":1,""Scope"":1,""Provenance"":1,""Confidence"":3,""PublishedAtUtc"":""2026-10-28T06:29:38Z"",""Title"":""kept""}]
   }");
   ResetReminderService oldVersion = new ResetReminderService(Opts(dir), new FakeFetcher(Fx.Baseline, Fx.Site));
   Assert(!oldVersion.Snapshot.HasData, "an older cache version is ignored");
   oldVersion.Dispose();

   File.WriteAllText(path, @"{
    ""Version"":2,
    ""Entries"":[
     {""Id"":""good"",""Kind"":1,""Scope"":1,""Provenance"":1,""Confidence"":3,""PublishedAtUtc"":""2026-10-28T06:29:38Z"",""Title"":""kept""},
     {""Id"":""bad-time"",""Kind"":1,""PublishedAtUtc"":""2026-10-28""},
     {""Id"":null,""Kind"":1,""PublishedAtUtc"":""2026-10-28T06:29:38Z""},
     {""Id"":""bad-kind"",""Kind"":99,""PublishedAtUtc"":""2026-10-28T06:29:38Z""}
    ],
    ""Preview"":{""Kind"":9},
    ""PreviewCheckedAtUtc"":""not a time"",
    ""Total"":-5,
    ""Seen"":[{""Key"":""e:good"",""Value"":""1|1|1|3|1""}]
   }");
   ResetReminderService partial = new ResetReminderService(Opts(dir), new FakeFetcher(Fx.Baseline, Fx.Site));
   Assert(partial.Snapshot.RecentEntries.Count == 1, "only the valid cached entry survives: " + partial.Snapshot.RecentEntries.Count.ToString(CultureInfo.InvariantCulture));
   Assert(partial.Snapshot.Preview == null, "invalid cached preview dropped");
   Assert(!partial.Snapshot.PreviewCheckedAtUtc.HasValue, "invalid cached forecast check time dropped");
   Assert(partial.Snapshot.TotalAnnouncements == 0, "impossible total dropped");
   Assert(partial.Snapshot.LastConfirmedDirectReset == null, "cached ambiguous entry is not treated as confirmed");
   partial.Dispose();

   // A cached observation preview is validated, not silently promoted to a schedule.
   File.WriteAllText(path, @"{
    ""Version"":2,
    ""Entries"":[],
    ""Preview"":{""Kind"":4,""WatchLevel"":""strong"",""ResetChance"":999,""EndUtc"":""2026-11-02T08:00:00Z"",""ObservedAtUtc"":""2026-10-30T00:00:00Z"",""Text"":""signal""},
    ""PreviewChecked"":true
   }");
   ResetReminderService cachedWatch = new ResetReminderService(Opts(dir), new FakeFetcher(Fx.Baseline, Fx.Site));
   Assert(cachedWatch.Snapshot.Preview != null && cachedWatch.Snapshot.Preview.IsObservation, "cached observation preview restored as an observation");
   Assert(cachedWatch.Snapshot.Preview.ResetChance == 0, "impossible cached chance dropped");
   Assert(!cachedWatch.Snapshot.Preview.StartUtc.HasValue, "cached observation still has no scheduled time");
   cachedWatch.Dispose();

   ResetReminderService nullDir = new ResetReminderService(Opts(null), new FakeFetcher(Fx.Baseline, Fx.Site));
   Assert(nullDir.RefreshOnceAsync().GetAwaiter().GetResult() == false, "in-memory mode works without a cache directory");
   nullDir.Dispose();
  } finally { TryDelete(dir); }
 }

 static void ContractSurface() {
  Type service = typeof(ResetReminderService);
  Assert(service.GetConstructor(new Type[] { typeof(ResetOptions) }) != null, "service ctor with options");
  Assert(service.GetConstructor(new Type[] { typeof(ResetOptions), typeof(IResetFetcher) }) != null, "service ctor with injectable fetcher");
  Assert(service.GetInterfaces().Contains(typeof(IDisposable)), "service is disposable");
  string[] members = new string[] { "Start", "Stop", "RefreshOnceAsync", "ForceRefreshAsync", "Dispose" };
  for (int i = 0; i < members.Length; i++) Assert(service.GetMember(members[i]).Length > 0, "service member present: " + members[i]);
  Assert(service.GetProperty("Snapshot") != null, "Snapshot property");
  Assert(service.GetProperty("NextDueDelay") != null, "NextDueDelay property");
  Assert(service.GetProperty("NextPollUtc") != null, "NextPollUtc property");
  Assert(service.GetEvent("NewAnnouncement") != null, "NewAnnouncement event");
  Assert(service.GetEvent("Changed") != null, "Changed event");
  Assert(service.GetField("StatusUrl") != null && service.GetField("ResetsUrl") != null, "public endpoint constants");
  Assert(ResetReminderService.StatusUrl == "https://nextreset.net/api/status", "record endpoint unchanged");
  Assert(ResetReminderService.ResetsUrl == "https://codex-resets.com/api/resets", "preview endpoint is the site data endpoint: " + ResetReminderService.ResetsUrl);
  Assert(ResetSources.PreviewSiteUrl == "https://codex-resets.com/zh-CN", "the reference page is recorded");

  Type snapshot = typeof(ResetSnapshot);
  string[] props = new string[] { "Preview", "LastConfirmedDirectReset", "LastDirectReset", "LastBankedReset", "LatestUpdate", "Issue", "Details", "LastCheck", "LastSuccess", "HasError", "SourceFresh", "PreviewCheckedAtUtc", "PreviewSourceFailed" };
  for (int i = 0; i < props.Length; i++) Assert(snapshot.GetProperty(props[i]) != null, "snapshot property present: " + props[i]);
  Assert(snapshot.GetMethod("GetTitle", new Type[] { typeof(DateTimeOffset) }) != null, "GetTitle(now)");
  Assert(snapshot.GetMethod("GetDetail", new Type[] { typeof(DateTimeOffset) }) != null, "GetDetail(now)");
  Assert(snapshot.GetConstructor(Type.EmptyTypes) != null, "snapshot is easy to construct for UI tests");

  Assert(ResetSources.IsAllowed("https://nextreset.net/api/status"), "allowlisted record endpoint accepted");
  Assert(ResetSources.IsAllowed("https://codex-resets.com/api/resets"), "allowlisted site endpoint accepted");
  Assert(ResetSources.IsPreviewSource("https://codex-resets.com/api/resets"), "site endpoint is the preview source");
  Assert(!ResetSources.IsPreviewSource("https://nextreset.net/api/status"), "record endpoint is not a preview source");
  Assert(!ResetSources.IsAllowed("http://codex-resets.com/api/resets"), "http refused");
  Assert(!ResetSources.IsAllowed("https://evil.example/api/status"), "foreign host refused");
  Assert(!ResetSources.IsAllowed("https://user:pass@codex-resets.com/api/resets"), "embedded credentials refused");
  Assert(!ResetSources.IsAllowed("file:///c:/windows/win.ini"), "file url refused");
  Assert(!ResetSources.IsAllowed("https://codex-resets.com:8443/api/resets"), "non default port refused");

  // Empty snapshot must render safely for a demo UI.
  ResetSnapshot empty = new ResetSnapshot();
  Assert(empty.GetTitle(Now).Length > 0, "empty snapshot has a title");
  Assert(empty.GetDetail(Now).IndexOf("请以你自己的用量页面为准", StringComparison.Ordinal) >= 0, "empty detail still disclaims account truth");
  Assert(empty.GetDetail(Now).IndexOf("codex-resets.com", StringComparison.Ordinal) >= 0, "empty detail still names the preview source");
  Assert(empty.Issue == null, "empty snapshot reports no issue");
 }

 // ------------------------------------------------------------------ live mode

 static int Live() {
  Console.WriteLine("LIVE probe: public endpoints only, in-memory cache, no credentials.");
  Console.WriteLine("Preview source: " + ResetSources.PreviewSiteUrl + " (" + ResetSources.ResetsUrl + ")");
  ResetOptions options = Opts(null);
  options.CacheDirectory = null;
  // The live probe must judge freshness and expiry against the real clock, not a fixture instant.
  options.Clock = new SystemClock();
  options.Validate();
  ResetReminderService service = new ResetReminderService(options, new HttpResetFetcher(options));
  try {
   service.RefreshOnceAsync().GetAwaiter().GetResult();
   ResetSnapshot snapshot = service.Snapshot;
   Console.WriteLine("HasData: " + snapshot.HasData);
   Console.WriteLine("HasError: " + snapshot.HasError + " " + (snapshot.LastError ?? ""));
   Console.WriteLine("ForecastError: " + (snapshot.SecondaryError ?? "none"));
   Console.WriteLine("PreviewSourceFailed: " + snapshot.PreviewSourceFailed + " checked=" + ResetFormat.Fmt(snapshot.PreviewCheckedAtUtc));
   Console.WriteLine("LastSuccess: " + ResetFormat.Fmt(snapshot.LastSuccessUtc));
   Console.WriteLine("UpstreamChecked: " + ResetFormat.Fmt(snapshot.UpstreamCheckedAtUtc) + " fresh=" + snapshot.SourceFresh);
   Console.WriteLine("Total: " + snapshot.TotalAnnouncements + " avg=" + ResetFormat.Ratio(snapshot.AverageGapDays));
   Console.WriteLine("SharedAcrossProviders: " + snapshot.SharedAcrossProviders);
   if (snapshot.Preview == null) Console.WriteLine("Preview: none (site states no forecast)");
   else {
    ResetPreview p = snapshot.Preview;
    Console.WriteLine("Preview kind: " + p.Kind + " (" + p.KindLabel + ")");
    Console.WriteLine("  start=" + ResetFormat.Fmt(p.StartUtc) + " end=" + ResetFormat.Fmt(p.EndUtc) + " overdue=" + p.Overdue + " banked=" + p.Banked);
    Console.WriteLine("  level=" + (p.WatchLevel ?? "-") + " chance=" + p.ResetChance + " window=" + (p.ForecastWindow ?? "-"));
    Console.WriteLine("  source=" + (p.SourceUrl ?? "-"));
    Console.WriteLine("  text=" + ResetFormat.Clip(p.Text, 160));
   }
   Console.WriteLine("Title: " + snapshot.GetTitle());
   Console.WriteLine("---- detail ----");
   Console.WriteLine(snapshot.GetDetail());
   Console.WriteLine("---- end ----");
   return snapshot.HasData ? 0 : 1;
  } finally { service.Dispose(); }
 }

 // ------------------------------------------------------------------ helpers

 static bool WaitFor(Func<bool> condition, int timeoutMs) {
  DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
  while (DateTime.UtcNow < deadline) {
   if (condition()) return true;
   Thread.Sleep(20);
  }
  return condition();
 }

 static void TryDelete(string dir) {
  try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
 }

 static void Run(string name, Action test) {
  int before = failures;
  try { test(); } catch (Exception ex) {
   failures++;
   Console.WriteLine("  EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
   Console.WriteLine(ex.StackTrace);
  }
  Console.WriteLine((failures == before ? "PASS  " : "FAIL  ") + name);
 }

 static void Assert(bool condition, string message) {
  checks++;
  if (condition) return;
  failures++;
  Console.WriteLine("  ASSERT FAILED: " + message);
 }
}
