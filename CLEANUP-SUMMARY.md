# 桌宠历史项目清理记录

用户要求：生成新会话可继续开发的项目交接文件，删除所有桌宠旧项目文件。

## 清理范围与结果

- 唯一保留开发主线：`D:\EXE\LEX File\桌宠\workspace\quota-pet-v7`，当前版本v7.3.0。
- 2026-11-06执行清理，删除138个顶层目标，合计1,518个文件、19,829,285,176字节，约18.47 GiB。此为删除文件逻辑大小之和，不是磁盘可用空间实测变化。
- 删除：workspace根目录的v5源码和运行目录、dist-v5.0.0至dist-v5.2.0、旧版无版本号源码／Windows ZIP、重复art／fonts、旧mockup与参考缓存、旧输入解码／下载分片，以及当前目录内dist-v7.0.0／v7.1.0／v7.2.0、旧verification、生成inputs、历史日志和临时测试EXE／预览图。Space根目录的两个旧C#探针也已删除。
- 保留：当前全部源码与测试源码、art、fonts和许可、图标、最新release、dist-v7.3.0、verification-v7.3及最终构建／打包日志。
- 官方原始60fps动作ZIP与decode-alpha.png归入当前目录asset-sources；动作源ZIP校验SHA-256与ART-SOURCES.md一致。
- 删除前记录并校验115个当前源码／素材／截图文件的SHA-256；删除后全部一致。
- 清理明细和校验操作记录位于Space的session目录；它们是任务记录，不是第二套开发项目。

## 保留的非桌宠资料

`workspace/collaboration-repair`、`workspace/lexora-github-issue` 是Lexora修复与问题报告资料，保留。Space管理目录、附件、原用户输入以及 `%LOCALAPPDATA%\LittleDragonQuotaPet` 的真实账号／凭据／位置均不在清理范围。没有更改自启动路径或终止正式桌宠进程。

## 清理后验证

清理后已从唯一保留目录重新执行 `./build.ps1`，全量1,636项断言通过，发布EXE隔离启动退出0。证明普通构建不依赖已删除的旧源码或旧素材目录。测试新生成的临时EXE、根目录预览PNG和inputs渲染缓存随后再次清理，保留全部测试源码和最终日志，随时可重建。

最新Windows和源码包纳入PROJECT-HANDOVER.md和本清理记录；包校验详情见package-check-v7.3.log。

打包时发现用户当前桌宠从dist-v7.3.0的Windows目录运行（当时PID 8588）。未终止该进程：用原始发布ZIP恢复配套文件，并确认运行EXE与原ZIP的SHA-256一致；Windows包仅更新说明文件，程序二进制保持原正式v7.3.0。源码包通过 `package.ps1 -SourceOnly` 更新。脚本新增占用预检查，在删除任何发布文件前阻止对被占用目录的完整打包，避免再次部分清理。
