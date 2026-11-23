# 小龙娘桌宠：换机与新会话维护交接

> 当前源码版本：**v7.7.7 Active Sampling / EXE 7.7.7.0**，仅修改客户端。
> 当前站点网页的主动刷新使用 `GET /admin/accounts/:id/usage?source=active&force=true`，此前桌宠缺少这两个参数。已在真实站点验证 `source=active` 与新的采样时间。
> `PetConfig.ActiveQuotaSampling` 默认开启，旧配置自动开启；`ActiveQuotaSampler` 在 `Core.cs` 内实现每账号/认证范围请求合并、60 秒间隔和失败退避。`PetController` 定时轮询、手动刷新、使用边界走统一入口；活动列表仍是轻量只读查询。
> 新增 `ActiveSamplingTests.cs`。主动失败可读缓存时保留诊断并设置 `SamplingWarning`；旧采样或警告回退不用于新的阈值提醒与消费估算。磁贴去掉常驻旧采样文字及橙色大数值，以小钟和悬停说明标记；气泡用轻量提示点。设置可关闭主动采样。
> 全套构建通过 **2,566 项检查**，发布 EXE 隔离启动成功；真实站点 5 账号主动采样取得新时间，4 个 GPT 双周期额度均显示，实际 WPF 渲染已检查。构建/打包使用 `-ReleaseDirectory release-v7.7.7`，日志 `build-check-v7.7.7.log`，发布目录 `dist-v7.7.7-Active-Sampling`。当前说明以 `README.md` 顶部为准。

> 历史版本：**v7.7.6 Multi Account Quota / EXE 7.7.6.0**，仅修改客户端。
> 本轮真实站点检测显示 4 个 GPT 账号均有双周期额度，旧界面因采样超过 20 分钟将磁贴清空。新增 `QuotaPresentation` 显示层，将成功返回的旧采样作为有标记的参考值显示；`DashboardQuotaVisuals.cs` 增加“旧采样”徽标、警示色和采样时间提示，`SpeechBubble.cs` 同步标记参考采样。`UsageSessionTracker` 严格边界与消耗估算、旧采样阈值提醒抑制逻辑保持不变。
> 新增 `QuotaSnapshotUITests.cs`，覆盖 5 账号独立刷新、旧采样显示、失效/缺失/停用隔离和时间变化。全套回归分阶段通过 **2,547 项检查**，发布 EXE 隔离启动成功。真实站点 5 账号取数和实际磁贴渲染已验证；Gemini 只返回 5h、不提供周额度，界面明确说明而不伪造。
> 构建与打包使用 `-ReleaseDirectory release-v7.7.6`，日志 `build-check-v7.7.6.log`，发布目录 `dist-v7.7.6-Multi-Account-Quota`。升级继续沿用本机登录会话与账号配置，不主动停止旧进程、不修改启动项。
> 下方 v7.7.5 及 v7.7.3 交接为历史信息；当前说明以 `README.md` 顶部为准。

> 历史版本：**v7.7.5 Admin Login / EXE 7.7.5.0**，仅修改客户端。
> 实际站点只读检测确认：账号列表和详情 200，无周期额度字段；额度接口 403。用户确认管理员网页能看到额度。因此新增管理员登录认证，以独立 `Authorization: Bearer` 查询账号额度，登录请求和额度请求不混入受限 `x-api-key`。
> 新增 `AdminSession.cs`（登录、两步验证、网页会话验证、自动续期与站点绑定）、`DashboardLogin.cs`（设置页登录模式）、`AdminSessionTests.cs`、`AdminLoginUITests.cs`。登录密码不持久保存；令牌沿用 DPAPI 加密的凭据文件。并发刷新合并，延迟刷新不能重新创建已清除的凭据或覆盖不同登录会话。
> 构建与打包使用 `-ReleaseDirectory release-v7.7.5`，避免覆盖运行中的旧版本。完整构建通过 **2,495 项检查**，发布 EXE 隔离启动成功；登录界面模拟渲染已检查。日志 `build-check-v7.7.5.log`，发布目录 `dist-v7.7.5-Admin-Login`。用户需在新版设置中完成一次管理员登录或验证网页登录会话；尚未使用真实管理员登录凭据做额度实测。
> v7.7.4 的受限 Key 查询与 403/404 回退逻辑保留。原版 Key 连接方式可选。当前操作说明以 `README.md` 顶部为准。
> **下文为 v7.7.3 的历史换机交接**，旧版本、ZIP 哈希与旧测试次数仅适用于历史归档。

> 核对日期：2026-11-12。当前应用基线：**v7.7.3 Timing Sliders / EXE 7.7.3.0**。
> 本文取代旧版 PROJECT-HANDOVER.md 中互相冲突的“当前版本”说明。当前工作是文档交接，未修改应用代码、重新构建、调用真实账号接口、读取真实凭据或修改启动项。
> 本文中的相对路径均相对于**桌宠源码根目录**，不是 Lexora Space 根目录。迁移后以新设备实际路径为准。

## 1. 先看这几条

- 这是独立 Windows 桌面程序：**C#、纯代码 WPF、.NET Framework 4.8**。Lexora 是开发时使用的助手环境，桌宠运行不依赖 Lexora，也不是 Lexora 插件。
- 唯一开发主线在旧设备的 `D:\EXE\LEX File\桌宠\workspace\quota-pet-v7`。目录名 v7 不代表程序停留在 v7.0。
- 换机后继续维护，至少带走 **Source ZIP + 本交接文件**。只带 EXE 或 Windows ZIP 无法继续完整源码维护。
- 原 ZIP 内的交接文档仍是旧内容。**本次没有重打包 ZIP**；解压后用本文件替换源码根目录的 `PROJECT-HANDOVER.md`，再开始新会话。
- 配置与凭据不在源码包中。真实数据在 `%LOCALAPPDATA%\LittleDragonQuotaPet`；Key 受 Windows DPAPI CurrentUser 保护，换设备/换 Windows 用户后应重新输入，不能把复制 `credential.bin` 当作可用的换机方案。
- 本次核对确认源码、release EXE 与打包脚本都指向 7.7.3；现存构建日志记录 **2,428 项断言通过及发布 EXE 隔离启动成功**。这是现存日志证据，不是本次重新执行测试的结果。

## 2. 项目用途与当前成品

“小龙娘额度桌宠”将透明动画角色与 Sub2API 多账号额度监测结合，提供账号剩余额度、使用开始/结束提醒、Token 统计和第三方重置观察信息。角色可拖动、跟随视线、播放手动/随机动作，并通过托盘常驻。

当前应保留的产品行为：

1. **账号磁贴网格**：每账号一格、原顺序、全部同时展示；5 小时和周额度分别显示剩余百分比、直线进度条与重置倒计时。不要无意恢复旧版账号下拉切换、圆环、滚动状态列表。
2. **Token 独立磁贴**：全部/30 天/7 天/24 小时范围，柱图、合计与今日统计；Token 统计不属于某一账号的额度百分比。
3. **填满末行的布局**：账号不隐藏、不替换；Token 可跨列扩宽。有余位时出现独立重置预告卡，Token 始终在预告左边。常规三列布局中，4 账号末行为“账号 + Token + 预告”，3 账号末行为“双列 Token + 预告”。没有独立预告位置时，仍可从 Token 的重置页签查看。
4. **设置页**：浅紫圆角主题，侧边四分类——连接与安全、账号管理、外观与行为、提醒与启动。四页共享编辑值，切页不丢失，保存统一生效；自启动操作是立即执行的独立动作。
5. **滑杆与输入双向同步**：角色大小 100–400；刷新间隔 60–3600 秒；面板自动收起为 0（关闭）或 5–3600 秒。自动收起滑杆跳过无效的 1–4 秒，支持键盘；取消不改变这些未保存配置。
6. **紧凑使用提醒**：双磁贴与进度条，长名称省略并提供悬停详情；结束后 4 秒收起状态、10 秒隐藏。不要恢复已被回退的增高常显布局。
7. **统一二级界面**：设置、右键/托盘菜单、公告、确认框、输入菜单和通知卡片统一主题。密码框编辑菜单不提供复制/剪切。正常通知为自绘卡片，约 8 秒关闭。
8. **陪伴动作**：24 段 60fps 时间轴素材、视线缓动与睡眠等。随机动作默认开，间隔 45–100 秒且不连续重复；面板、设置、菜单、拖动、工作/睡眠、手动动作及减少动态效果等条件会阻止随机动作，恢复有缓冲，不靠随机动作延后自动入睡。右键开关只影响本次运行，设置页开关会保存。

源码默认值为：刷新 120 秒、自动收起 15 秒、角色大小 210、置顶开启、使用通知开启、随机动作开启。`PetConfig` 中仍有历史 HTTP 站点默认值；新设备应在设置中确认自己的实际站点，不能把它当作所有用户通用配置。

## 3. 带哪些文件去新设备

### 最省事：复制整个主工程

复制旧设备 `workspace\quota-pet-v7` 到新设备一个固定、可写目录，例如 `D:\Projects\LittleDragonQuotaPet`。保留根目录源码、脚本、素材、字体和说明文件。以后只把这个新目录作为开发主线。

完整复制会同时带上大体积 release、dist 与原始素材，便于保留历史证据但会有重复。若只想带维护所需内容，可采用下面的精简方式。

### 精简迁移清单

| 项目 | 是否需要 | 说明 |
| --- | --- | --- |
| `dist-v7.7.3-Timing-Sliders/LittleDragonQuotaPet-Source-v7.7.3-Timing-Sliders.zip` | 继续开发必需 | 源码、测试、构建/打包脚本、转换后 art、字体、图标及许可；可直接重建应用 |
| **本交接文件** | 必需 | ZIP 中旧交接文档需用它替换 |
| `dist-v7.7.3-Timing-Sliders/LittleDragonQuotaPet-Windows-v7.7.3-Timing-Sliders.zip` | 建议 | 不安装开发工具即可运行现成版本；完整解压，不能只取 EXE |
| `verification-v7.7.3/` | 建议 | 19 张现存界面截图，方便改版前后对比；默认不进 Source ZIP |
| `build-check-v7.7.3.log`、`package-check-v7.7.3.log` | 建议 | 旧设备验证依据；默认不进 Source ZIP |
| `asset-sources/` | 改美术时建议带 | 官方原动作 ZIP 和透明 idle 原帧；不进发布 ZIP，普通构建不依赖它 |
| `%LOCALAPPDATA%\LittleDragonQuotaPet` 中的用户数据 | 按需另行备份 | 账号配置、位置、提醒去重等；不应混进源码发布包 |

无需为普通桌宠开发迁移 Space 中的 `events/`、`session/`、`changes/`、网页缓存；它们不是桌宠构建依赖。`workspace/collaboration-repair` 与 `workspace/lexora-github-issue` 是独立 Lexora 问题资料，不属于桌宠源码。Space 根目录的空 `ResetTests.cs` 不是项目测试；真正测试在主工程内。

原始 Source ZIP 解压后可将顶层文件夹重命名为固定项目名，并把它设为新主线。此后不要在主线和 dist 内的打包副本之间来回修改。

### 现有 ZIP 的传输校验

以下是本次直接计算的 SHA-256，适用于**尚未重打包的现有归档**：

| 文件 | 字节数 | SHA-256 |
| --- | ---: | --- |
| `LittleDragonQuotaPet-Source-v7.7.3-Timing-Sliders.zip` | 554686642 | `7D27BCD0A0248BCFCE07D8FCFC827F0377AB18D7F22756912D5C90E13D75C3F9` |
| `LittleDragonQuotaPet-Windows-v7.7.3-Timing-Sliders.zip` | 554822174 | `6591AA8A8E2D04D000487DC61083345142F61FB561145C4449FF9FE9502C7EF4` |

可用 `Get-FileHash -Algorithm SHA256 -LiteralPath '<实际 ZIP 路径>'` 验证传输完整性。以后重打包会改变哈希，需重新记录，不能继续使用这组值。

## 4. 新设备首次接续步骤

1. 使用 Windows 10/11，安装或启用 .NET Framework 4.8。当前构建脚本查找 Windows 的 **Framework64** 编译器；先确认该路径可用，不把“已装现代 .NET SDK”当作满足条件。当前流程以 64 位 Windows 为基线。
2. 解压 Source ZIP 到固定可写目录；将本文件放到该目录，文件名为 `PROJECT-HANDOVER.md`。若复制了整个工程，则直接使用其中更新后的同名文件。
3. 先做离线演示：完整解压 Windows ZIP 后运行 `Preview.cmd`，或构建后运行 `release\LittleDragonQuotaPet.exe --preview`。预览使用虚构数据，不读真实账号、Key、位置或公告缓存，也不连接真实站点。
4. 若要保留旧设备配置，先退出相关设备上的桌宠，再单独备份用户数据目录。新设备尚未配置时，可迁入 `settings.json`；已有配置则先备份，避免覆盖。`position.json` 可选迁移，屏幕布局改变后可由程序重新定位；`alerts.json` 与 `reset-state.json` 可按需保留以延续提醒去重/缓存。
5. **Key 在新设备重新配置**：默认不迁入 `credential.bin`。正常启动程序，在设置中填写实际站点、管理员 API Key、账号 ID/昵称/启用状态。旧凭据绑定 Windows 用户加密上下文和站点，无法读取或站点不匹配会拒绝使用。不要在交接文档、日志、截图或对话里粘贴真实 Key。
6. 只在准备正式使用时正常启动 EXE，并验证账号、额度、Token 和提醒。`--preview` 不能保存真实账号设置；`--demo` 虽用虚构数据，却共用正式模式的互斥名称，离线并行检查优先使用 `--preview`。
7. 如需开机启动，在程序已放入固定位置后，通过设置显式启用或“更新自启动路径为当前程序”。复制文件不会迁移注册表启动项；移动 EXE 也不会自动更新它。
8. 记录新设备的源码根目录、运行 EXE 路径与 Windows/.NET 环境，再开启开发会话。源码主线、release 构建目录和用户实际运行目录可能是三个不同位置。

正式数据文件用途（这里只描述源码约定，本次未读取这些真实文件）：

| 文件 | 用途 |
| --- | --- |
| `settings.json` | 站点、账号 ID/昵称/启用状态、显示与提醒设置；不含明文 Key |
| `credential.bin` | DPAPI CurrentUser 加密的 Key 和绑定站点 |
| `position.json` | 显示器标识和归一化位置 |
| `alerts.json` | 额度阈值提醒去重 |
| `reset-state.json` | 第三方重置记录、预告及已见状态缓存 |

自启动注册表位置为 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `LittleDragonQuotaPet`，值为带引号的当前 EXE 路径及 `--startup`。无需手写注册表，优先使用设置界面。

## 5. 架构与代码入口

没有 `.sln/.csproj` 构建链；不需要 npm、Electron、React、浏览器、现代 dotnet SDK 或 Python UI。`build.ps1` 直接调用系统 Framework 的 `csc.exe`，C# 写法需兼容该编译器。Python/FFmpeg 仅用于可选素材重建。

| 文件 | 职责与修改入口 |
| --- | --- |
| `Program.cs` | STA 入口、版本号、单实例、`--preview`/`--smoke-test`/`--demo`/`--startup` |
| `Core.cs` | PetConfig、Store、DPAPI、StartupManager、Sub2Client、PetController、额度/活动采样、配置 revision |
| `PetUI.cs` | PetWindow、角色布局与拖动、托盘、主交互、渲染订阅、通知队列；SettingsWindow 的业务保存/凭据/列表逻辑 |
| `DashboardPanel.cs` | 账号磁贴集合、布局、复用、Token 跨列与独立预告卡位置 |
| `DashboardQuotaVisuals.cs` | 账号状态、剩余额度、进度条、重置倒计时与相关磁贴视觉 |
| `Dashboard.cs` | Token 卡片、图表、范围/页签、异步响应保护 |
| `DashboardMotion.cs` | 面板展开动画与清理；角色锚点不随展开移动 |
| `DashboardSettings.cs` | 设置四分类页、图标、角色大小与两种时间滑杆 |
| `DashboardStyles.cs` | PetChrome、公共主题、窗口外壳、菜单、开关、键盘焦点、确认框 |
| `DashboardToast.cs` | 自绘通知卡片及生命周期 |
| `TokenUsage.cs` | Token API、范围计划、桶解析合并、完整性、上限与失败处理 |
| `UsageSessions.cs` | 并发使用会话、边界采样、用量估算 |
| `SpeechBubble.cs` | 紧凑使用双磁贴、同源进度条、状态收起和隐藏 |
| `ResetReminder.cs` | 第三方记录/预告解析、合并、轮询、退避与缓存 |
| `ResetReminderUI.cs` | 重置观察站、提醒服务与 UI 连接 |
| `PetPlacement.cs` | 多屏工作区、DPI、角色/面板/气泡摆放及透明留白补偿 |
| `PetAnimation.cs` | QPA 帧包读取、后台预解码、缓冲与压缩缓存、混合过渡 |
| `PetMotion.cs` / `PetArt.cs` | 动作调度、视线、随机动作 / PNG 与方向图集回退 |
| `PetFonts.cs` / `fonts/` | 离线字体加载、回退、OFL 许可 |
| `art/` | 必需的 PNG、图集和 `motion60/*.qpa`；不能作为旧缓存删除 |
| `pet.png`、`pet.ico`、`pet-icon.png`、`icon-source.png` | 运行图片、应用图标与可重建来源 |
| `*Tests.cs` | 离线核心、接口模拟、UI、布局、字体、动画等回归 |
| `SecondaryUITests.cs` | 当前二级 UI 测试并生成 `verification-v7.7.3/` 实际 WPF 截图 |
| `MakeReleasePreview.cs` | 较早的独立截图工具，输出仍写死 `verification-v7.3/`；使用前核对，不当作最新截图入口 |
| `ResourceProbe.cs` / `IdleResourceProbe.cs` | 可选隔离资源短测，不是正式启动入口 |
| `prepare-*.py`、`measure-motion-bounds.py`、`motion-bounds.json` | 素材导入/图标制作/动画透明边界测量与结果 |
| `build.ps1` / `package.ps1` | 构建、回归、EXE 隔离启动 / Windows 和 Source ZIP 打包校验 |

数据流大致为：设置 → Store/配置 revision → Sub2Client 只读查询 → PetController 快照 → 账号/Token/使用提醒 UI；第三方重置服务有自己的采样与缓存，不应与个人额度恢复状态混为一体。

## 6. 构建、验证与发布操作

在源码根目录打开 Windows PowerShell 或 PowerShell 7。下例路径请换成新设备实际目录：

```powershell
Set-Location -LiteralPath 'D:\Projects\LittleDragonQuotaPet'
$taskBuildLog = Join-Path $PWD 'build-check-local.log'
.\build.ps1 *> $taskBuildLog
Get-Content -LiteralPath $taskBuildLog -Tail 25
```

完整构建会编译 `release\LittleDragonQuotaPet.exe`，同步 art/fonts/配置/文档，运行全部测试，启动发布 EXE 的 `--smoke-test`，并把启动截图保存为源码根目录的 `preview.png`。UI 测试会生成/覆盖其代码中指定目录的截图。构建前备份需要保留的旧图与日志。

- 编译器：`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`；WPF 引用来自该目录下的 `WPF`。
- `build.ps1 -AppOnly` 只编译/同步产物，不表示完整回归通过。
- `Dashboard*.cs` 会自动收集进应用，但排除 `*Tests.cs`；其他应用源文件显式列出。新增普通源码要更新列表，临时工具不要误用 `Dashboard` 前缀。
- 构建会写入/覆盖 release；若该目录 EXE 正在运行导致占用，应退出相关实例后再构建，不强杀或强行覆盖。
- UI 测试需要可创建 WPF 窗口的 Windows 环境，HTTP 模拟测试使用本机 loopback。沙箱/权限失败应先根据实际错误区分环境问题与代码失败。
- 隔离测试使用临时目录或虚构配置；自行新增测试/截图工具也要隔离 Store 与自启动后端，不读写真实用户数据。

全量构建成功后再打包：

```powershell
$taskPackageLog = Join-Path $PWD 'package-check-local.log'
.\package.ps1 *> $taskPackageLog
Get-Content -LiteralPath $taskPackageLog -Tail 15
```

`package.ps1` 要求 release EXE 存在且版本等于脚本指定值；但它不会替你重跑测试，也无法仅凭版本号证明 EXE 对应最新源码，所以必须先完整构建。它会重建该版本 dist 下的目录/ZIP，并逐文件校验原文件、发布副本和 ZIP 条目的 SHA-256。确认重建前已另存需要保留的旧发布包。

若 Windows 发布目录中的 EXE 被占用，脚本会在删除发布内容前停止。`package.ps1 -SourceOnly` 仅重建源码发布目录和源码 ZIP；仍要求正确版本的 release EXE，且会同步 release 中的说明文档，**不会重新编译应用，也不会更新 Windows ZIP**。

发布新版本时同步：

1. `Program.cs` 中 AssemblyVersion 与 AssemblyFileVersion。
2. `package.ps1` 中 `$version` 与 EXE 版本校验字符串。
3. README 的最新版本说明、本交接文档基线与待办、测试截图输出目录（尤其 `SecondaryUITests.cs`）。
4. 运行完整构建，检查实际 WPF 截图与交互；再打包，记录日志和新 ZIP 哈希。
5. 交付 Windows ZIP、Source ZIP、更新后的交接说明和必要截图；明确哪些检查完成、哪些尚未完成。

## 7. 维护时必须守住的数据语义

### 额度、活动与使用提醒

- 磁贴显示**剩余**：`max(0, 100 - used)`；5h 与周独立计算，不能相加。
- 缺失、NaN、无穷、负值、过期、错误、停用等情况显示未知，不能画成确定的 0%。
- 新鲜有效采样明确 `used=0` 时显示剩余 100%，即使携带上一轮已经结束的重置时间。这个 v7.4.3 修复不能丢；旧采样/查询异常中的 0 仍不能冒充满额。
- 活动状态与额度有效性独立；超过 20 秒的活动采样为未知，不能从额度推断账号正在使用。
- 使用消耗来自两次边界采样的估算。跨周期、缺失、回退或中断不能声称“精确消耗 0”；同账号排队通知合并为最新状态，避免过期开始通知。
- 布局保留停用、待查询账号，不恢复历史显示截断上限。大量账号会整体缩小，不能保证任意数量都清晰。

### Token 统计

- 使用 Sub2API 管理趋势接口 `GET /api/v1/admin/dashboard/trend`，按已启用监测账号逐个查询后合并。账号列表/活动与额度分别使用 `/api/v1/admin/accounts`、`/api/v1/admin/accounts/{id}/usage`。
- 认证为管理端 `x-api-key`；不读取本机聊天日志、不从百分比推算 Token、不代表实际扣费。接口不支持时如实显示不可用。
- `TotalTokens == ΣPoints`；压缩显示柱时先合并相邻桶，再以合并后最大值归一化，工具提示合计应与总量一致。
- 未知为 null，不是 0；成功但无记录的桶才可补 0；部分失败需标明部分统计。
- 采用 UTC 查询/今日口径；24h 是当前整点往前 24 个小时桶，不是精确滚动到当前秒的 24h。
- `all` 从 2020-01-01 起，不保证完整历史；服务端数据库桶标签时区不可探测、历史记录可能被清理，这些限制仍存在。
- Token 单轮上限 **40 个启用账号**；这与账号网格可显示大量账号是两回事。
- 保留单飞、失败退避、总超时和配置 revision 防旧响应覆盖，切换范围后旧结果不能抢回显示。
- 不自动跟随 HTTP 重定向，不绕过系统证书验证，不向日志输出 Key。当前客户端 `request.Proxy=null`，网络排障时不要假设它跟随系统代理。

完整接口口径见 `TOKEN-USAGE-API.md`；其中测试数量与“未做 UI 验证”等描述属于该文档编写时的历史范围，当前工程验证看第 9 节。

### 第三方重置观察

- 预告唯一依据：`https://codex-resets.com/zh-CN` 的同源 `https://codex-resets.com/api/resets`。
- 确认记录另取 `https://nextreset.net/api/status`，合并去重；不得用其字段替换预告来源。
- 默认轮询 15 分钟、最大退避 60 分钟、90 分钟视为陈旧；独立预告卡复用已有服务，不新增一套轮询。
- 第三方观察/预测和确认记录均不能证明某个个人账号已经恢复额度；个人重置时间仍来自该账号服务端采样。

## 8. 动画、布局和素材维护

- `art/motion60` 为 24 段、每段 310 帧，共 7,440 帧，统一 240×300 透明画布；QPA 是 BGRA 逐帧 Deflate 的索引包。源素材、转换方式及许可证边界见 `ART-SOURCES.md`。
- 当前压缩动作缓存上限为 **2 段 / 48MiB**。旧素材说明中“3 段”的文字是历史记录，以当前 `PetAnimation.cs` 为准；48MiB 不等于进程总内存。
- 可见动画以 WPF Rendering 单驱动、绝对 60fps 时间轴选帧；慢机器可跳过过期帧，不保证实际显示永远 60fps。后台仅预解码下一帧，不轻易恢复双帧 lookahead。
- 视线停稳、当前 look 素材与过渡就绪时解绑 Rendering；100ms 看门狗负责唤醒。隐藏/关闭解绑，手动动作立即恢复；不要重新引入永久 60Hz 额外定时器。
- `PetPlacement.VisibleTopInset` 使用全动作共同安全顶边 `78/300`，公式还包含 17DIP 图像偏移、尺寸项和 4DIP 保护。它来自全帧 alpha 边界测量，**替换素材必须重跑 `measure-motion-bounds.py` 并核对 PNG 回退图**，不能直接沿用。
- 面板展开约 430ms，只变换面板绘制、不反复改窗口尺寸、不移动角色屏幕锚点；关闭清理动画时钟。位置计算区分 WPF 逻辑像素与屏幕物理像素。
- 普通构建直接用现成 art/fonts；重新制作素材才需 Python、Pillow、带 libvpx-vp9 的 FFmpeg。官方源 ZIP 在 `asset-sources/AI-Buddy-1.9.2-motion-chatgpt-60fps.zip`，导入入口 `prepare-motion60.py`；替换时核对脚本实际参数与 `art/motion60/manifest.json`。
- 字体为离线 Chakra Petch 与 Noto Sans SC，保留 `fonts/` 内 OFL/来源说明。角色媒体权利不由本项目另行授予；继续分发时保留 `ART-SOURCES.md`、`THIRD-PARTY-NOTICES.txt` 及相关署名，不能把角色图片当作本项目原创授权。

## 9. 当前验证证据与限制

### 本次交接实际做了什么

- 读取主工程源码入口、构建/打包脚本、现存说明与日志。
- 核对 `Program.cs` 和 release EXE 文件版本均为 **7.7.3.0**，发布目录为 `dist-v7.7.3-Timing-Sliders`。
- 将源码 ZIP 中的 **41 个 C#、PowerShell、应用配置和 manifest 文件**与主工程逐一 SHA-256 对比，0 个缺失/差异。此检查发生在本次文档更新前，范围不包括全部媒体素材。
- 计算两个完整 ZIP 的 SHA-256，记录于第 3 节；确认当前截图目录存在 19 张 PNG。
- 重写源码根目录的 `PROJECT-HANDOVER.md`，该文件本身即为可单独携带的完整交接文件。
- **没有本次重新构建、运行测试、打开真实 UI 做视觉验收、实测线上站点或执行换机恢复。**

### 现存 v7.7.3 日志记录

`build-check-v7.7.3.log` 汇总如下（数字为断言/检查数，不代表同数量独立真实场景）：

| 组 | 数量 | 组 | 数量 |
| --- | ---: | --- | ---: |
| Core | 114 | Reset | 456 |
| Usage | 81 | Token | 127 |
| Motion | 61 | Placement | 101 |
| Animation | 122 | Art | 50 |
| UI | 273 | Dashboard | 559 |
| Secondary UI | 85 | Theme | 105 |
| Font | 172 | Font fallback | 2 |
| Bubble | 120 | **总计** | **2428** |

日志末尾记录发布 EXE 隔离启动完成。`package-check-v7.7.3.log` 记录 Windows 包 57 文件、Source 包 102 文件全部 SHA-256 校验通过；这是上次打包记录，本次未重跑整包逐素材对比。

优先查看的界面证据：`verification-v7.7.3/account-panel.png`、`three-accounts-wide-token.png`、`timing-sliders.png`、`size-slider.png`、`panel-spacing.png`、`settings-small.png`，另有菜单、公告与通知图。它们使用隔离演示数据，不是用户真实账号截图。

仍需在后续维护中安排的验证：

- 新设备实际启动、重新输入凭据后真实 Sub2API 接口兼容性与网络分支。
- 所有混合 DPI/多屏拖动、极小屏幕、超多账号可读性。
- 长期运行、频繁动作切换与内存/CPU 表现。README 的性能数字为旧版本同机短测，不能当作当前版本全机型性能保证。
- 第三方重置站点字段变化，以及 Token 数据库时区/历史裁剪限制。

现存资料未给出一个可以确认尚未完成的具体功能需求。不要把这些待验证项当作用户已经要求实现的新功能，也不要从旧会话标题推断下一版范围。

## 10. 常见维护问题

| 现象 | 先检查什么 |
| --- | --- |
| 新会话说当前是 v7.4.3 或 v7.7.0 | 是否读了旧 ZIP 内的交接文件；以本文件、Program.cs、EXE 版本和当前脚本交叉确认 |
| 换机后提示凭据无法读取 | DPAPI/Windows 用户与站点绑定；在设置中重新输入 Key，不尝试从旧机器解密材料恢复 |
| 已运行却看不到新版本 | 托盘是否仍有旧目录实例；正式互斥名为 `Local\LittleDragonQuotaPet`；确认实际 EXE 路径后正常退出旧版 |
| 预览正常但不能保存配置 | `--preview` 是隔离演示，真实使用需正常启动 EXE |
| 图标/角色/字体缺失 | 是否只复制 EXE，是否保留 art、fonts、pet.png 与配套 config |
| Token 显示未知/不可用 | 管理 Key 权限、站点 trend 接口、账号数上限、部分失败、时间口径；不要先改成 0 |
| 额度重置后显示横线 | 先确认采样是否新鲜有效；检查 0% 已用与旧 resets_at 的回归逻辑 |
| 自动启动仍指向旧文件夹 | 设置中更新当前 EXE 路径；文件复制不会更新 HKCU Run |
| 打包失败 | release EXE 版本、前一次完整构建是否通过、Windows 发布 EXE 是否占用；不要删除运行中的发布目录 |
| 找不到 README 提及的旧日志/截图 | README/CLEANUP-SUMMARY 含历史记录，部分旧产物已清理；按实际目录定位，不臆造旧文件仍存在 |

`CLEANUP-SUMMARY.md` 是 2026-11-06 的历史清理记录，不是当前版本清单，也不授权下一位维护者继续删除文件。没有确认的 Git 远程或提交基线；当前主目录未见 `.git`，恢复依赖显式备份与归档，不假设可用 git checkout 找回。

## 11. 可直接粘贴到新会话的开场指令

把下面的路径换成新设备的实际源码目录，再发送：

```text
继续维护“小龙娘额度桌宠”。源码根目录是：D:\Projects\LittleDragonQuotaPet。
先读取该目录的 PROJECT-HANDOVER.md 和 README.md，核对 Program.cs、build.ps1、package.ps1 与实际文件。当前交接基线为 v7.7.3 Timing Sliders，EXE 7.7.3.0；旧说明中的 v7.4.3/v7.7.0“当前版本”不能作为回退依据。
这是纯代码 C# WPF/.NET Framework 4.8 独立 Windows 程序，使用系统 Framework csc 和 build.ps1，不要另起 Electron/npm 或 dotnet SDK 工程。只维护这个根目录，不在 dist 的源码副本里编辑。
保留全部账号磁贴、Token 在独立预告左侧的末行布局、设置四分类与三种滑杆、紧凑使用提醒、未知不等于零、随机陪伴和静止降耗规则。
直接完成工作，沿用历史项目偏好，不调用子代理。不要读取/输出真实 Key、修改真实凭据或自启动、停止正式进程，除非当前任务确实要求且已授权。历史会话的“完全访问”不是本会话权限；按当前工具边界操作。
先核对环境与版本，说明本次修改入口，再按我接下来的具体需求修改。改动后运行适合的测试；发布前完成全量 build、实际 WPF 界面检查和 package 校验，并更新交接文档。不要把历史日志当成本次测试结果。
我接下来要做的更新或修复是：〔在这里写具体需求〕。
```

若这次只是迁移，可将最后一句改为：“先完成新设备环境检查、完整构建和隔离预览，暂不改功能；需要真实 Key 时由我在程序设置中输入。”

## 12. 后续如何保持交接文件可用

每次发布后直接更新本文的唯一当前基线、功能差异、验证结果、ZIP 路径/哈希和剩余问题，避免在文件顶部不断叠加多个“当前版本”。保留历史记录时明确标注版本与日期。将同一份最新文件随源码和发布包分发；如果本次只更新文档而没有重打包，务必说明旧 ZIP 仍含旧文档。

本文件保存于旧设备 `D:\EXE\LEX File\桌宠\workspace\quota-pet-v7\PROJECT-HANDOVER.md`。它不依赖旧会话历史，可直接与 Source ZIP 一起携带；迁移后放回新源码根目录。日常维护持续更新这一份文件。
