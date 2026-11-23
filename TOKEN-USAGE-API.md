# Token 用量统计：API 依据、口径与验证限制

本文档记录 `TokenUsage.cs` / `PetController.Tokens` / `RefreshTokensAsync` 的数据来源与边界。
核实对象：公开仓库 [Wei-Shaw/sub2api](https://github.com/Wei-Shaw/sub2api)（`main`，tree `25608d216bb7be04e4a646830cb065cd09b7d7e9`）。
本次核实只读公开源码与文档，未对任何真实站点发送请求，也未使用、打印任何 API Key。

## 1. 对外契约（UI 只读，顶层字段未改）

```csharp
class TokenUsageSnapshot {
  bool IsAvailable; string Error; string Range;      // Range: all / 30d / 7d / 24h
  long? TotalTokens; long? TodayTokens;              // 未知一律为 null，绝不用 0 冒充
  DateTimeOffset? UpdatedAt; List<TokenUsagePoint> Points;
  // 扩展字段（不改变上面的既定契约）
  string Source, Granularity, Timezone;              // Granularity: day / hour；Timezone 恒为 UTC
  bool IsComplete, IsPartial, IsDemo, HistoryClipped;
  DateTime? RangeStart, RangeEnd, CoverageStart, CoverageEnd;
  DateTime? AnchorHour;                              // 仅 24h：窗口末端锚定的 UTC 当前整点
  int OutOfWindowBuckets;                            // 被排除的越界桶数（时区错位/站点异常）
  int AccountsQueried, AccountsSucceeded, AccountsFailed, UnreadableRows, MismatchRows;
}
class TokenUsagePoint { DateTime Day; long Tokens; }

PetController.Tokens { get; private set; }
Task PetController.RefreshTokensAsync(string range)   // all / 30d / 7d / 24h
```

- `TotalTokens` 恒等于 `Points` 之和（同一次查询、同一批桶），"汇总"与"柱图"不会各说各话。
- `IsAvailable=false` ⇒ `TotalTokens`/`TodayTokens` 均为 `null`、`Points` 为空。
- 查询成功但服务端在某日/某小时没有记录 = 该桶为 0（站点按 `created_at` 区间聚合，无行即无用量）；请求失败、字段缺失、行无法解析 = 未知（`null`，或从合计中排除并计入 `UnreadableRows`，绝不静默当 0）。

## 2. 采用的接口（源码级核实）

`GET /api/v1/admin/dashboard/trend`

| 项目 | 依据 |
| --- | --- |
| 路由注册 | `backend/internal/server/routes/admin.go:289` `dashboard.GET("/trend", h.Admin.Dashboard.GetUsageTrend)` |
| 处理函数 | `backend/internal/handler/admin/dashboard_handler.go:205` `GetUsageTrend` |
| 查询参数 | `start_date`、`end_date`（`YYYY-MM-DD`，含末日）、`granularity=day\|hour`、`account_id`、`timezone`、`user_id`、`api_key_id`、`model`、`group_id`、`request_type`、`stream`、`billing_type`、`native_compaction_v2`、`upstream_model_mismatch` |
| 时间范围解析 | 同文件 `parseTimeRange`：`start_date` 缺省为 7 天前，`end_date` 缺省为今天，上边界取次日 00:00（`created_at < end`） |
| 响应 | `{"code":0,"data":{"trend":[...],"start_date":"…","end_date":"…","granularity":"day"}}` |
| 时间点字段 | `usagestats.TrendDataPoint`（`backend/internal/pkg/usagestats/usage_log_types.go:83`）：`date, requests, input_tokens, output_tokens, cache_creation_tokens, cache_read_tokens, total_tokens, cost, actual_cost` |
| 聚合口径 | `backend/internal/repository/usage_log_repo_trend.go` `getUsageTrendWithFilters`：`total_tokens = SUM(input_tokens+output_tokens+cache_creation_tokens+cache_read_tokens)`；`WHERE created_at >= $1 AND created_at < $2`；`account_id > 0` 时追加 `AND account_id = $n`；`GROUP BY date ORDER BY date ASC` |
| 标签格式 | `dateFormatWhitelist`：`day → YYYY-MM-DD`、`hour → YYYY-MM-DD HH24:00`（`TO_CHAR(created_at, …)`） |
| 认证 | 管理端分组，沿用现有 `x-api-key` 管理 Key（与既有额度查询同一凭据） |

选择它的原因：只有它同时满足"账号过滤 + 任意起止日 + 日/小时桶 + Token 明细分量"，可一次性同时产出**合计**与**柱图**。

## 3. 已核实但明确不采用的接口

1. `GET /api/v1/admin/usage/stats`（`backend/internal/handler/admin/usage_handler.go:221`）
   支持 `account_id` 与 `period=today|week|month`（缺省 `today`）或 `start_date`+`end_date`，返回 `usagestats.UsageStats{total_tokens,…}`。
   不采用原因：`period` 无 `all`；`week` 是"now-7 天"滚动、`month` 是"now-1 月"，无法表达 24h；日期粒度无法表达滚动 24 小时；且它是另一条聚合路径，与柱图混用会出现"汇总≠图表"。
2. `GET /api/v1/admin/accounts/:id/stats`（`backend/internal/handler/admin/account_handler.go:1715`）
   只接受 `days`（1..90，服务端时区），返回 `history[]` + `summary`。
   不采用原因：上限 90 天，无法表达 `all`；也不支持 24h。
3. `account_id=0` / 省略 `account_id` 表示**不按账号过滤**（站点全量），会把未监测账号算进来，因此始终按"已启用监测账号"逐个查询后自行汇总。
4. 不读取本机 Codex/CLI 日志，不用额度百分比反推 Token 数；站点不提供统计接口时就是不可用，不做替代估算。

## 4. 时间口径：UTC 查询边界 + 固定整点锚点 + 站点数据库会话时区的桶标签

- 请求显式带 `timezone=UTC`。`timezone` 参数由 `timezone.ParseInUserLocation` 用 Go `time.LoadLocation` 解析（`backend/internal/pkg/timezone/timezone.go`），只接受 IANA 名（`UTC`、`Asia/Shanghai`…）或空，**不接受 Windows 时区名**，所以不使用 `China Standard Time` 这类本机 ID。
- "今天""近 24 小时""30 天窗口"一律按 UTC 计算；`Snapshot.Timezone` 恒为 `"UTC"`，`Source` 文本也写明 UTC 口径。
- 区间语义：`7d` = `today-6 … today`；`30d` = `today-29 … today`。
- **24h 锚定当前整点**：`TokenRanges.Plan` 接收完整 UTC 时刻（`TokenClock().UtcDateTime`，不是 `.Date`），窗口 = `NowHour-23h … NowHour`（`NowHour` = 当前 UTC 整点，写入 `Snapshot.AnchorHour`）。查询仍请求 `today-1 … today` 的小时桶，但展示与合计只取锚定的 24 个整点桶：
  - 早于 `NowHour-23h` 的桶（查询覆盖两天带来的）按设计裁剪，不计入异常；
  - 晚于 `NowHour` 的桶（未来桶，通常是站点桶标签时区与 UTC 不一致造成）计入 `OutOfWindowBuckets` 并标为部分统计；
  - **空 trend 也固定输出 24 个零桶**，柱图不会因为没有用量而变空或把窗口拖回昨天的最后一条数据。
- 今日 = 同一序列中 `Day.Date == 今日(UTC)` 的桶之和（24h 即今日 00:00 至锚点整点）。
- `all`：站点没有 "all" 预设（`period` 缺省是 today），因此用显式下界 `2020-01-01` 起算，并在快照中暴露 `RangeStart`、`CoverageStart`，同时**不宣称完整历史**：`IsComplete=false`，`Error` 写明"从 2020-01-01（UTC）起算，无法确认站点更早是否还有记录"；若最早桶正好落在下界，额外置 `HistoryClipped=true` 并提示可能被截断。
- **时区限制（不做过推断）**：`date` 标签由 `TO_CHAR(created_at, 'YYYY-MM-DD' / 'YYYY-MM-DD HH24:00')` 生成，`created_at` 是 `timestamptz`，所以标签跟随**数据库会话时区**（容器化部署通常为 UTC），而查询边界是 UTC 整日。接口没有任何字段能暴露该会话时区，因此：
  - 若 DB 会话时区不是 UTC，按日期过滤时**首尾桶可能被切边**，此时合计会偏小（而不是"绝对准确"），日/小时桶标签含义也与 UTC 自然日不同；
  - 24h 依赖"桶标签与查询边界同一时区"这一前提，该前提**无法验证**；错位时多出/缺失的桶会被 `OutOfWindowBuckets` 计入并标为部分统计，但错位本身不会被自动纠正；
  - 本客户端不猜测、不推断站点时区，只如实标注 `Source`（"UTC 日界；桶标签为站点数据库会话时区"）并把异常桶标为部分统计。

## 5. 汇总、去重与缓存（输入项都写清楚）

- **账号范围**：只取 `PetConfig.ResolveAccounts`（已启用的监测账号），停用账号、站点全量、其他客户端账号都不参与。每个账号一次 `trend` 请求，`account_id` 逐个传入。
- **合并去重**：同一账号内若出现相同 `Day` 的行则相加；跨账号按 `Day` 相加。日桶固定输出 `StartDate … EndDate`（`all` 为最早数据点 … 今日），小时桶固定输出锚定的 24 个整点桶，缺失即 0。
- **越界桶**：日桶超出 `[StartDate, EndDate]`、小时桶晚于 `AnchorHour` 或早于查询起始日，一律排除并计入 `OutOfWindowBuckets`（→ 部分统计）；小时桶仅"早于 `NowHour-23h`"属设计内裁剪，不计异常。
- **客户端缓存**：不做结果缓存。`Tokens` 只在显式调用 `RefreshTokensAsync` 时改变；切换范围/配置后重新查询，避免把旧范围数字当作新范围展示。
- **客户端去重（单飞）**：`SemaphoreSlim(1,1)` + `WaitAsync(0)`，同一时刻只有一轮请求；重入调用立即返回且不改变现有快照（`Tokens.Range` 始终是快照自身的范围）。
- **失败退避**：整轮失败按次数退避（5/10/20/40 秒），冷却期内的重复调用不发请求；成功或有账号成功即清零。
- **服务端缓存**：`/admin/dashboard/trend` 自带快照缓存并用 `X-Snapshot-Cache` 标记命中；`/admin/usage/stats` 用 `X-Usage-Stats-Cache` 并能识别 `nocache`。本客户端不读取、不依赖这些头，也不传 `nocache`（避免每次刷新都强制回源打库）。
- **不重入/不串站**：刷新期间若保存了新配置，`revision` 变化会让旧响应被丢弃（含站点地址、凭据、账号列表的变化）。异常路径同样使用**最初捕获的 `version`** 提交，因此切站后旧请求以失败收尾也不会覆盖新配置的快照。

## 6. 请求安全边界

- 只发 `GET`（测试断言所有请求都是 GET，且只访问 `/api/v1/admin/dashboard/trend`）。
- 复用既有 `Sub2Client`：继承系统证书校验、`AllowAutoRedirect=false`（3xx 直接失败，避免 Key 被重定向带走）、`x-api-key` 头、20s 请求/读取超时、2MB 响应上限、站点地址规范化（仅根地址或 `/api/v1`）。
- 账号数上限 `TokenRanges.MaxAccounts = 40`：超过则明确报"监测账号过多"并**不发请求**。
- 整轮总时限：`min(120, 20×账号数+20)` 秒（`TokenTimeoutSeconds` 仅测试注入），超时后未返回的账号计为失败，快照标为部分/不可用，不会无限挂起；账号之间保留 150ms 间隔。
- 未配置 Key、账号全部停用、范围非法、演示模式：都不联网。
- 演示（`--demo` 隔离进程）内的 Token 数据全部虚构，`IsDemo=true`、`IsComplete=false`、`Source`/`Error` 都标注"演示数据 · 虚构"；24h 演示同样锚定当前 UTC 整点。

## 7. 完整性与"未知不是 0"的判定

| 情形 | 表现 |
| --- | --- |
| 全部账号成功、行全部可解析、桶全在窗口内、范围可验证 | `IsAvailable=true`、`IsComplete=true`、`Error=null` |
| 查询成功但窗口内无任何记录 | `TotalTokens=0`、`TodayTokens=0`、`IsComplete=true`（已知的 0，不是未知）；24h 仍给 24 个零桶 |
| 部分账号失败 | `IsAvailable=true`、`IsPartial=true`、`IsComplete=false`，`TotalTokens` 只含成功账号，`Error` 以"部分统计："开头并列出失败账号与失败数 |
| 有行无法解析 | 该行排除、`UnreadableRows` 计数、`IsPartial=true`，`Error` 说明"已排除（不计为 0）" |
| `total_tokens` 与四个分量不一致 | 采用服务端 `total_tokens`，`MismatchRows` 计数、`IsPartial=true`、`Error` 明确写"数据异常"（不静默改数，也不冒充完整） |
| 桶落在请求窗口之外 / 未来桶 | 排除出合计，`OutOfWindowBuckets` 计数、`IsPartial=true`、`Error` 说明可能是桶标签时区与 UTC 不一致 |
| 全部账号失败 / 非 JSON / 缺 `trend` / 认证失败 / 404 | `IsAvailable=false`、数字为 `null`、`Points` 为空，`Error` 说明原因（404 明确写"站点未提供 Token 统计接口，该版本无法统计；不会改用本机日志或额度推算代替"） |
| `all` 范围 | 数字可用，但 `IsComplete=false` 且 `Error` 说明下界与不可验证的更早历史 |

## 8. 验证与限制

已执行（本地、离线模拟）：

- `TokenUsageTests.cs`：**124 项断言全部通过**。用 loopback `HttpListener` 模拟站点，覆盖：范围/日期窗口（UTC 边界与 `timezone=UTC`）、GET-only 与 Key、启用账号过滤（停用账号零请求）、同日跨账号合并、日桶零填充、缺失/异常字段、行内数字不一致、单账号与全账号失败、非 JSON、缺 `trend`、
  **24h 锚定当前 UTC 整点**（锚点来自时钟而非数据）、陈旧桶不拖回窗口、稀疏小时、只有昨天旧小时、空 trend 固定 24 个零桶、未来桶标为部分统计、
  单飞防重入、失败退避、配置 revision 期间旧响应（成功与失败两条路径）不得覆盖新快照、40 账号上限零请求、整轮总时限、无 Key 与非法范围零请求、演示虚构数据、`TotalTokens == ΣPoints`。
- 回归：`UsageTests`（66 项）与 `Tests`（113 项）在加入 `TokenUsage.cs` 后仍全部通过，说明既有额度/使用中/配置行为未被破坏。
- 编译：`Core.cs + TokenUsage.cs + UsageSessions.cs + TokenUsageTests.cs` 以 `csc`（.NET Framework 4）编译无错误，符合 `build.ps1` 中既有的 `TokenUsage.cs` / `TokenUsageTests.cs` 引用。

限制（未验证项，交付时需主 agent/用户知晓）：

1. 未对真实站点执行任何请求（无真实 Key、不做生产 GET），真实字段值、老版本站点 404 行为只按源码推断，没有线上证据。
2. 数据库会话时区无法从接口探测：日/小时桶标签可能与该部署的 UTC 自然日不同；按日期过滤时首尾桶可能被切边，此时**合计会偏小**，不是"绝对准确"。错位多出的桶会被 `OutOfWindowBuckets` 报为部分统计，但本客户端不做时区推断与纠正。
3. 24h 依赖"桶标签时区与查询边界一致"的前提，该前提无法验证；若站点 DB 会话时区为 UTC+8，锚定的 24 个标签桶可能混合陈旧的 8 个小时（合计随之偏差），这一限制本节与第 4 节均已写明，未用推断掩盖。
4. `all` 的下界是客户端约定（2020-01-01），站点不提供"最早记录"接口，因此无法证明历史完整；已被 `IsComplete=false` + `Error` 显式暴露。
5. `usage_logs` 若被站点清理任务裁剪，早于保留期的日子会显示为"无记录（0）"而不是"未知"；本客户端无法区分"没用量"和"已被裁剪"。
6. 24h 是"当前整点往前 24 个整点桶"，不等于严格的 `now-24h` 滑动窗口（锚点整点内已发生但未成桶的部分不在合计内）。
7. 未做 UI 层验证（柱图渲染、范围切换交互、`IsPartial`/`AnchorHour` 的展示由 UI 负责人按 `Tokens` 契约实现）。
