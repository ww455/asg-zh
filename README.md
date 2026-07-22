# ASG 汉化

ASG (IxW) 的全自动中文化项目。采用**静态替换 + 运行时补丁**双层翻译方案，支持游戏版本更新后快速适配。

| 指标 | 数值 |
|---|---|
| 翻译覆盖 | ~4,200 条静态 + 98 处运行时补丁 |
| 待翻译 | ~11,600 条 UI 文本 |
| 打包体积 | ~12.5 MB |
| 翻译记忆 | ~10,500 条 (TMX) |

## 快速使用

### 前置

- Windows
- Python 3
- .NET 10 SDK（构建工具依赖）

### 构建汉化包

项目根目录放好 `ASG_Slayed.exe`（游戏主程序），运行：

```bash
python build.py
```

输出到 `输出位置\ASG_<日期>_extended\`，包含 `ASG_zh.exe` + 运行时依赖。

常用选项：

```bash
python build.py --version 20260720              # 指定版本号
python build.py --xlf xlf_clean\target          # 从 OmegaT 译文目录构建
python build.py --game "D:\ASG_20260720"        # 自动整理文件到指定目录
python build.py --xlf ... --game ...            # 两个参数可同时使用
```

### 流水线（推荐）

使用 `run_pipeline.py` 统一管理翻译全流程：

```bash
python run_pipeline.py              # 显示帮助
python run_pipeline.py status       # 检查项目状态
python run_pipeline.py clean        # 清理构建中间产物
python run_pipeline.py export-csv   # 合并 XLF → CSV（用 Excel/WPS 翻译）
python run_pipeline.py import-csv <csv文件>  # CSV → XLF
python run_pipeline.py build        # 构建汉化包
python run_pipeline.py all          # 全流程: merge → export-csv
```

常见工作流：

```bash
# 1. 生成 CSV 翻译文件
python run_pipeline.py export-csv

# 2. 用 Excel/WPS 编辑 CSV 的 target 列

# 3. 导回翻译 + 构建
python run_pipeline.py import-csv scripts\xlf\xlf_merged_single.csv
python run_pipeline.py build
```

### 部署

将 `ASG_zh.exe`、`RtLocalizer.dll`、`Newtonsoft.Json.dll`、`zh-cn.json` 放入游戏目录，启动即可。

## 翻译

约 **15,800 条** UI 字符串需要翻译（已自动过滤掉 ~55K 代码标识符、路径、格式字符串等无用内容）。

翻译方式二选一：

### 方式 A：CSV 表格翻译（推荐）

导出为 CSV，用 Excel / WPS / LibreOffice 直接编辑 target 列即可。最直观，适合批量翻译。

`xlf_to_csv.py` 会自动过滤掉 hex 数据、组件路径、序列化标记等非可翻译内容（约 600 条）。

```bash
# 1. 合并 + 导出为干净 CSV（自动过滤非翻译内容）
python scripts\xlf\xlf_to_csv.py scripts\xlf\xlf_merged_single.xlf
# 输出: xlf_merged_single.csv（~15,200 条可翻译段）

# 2. 用 Excel/WPS 打开 CSV，编辑 target 列
#    不要改动 source / source_file / unit_id / segment_id 列

# 3. 导回 XLF 并拆分
python scripts\xlf\csv_to_xlf.py scripts\xlf\xlf_merged_single.csv
# 输出: scripts\xlf\xlf_clean\target\

# 4. 构建
python build.py --xlf xlf_clean\target
```

### 方式 B：OmegaT（XLF 文件）

适合用 OmegaT + Okapi Filters Plugin 的场景。`xlf_clean/` 下有 **824 个 XLF 文件**（按程序集类型划分），建议先合并为单个文件再翻：

```bash
# 合并所有 XLF 为单个文件
python scripts\xlf\merge_xlf.py
# 输出: scripts\xlf\xlf_merged_single.xlf

# 翻译完成后拆分
python scripts\xlf\split_translated_xlf.py scripts\xlf\xlf_merged_single.xlf
# 输出: scripts\xlf\xlf_clean\target\

# 构建
python build.py --xlf xlf_clean\target
```

**工作流总览：**

1. **提取** — `BatchExtract.exe ASG_Slayed.exe scripts\xlf\xlf_new`
2. **合并旧翻译** — `python run_pipeline.py merge`
3. **翻译** — 执行 `python run_pipeline.py export-csv` 生成 CSV，用 Excel/WPS 编辑 target 列
4. **导回** — `python run_pipeline.py import-csv <csv文件>`
5. **构建** — `python run_pipeline.py build`

或手动分步操作：
1. **合并旧翻译** — `python scripts\xlf\merge_tmx.py`
2. **过滤** — `python scripts\xlf\clean_xlf.py`
3. **合并** — `python scripts\xlf\merge_xlf.py`（生成 `xlf_merged_single.xlf`）
4. **翻译** — 方式 A（CSV 表格）或方式 B（OmegaT）
5. **导回** — 方式 A 用 `scripts\xlf\csv_to_xlf.py`，方式 B 用 `scripts\xlf\split_translated_xlf.py`
6. **构建** — `python build.py --xlf xlf_clean\target`

翻译记忆可从旧版 `asg-zh-omegat` 项目（未包含在本仓库中）获取。

## 适配新版本

游戏更新后：

1. 替换 `ASG_Slayed.exe`、更新 `输出位置\参考文件\ASG_(1)_extended\` 中的依赖
2. `python run_pipeline.py merge` 或手动：`python scripts\xlf\merge_tmx.py` + `python scripts\xlf\clean_xlf.py`
3. `python run_pipeline.py export-csv` 生成 CSV，对比翻译新增内容
4. `python run_pipeline.py import-csv <csv文件>`
5. `python build.py --version 新版号`

## 项目工具与依赖

本仓库包含以下内容，部分工具需要自行获取。

### 仓库内

| 路径 | 说明 |
|---|---|
| `build.py` | 一键构建脚本（Python 3） |
| `run_pipeline.py` | 统一流水线入口，管理翻译全流程 |
| `zh-cn.json` | 运行时翻译数据（Units 1-7, ~2,500 条） |
| `tools/asm_tool/` | **核心工具**（C#, dnlib）。`replace-strings` 执行静态字符串替换，`patch-csm` 注入 GetLoc 运行时补丁 |
| `tools/rtlocalizer/` | **RtLocalizer.dll** 源码（C#）。运行时加载 `zh-cn.json`，通过 `GetLoc` 方法动态返回中文 |
| `scripts/xlf/` | 翻译工具 + XLF 数据。`merge_tmx.py` / `clean_xlf.py` / `merge_xlf.py` / `xlf_to_csv.py` / `csv_to_xlf.py` / `translate_csv.py` |
| `data/` | 运行时数据文件（`csm_messages.json`, `runtime-zh-cn.json` 等） |
| `ILocalizer2-master/` | **ILocalizer2** 工具集源码。含 ILStringExtractor2（从程序集提取文本）和 ILocalizer2（替换文本） |

### 需自行获取

| 工具 | 用途 | 获取方式 |
|---|---|---|
| **NETReactorSlayer** | 反混淆工具。游戏 EXE 经过 .NET Reactor 混淆，需先反混淆才能进行后续分析。**本仓库不包含此工具** | GitHub 搜索 |
| **dnSpyEx** | .NET 反编译与调试工具，用于手动分析程序集 | GitHub 搜索 |
| **OmegaT** | 开源计算机辅助翻译软件，用于翻译提取的 XLF 文件 | omegat.org |
| **Okapi Filters Plugin** | OmegaT 插件，提供翻译 XLF/JSON 的能力 | okapiframework.org |

### 工作流程中的角色

```
ASG_Slayed.exe (原始, 经 .NET Reactor 混淆)
    ↓ [NETReactorSlayer] 反混淆 (需自行操作)
ASG_Slayed.exe (反混淆后)
    ↓ [BatchExtract] 提取字符串
scripts/xlf/xlf_new/ (76K 原始段)
    ↓ [merge_tmx.py] 合并旧翻译
scripts/xlf/xlf_merged/
    ↓ [clean_xlf.py] 过滤非 UI 文本
scripts/xlf/xlf_clean/ (15.8K 可翻译段, 824 文件)
    ↓ [merge_xlf.py] 合并为单文件
scripts/xlf/xlf_merged_single.xlf
    ├── [xlf_to_csv.py] → CSV（自动过滤非翻译内容）→ Excel/WPS 翻译 → csv_to_xlf.py ─┐
    └── [OmegaT + Okapi Filters] 翻译 → [split_translated_xlf.py] ─┤
                                                                  ↓
scripts/xlf/xlf_clean/target/ (译文)
    ↓ [build.py → replace-strings + patch-csm]
ASG_zh.exe (汉化版)
```

## 技术原理

- **`replace-strings`**: 基于 dnlib 遍历 EXE 中所有 `ldstr` 指令，经 9 种安全规则过滤后替换为中文（跳过路径、代码标识符、格式化字符串、I/O 上下文等）
- **`patch-csm`**: 对动态生成的字符串（告警、导航参数等）注入 `GetLoc` 运行时调用（98 处补丁）
- **`RtLocalizer.dll` + `zh-cn.json`**: 程序启动时通过 `StringExtension.GetLoc()` 加载运行时翻译
- **`clean_xlf.py`**: 从原始 ~76K 段中过滤出 ~15.8K 条 UI 文本，去除非 UI 内容

## 项目结构

```
ASG_Slayed.exe              # 游戏主程序（自行准备）
zh-cn.json                  # 运行时翻译数据
build.py                    # 一键构建脚本
run_pipeline.py             # 统一流水线脚本

tools/
  asm_tool/                 # 字符串替换 + GetLoc 注入工具 (C#, dnlib)
  rtlocalizer/              # 运行时翻译库 (RtLocalizer.dll) 源码

scripts/
  xlf/                      # XLF 处理 + 翻译辅助
    xlf_new/                # 原始提取 (1,175 类型, ~76K 段)
    xlf_merged/             # 合并旧 TMX 翻译后
    xlf_clean/              # 过滤后的可翻译文件 (~15.8K 段)
    merge_tmx.py            # 旧 TMX 匹配合并
    clean_xlf.py            # 非 UI 文本过滤
    merge_xlf.py            # 合并 clean/ 为单文件
    split_translated_xlf.py # 翻译后拆分回 target/
    xlf_to_csv.py           # XLF → CSV（自动过滤非翻译内容）
    csv_to_xlf.py           # CSV → XLF 并拆分到 target/
    translate_csv.py        # 术语词典翻译（辅助用）

data/                       # 运行时数据文件
  csm_messages.json
  runtime-zh-cn.json
  zh-cn_csm.json

ILocalizer2-master/         # ILocalizer2 工具集（提取用）
```

## 许可

本项目仅包含翻译数据和构建工具，不包含游戏本体。使用前需自行准备正版游戏文件。
