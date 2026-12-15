# RoboGUI — Robocopy 图形化拷贝客户端

一个基于 Windows 内置 `robocopy` 的桌面客户端（.NET 8 + WPF）：在界面上勾选源目录/文件、生成并预览 robocopy 参数、实时显示进度与速度、完成后给出可筛选/可导出的结果报告。不重新实现复制内核，复制语义全部交给 robocopy。

## 功能

- **源目录树**：递归扫描，支持父子联动三态勾选（取消父目录会级联子目录），一级目录显示递归的文件数与大小（含子目录）。
- **文件面板**：点击目录列出直属文件（默认前 200 条 + 总数/体积，可“显示更多/全部”、按名称过滤），默认全选，可单独取消文件；取消勾选的文件与目录分别生成 `/XF`、`/XD`（绝对路径）。
- **选项**：目标结构（`目标\源名\...` 或 `目标\...` 展开）、拷贝方式（`/E` 复制 或 `/MIR` 镜像，镜像需勾选确认）、`/MT` 线程、`/R` 重试、`/W` 等待、`/XJ`、`/V`、`/FP /BYTES /TS`、`/DCOPY:DAT`、预演 `/L`、小文件打包通道。
- **预检**：源/目标嵌套检查、多源目标冲突、磁盘可用空间、目标已存在提示、命令行长度上限。
- **命令预览**：实时显示最终 robocopy 命令行，可复制。
- **预演 `/L`**：只列出将复制/跳过的内容，不写入任何文件，不需要镜像确认。
- **执行**：进度条（已处理字节/总字节）、当前速度、剩余时间、当前写入文件、已复制/跳过/失败计数；取消时杀掉进程树并清理写了一半的目标文件。
- **暂停 / 继续**：拷贝中可点「暂停」——立即停止当前 robocopy 进程、清理写了一半的目标文件，并把尚未完成的作业单元与当时的选项保存为断点（`%LOCALAPPDATA%\RoboGUI\paused\<id>.json`）；主界面的“已暂停的拷贝任务”栏会列出断点（显示剩余文件数/大小、已完成数量、暂停时间），点「继续拷贝」重新执行剩余作业单元（已复制完成的文件会被 robocopy/打包通道自动跳过），点「放弃」删除断点。支持多个暂停任务并存；预演 `/L` 不保存断点（直接按取消处理）。
- **报告**：结束后自动弹出报告窗口——卡片汇总（已复制/已跳过/目标多余/失败不匹配/字节/耗时）、逐单元汇总、可筛选与搜索的明细表、导出 CSV / HTML、“只重试失败项”（按失败文件名白名单重新复制）。每次运行归档到 `%LOCALAPPDATA%\RoboGUI\runs\<时间戳>\`（`report.json`、`robocopy.log`、`commands.txt`），默认保留最近 30 次。
- **历史运行**：“历史运行”页列出归档，可打开查看报告。
- **深色模式 / 语言切换**：标题栏右侧可切换浅色/深色主题，以及中文/English 界面（即时生效；选择保存在设置里）。
- **记忆设置**：源/目标路径、全部选项、主题与语言保存在 `%LOCALAPPDATA%\RoboGUI\settings.json`，退出时保存。

## 环境要求

- Windows 10/11（x64）。
- 开发/构建：.NET 8 SDK。
- 运行：.NET 8 Desktop Runtime，或使用自包含发布（见下）。

## 构建与运行

```powershell
dotnet build RoboGUI.sln
dotnet test tests\RoboGUI.Core.Tests\RoboGUI.Core.Tests.csproj
dotnet run --project src\RoboGUI.App\RoboGUI.App.csproj
```

自包含单文件发布：

```powershell
dotnet publish src\RoboGUI.App\RoboGUI.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist\win-x64
```

生成 `dist\win-x64\RoboGUI.exe`，无需安装 .NET 运行时。

## 小文件打包通道（可选）

勾选“小文件打包通道”后，每个作业单元：

1. 枚举文件并做增量跳过（目标已存在且大小与修改时间都一致的文件记“跳过”）；
2. 把待传文件写入一个 **PAX TAR** 流（含 `.robogui-manifest.json`：路径、大小、精确修改时间 ticks、属性、SHA-256），落在 `目标目录\.robogui-staging-xxxx\pack.tar`；
3. 流式解包到最终路径，边解边算 SHA-256，与清单逐一校验，失败的文件删除并计入“失败”；
4. 恢复精确修改时间与属性，删除临时包与临时目录；
5. 单元内若存在 ADS（备用数据流）/ EFS 加密 / 稀疏文件 / 符号链接或联接点目录，**整个单元回退 robocopy 直传**并在日志说明原因；
6. 取消时删除已解包的未完成文件。

### 基准对比（本机实测，仅供参考）

测试条件：3,000 个文件 × 2,048 B（共 6,000 KB，60 个目录），目标为同一本地磁盘，需预先执行 `ROBOGUI_BENCH=1` 跑 `PackBenchmarkTests`：

| 方式 | 耗时 |
|---|---|
| robocopy `/MT:16` | 5.67 s |
| 打包通道（TAR + SHA-256 校验） | 10.70 s |

结论与建议：

- **本地盘↔本地盘（同盘或 SSD）**：打包通常更慢（多一次打包读、解包写与两次 SHA-256），默认不要开。
- **高延迟网络共享**：传输阶段能合并为单流，但目标端解包仍需逐文件创建，整体收益有限甚至可能为负；
- 打包更可能受益于**慢速移动介质**或**源/目标之一为慢链路且解包端为本地盘**的场景。开启前可先用小样本对比。

## 已知限制

- 打包通道不压缩（无 gzip）。
- 打包通道的增量判断仅比较“大小 + 修改时间”。
- `/XF` 与 `/XD` 使用绝对路径（实测相对路径的 `/XF` 在 robocopy 中不生效）。
- “只重试失败项”按文件名重试（robocopy 文件参数不支持路径），同名文件会被顺带复制（相同内容会跳过）；失败文件超过 80 个时改为整单元重跑。
- `/MIR` 镜像模式需手动确认且建议先预演；重试失败项时强制使用 `/E`。
- 取消后若目标文件监视器（FileSystemWatcher）缓冲区溢出，可能残留未检测到的半截文件，日志会提示重新执行。
- 暂停的粒度是“作业单元”：继续时会重跑被中断的当前单元（已完成的文件按 robocopy 规则跳过）；**关闭窗口时若正在拷贝会自动暂停并等待断点保存完成后再退出**（预演 `/L` 关闭时按取消处理；停顿超过 30 秒仍未结束会强制关闭）。
- 报告明细上限 300,000 条，超出后只保留计数。
- 历史归档默认保留 30 次，无界面手动清理。
- 中英文切换覆盖界面文案、主要状态/进度提示、报告文案与退出码说明；预检消息和日志中的少量辅助文本仍为中文。
- 暂无定时任务、VSS（占用文件）、ACL/所有者复制。

## 项目结构

```
src/RoboGUI.Core/          纯逻辑（无 UI 依赖，可单测）
  Models/                  DirNode（三态选择 + 排除集）、CopyPlan、RobocopyOptions
  Scanning/                DirectoryScanner、DestinationWatcher
  Planning/                CopyPlanner、RetryPlanner、PartialFileCleaner
  Robocopy/                RobocopyArgumentBuilder、RobocopyRunner、RobocopyLogParser、
                           CopyJobExecutor（进度/报告/打包调度）、ExitCodeInterpreter
  Progress/                CopyProgressTracker（进度、速度、剩余时间）
  Packing/                 PackCopyService、PackSupport、HashingReadStream
  Reporting/               CopyReport/ReportItem、ReportExporter、ReportStore
  Settings/                AppSettings、SettingsStore
src/RoboGUI.App/           WPF MVVM（MainWindow、ReportWindow、ViewModel）
tests/RoboGUI.Core.Tests/  xUnit 测试（含真跑 robocopy 的端到端用例）
```
