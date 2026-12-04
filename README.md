# PrimerStudio

PrimerStudio 是一款 Windows 桌面引物设计与序列分析工具。可以为基因表达、基因鉴定或克隆片段设计引物，翻译 DNA，也可以手动修改一对引物并查看修改后的指标。

本仓库保存当前源码、测试和必要的构建配置与脚本。计算引擎、运行库、数据库、实验数据及构建产物在本地准备，不随源码提交。

## 产品定位

从已有序列开始，可在新手向导中完成单个或批量设计。原有 SYBR Green RT-qPCR 工作流保留转录本覆盖、结构风险和潜在基因组 DNA 扩增风险的评估。

- 单基因与批量设计：引物对、单引物、固定一端寻找配对；支持手工编辑和重新评估。
- 智能推荐参数：调用实际 Primer3 试算，展示条件、候选数量及依据，确认应用后正式设计。
- 工程共用参数：统一 Tm、GC、引物长度、产物长度等搜索条件，保留各基因区域与反应体系。
- 质量与结构：显示综合评分、Tm、GC、发卡、二聚体、错配及明确的排除原因。
- 特异性：本地 BLAST 检查转录本及基因组数据库，保留原始证据和数据库、查询身份。
- 多转录本与参考注释：CDS/UTR、共有区域、连接位点、变异和 gDNA 风险分析。
- 保存与恢复：勾选自动保存，按基因保留模板和手工 F/R 原稿，支持备份、修订和保存冲突保护。
- 导出：普通导出默认仅勾选；智能导出在质量、目标结合错配及发卡筛选后，每个基因保留最高评分的一对。

## 技术与运行

- Windows 桌面：C# + .NET 10 + WPF，采用 MVVM 分离界面与业务。
- 引物设计与热力学：复用 Primer3，以独立进程适配器调用官方工具。
- 特异性：本地 BLAST+ 与成对扩增产物分析，分别记录转录本和基因组检查结果。
- 工程结果：JSON 项目保存原始输入、候选、实际参数、来源指纹及检查证据；SQLite 保存参考索引和引物库。
- 科学格式：.NET Bio 导入 FASTA/GenBank；GMOD GFF/VCF 库通过独立 Node 进程解析注释与变异；CSV/XLSX 使用成熟库。

## 从源码运行

需要 Windows x64、PowerShell 7、Git 和 **.NET SDK 10.0.401**；SDK 版本由 `global.json` 固定。工具准备脚本下载 Primer3 2.6.1、BLAST+ 2.14.0+、Node 24.19.0 及所需解析依赖，不要求全局安装 Node 或 Python。首次准备工具和还原依赖需要联网。

在 PowerShell 7 中克隆并准备：

```powershell
$ErrorActionPreference = 'Stop'
git clone https://github.com/yierxiaokeai/QpcrPrimerStudio.git
Set-Location QpcrPrimerStudio
$env:DOTNET_CLI_HOME = Join-Path $PWD '.cli'
$env:NUGET_PACKAGES = Join-Path $PWD '.packages'
pwsh -File tools/setup-tools.ps1
dotnet restore QpcrPrimerStudio.sln --locked-mode --configfile NuGet.Config
dotnet run --project src/QpcrPrimerStudio.Desktop --no-restore
```

工具安装在 `tools/primer3/`、`tools/blast/` 和 `tools/reference/` 的本地运行目录；下载、测试和导出证据写入 `artifacts/`。这些生成内容已被 `.gitignore` 排除。

## 使用

第一次使用，点左侧 **新手向导**，选择或粘贴一条或多条序列。第 2 步按试剂盒说明或已验证的实验条件填写**计划退火温度 Ta**，供本批基因筛选发卡。第 3 步按基因列出结果：点选“已推荐”的基因，看评分最高的一对引物及其正反向发卡结构；点选“未推荐”的基因，看具体原因。需要表格时点“导出推荐引物…”，需要保留全部候选时点“保存工程…”。

在工作台标题旁或新手向导第 1 步，展开 **用途** 下拉框。选择鉴定或克隆后，可直接在同一页填写区间：

- **基因表达 · RT-qPCR**：沿用工程的表达检测参数。
- **基因鉴定 PCR**：输入要覆盖的标记位点或区间，软件从两侧挑选引物。产物覆盖标记；判断具体等位基因还需结合实际检测方式。
- **基因克隆 PCR**：指定天然模板上的片段，设计从起点扩增到末位的引物；两项都留空表示整个模板。若指定端点找不到合格引物，会标明原因。

已有引物时，打开工作台的 **编辑引物**，直接输入 F、R；要改一对自动设计的引物，先双击候选表中对应的行。增删碱基即可看长度和 GC 的变化。点 **分析草稿** 预览评分和发卡结构，满意后点 **加入候选表**。新记录追加到表中，保留原候选和勾选状态。来源列用灰蓝色标“自动设计”、青绿色标“手工录入”、紫色标“手工修改”。继续录入另一对时，点 **另输一对**。

在模板、向导序列框或引物框按 **Ctrl+V**，可选择原样、反向、互补或反向互补。例如复制 `ACG` 后，四种结果依次为 `ACG`、`GCA`、`TGC`、`CGT`。选中一段再粘贴，只替换该段；取消会保留原文。

要看模板编码的蛋白，在靶标序列旁点 **翻译氨基酸…**；如果只想看某一段，先选中该段。可切换正反链的六个阅读框，并复制翻译结果。

### 使用工作台

1. **添加靶标**：粘贴转录本/cDNA，或导入 FASTA/GenBank，填写唯一靶标 ID 并保存序列。
2. **设置条件**：新工程按用途带入默认值。表达检测优先 70–150 bp 短产物；鉴定默认在标记两侧设计 150–800 bp 产物；克隆精确覆盖填写的片段，两端留空表示整条模板。旧工程可点“使用用途默认值”采用新设置。[三种用途的引物长度、Tm 和依据](src/QpcrPrimerStudio.Desktop/Help/parameters.md)。
3. **选择单基因或批量设计**：批量对工程中多个靶标分别生成候选。其他靶标有未应用的模板或目标信息时，按提示选中对应 ID 并点击“保存序列”。取消批次会保留已完成结果，未开始的靶标记为取消，可单独重试。勾选工程共用条件可统一搜索数值。
4. **检查候选**：查看评分、Tm、GC、发卡、产物和错配；按实际退火条件排除高风险发卡。在“参考与特异性”绑定数据库并运行检查。若显示“无候选”，可点“按原因放宽并重试”，在结果区查看本次调整及新结果。
5. **保存并设计下一基因**：勾选或取消勾选候选会自动保存整个工程。首次产生本机草稿，已有工程写回原路径；点击“添加序列”继续新靶标，已有设计保留。
6. **查看与返回**：左侧选择基因同步模板与该基因当前结果；没有设计时显示空表。点击“候选表”或“结果”返回列表，历史任务标明旧模板。
7. **导出与实验记录**：顶部“导出勾选项…”汇总全工程的人工选择，保存窗口显示靶标数和引物对数。需要每基因一对时，点击“智能导出”，查看转录本核对状态及未导出原因，再保存。可记录效率、R²、熔解曲线、NTC、−RT 等实验信息。

简单模式保留常用条件与评分；专业模式展开完整设置和详情。切换模式保留结果。F1 或“帮助”打开内置离线说明，源文档位于 [Help](src/QpcrPrimerStudio.Desktop/Help)。

### 保存和导出规则

- 各基因分别保存模板与手工 F/R 原稿，包括尚未完成的输入；新基因原稿可通过“添加序列”恢复。保存工程保留原稿，保存序列及计算时校验序列。已有 ID 不会覆盖其他基因。
- 自动保存显示实际写盘状态，关窗等待保存完成；跨窗口保存冲突保留独立副本。近期压缩备份最多 10 份、50 MB，较早记录完整归档，历史总量会继续增长。
- 普通导出包含工程内各设计任务的勾选候选，排除被手动发卡筛选排除的项。取消“仅导出勾选项”后可导出全部保留项。智能导出的发卡证据单独保存；打开预览或完成智能导出都保留普通导出的范围。人工勾选的质量拒绝项仍可用于复核，导出列明质量状态、原因和模板版本；CSV/XLSX 覆盖旧文件前保留备份。
- 智能导出按钮与“仅导出勾选项”同排。检查当前模板及证据归属，排除质量拒绝、无有效评分、目标结合错配/插缺或无法核对、非靶向产物及高风险发卡后，每基因选最高评分一对。已绑定数据库须完成特异性检查，每个预期转录本须有零错配、无插缺的完整 F/R 产物；未绑定数据库时仅确认模板结合并明确标注数据库未检查。预览和导出记录列出排除数量与原因。明确 GeneId/参考映射时合并同基因转录本；缺少映射时按靶标 ID 分组。原候选与手动勾选保留。
- 覆盖参考转录本 ID 与特异性数据库预期 ID 分别设置。更改数据库、参考、靶标信息或引物查询后，过期证据会要求重新设计或检查；旧版缺少查询绑定的 BLAST 报告需要重查。

所有坐标显示和存储为 1-based 闭区间，Primer3 输入适配为 0-based。引物合成序列始终按 5′→3′ 显示。

## 验证与本地构建

完成工具准备和依赖还原后，在仓库根目录运行集成检查：

```powershell
$ErrorActionPreference = 'Stop'
dotnet run --project tests/QpcrPrimerStudio.Checks --no-restore -- $PWD.Path
```

集成检查调用真实 Primer3、ntthal 和 BLAST，覆盖坐标与方向、参考注释、项目保存与恢复、CSV/XLSX 和 WPF 控件。向导用例验证单条及批量设计、仅导出本次任务、失败后重试；跨基因用例验证草稿切换、勾选后重开工程、智能与普通筛选独立，以及暂停后取消的结果归属。批量用例包含 100 条各 600 nt 的合成模板，其中 1 条故意使用无效参数，用于检查该靶标失败后其余 99 条仍能完成。

生成本地自包含 Windows x64 单文件：

```powershell
$ErrorActionPreference = 'Stop'
pwsh -File tools/build.ps1
```

验证完成后，在 `artifacts/single-file/` 运行 **PrimerStudio.exe**。它内置 .NET Windows Desktop 运行时、计算引擎、参考解析工具和帮助，可直接打开原有的 `.qpcrproject` 工程。替换成功后，原包保存在 `artifacts/package-history/`。

### 验证边界

综合评分及结构风险为公开、可追溯的启发式指标；推荐参数试算不执行数据库特异性检查。未检查、搜索不完整或证据过期不会被标为通过，已检测的非靶向风险保留排除原因。

当前验证集中在开发机、合成数据与真实计算引擎。真实植物大型数据集、大家族/假基因灵敏度、干净电脑、多显示器/多 DPI、真实断电及湿实验仍需验收；尚无自动完整 MIQE 合规判定。订购与实验前需核查目标转录本、数据库、产物及实验条件，并实际验证扩增效率、熔解曲线和产物身份。

## 源码结构

| 路径 | 职责 |
|---|---|
| [src/QpcrPrimerStudio.Core](src/QpcrPrimerStudio.Core) | 引擎适配、质量与证据、参考区域、保存、备份和导出 |
| [src/QpcrPrimerStudio.Desktop](src/QpcrPrimerStudio.Desktop) | WPF/MVVM 工作台、导航、编辑、自动保存与内置帮助 |
| [tests/QpcrPrimerStudio.Checks](tests/QpcrPrimerStudio.Checks) | 实际引擎、持久化、故障及界面集成检查 |
| [tools/setup-tools.ps1](tools/setup-tools.ps1) | 准备固定版本计算引擎与解析环境 |
| [tools/build.ps1](tools/build.ps1) | 本地验证、构建和发布目录归档 |
| [tools/verify-package.ps1](tools/verify-package.ps1) | 独立目录下验证自包含 EXE |
| [tools/reference](tools/reference) | GFF3/VCF 的 JS 解析入口及 npm 锁定配置 |

应用图标和内置帮助是程序构建资源，随源码保留。运行下载、缓存、数据库、工程文件、审核记录及发布包均留在本地。

## 依赖与许可

NuGet 依赖锁定在各项目的 `packages.lock.json`；发布依赖使用 `packages.publish.lock.json`；npm 依赖锁定在 `tools/reference/package-lock.json`。

| 组件 | 当前版本 | 来源与许可 |
|---|---|---|
| Primer3 / ntthal | 2.6.1 | [primer3-org](https://github.com/primer3-org/primer3)，GPL-2.0-or-later，独立进程调用 |
| BLAST+ | 2.14.0+ | [UGENE 53.1 工具包](https://github.com/ugeneunipro/ugene/releases/tag/53.1)所含 NCBI 程序；保留 NCBI 及第三方说明 |
| Node | 24.19.0 | Node.js 官方 Windows 运行时，MIT 及其第三方许可 |
| GMOD GFF / VCF | 2.1.0 / 7.2.0 | npm，MIT |
| NetBio.Core | 3.0.0-alpha | .NET Bio，Apache-2.0；固定旧版，格式适配有兼容检查 |
| CommunityToolkit.Mvvm | 8.4.2 | Microsoft，MIT |
| Markdig | 1.4.0 | BSD-2-Clause |
| Microsoft SQLite / INI | 10.0.12 | Microsoft，MIT |
| ClosedXML | 0.105.1 | MIT |
| CsvHelper | 33.1.0 | Apache-2.0 / MS-PL |

工具脚本同时准备 Primer3 所需 MSYS2 运行库及许可证；这些下载组件各自的许可适用于相应组件。项目自身许可证尚未指定。
