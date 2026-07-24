# ASG 汉化

ASG (IxW) 的全自动中文化项目。采用**渲染边界拦截**方案，在 `set_Text` / `TextLayout.ctor` / `DrawText` 调用点注入 `GetLoc` 运行时翻译，覆盖所有 UI 文本。

| 指标 | 数值 |
|---|---|---|
| 翻译覆盖 | ~7,500 条（translations.json + CSV） |
| 渲染拦截点 | ~300 处（set_Text / TextLayout.ctor / DrawText） |
| EXE 字符串提取 | 24,355 ldstr + 4,938 Concat 模式 + 68 Format 模式 |
| 其中 UI 候选 | ~15,500（likely_ui 标记） |
| 打包体积 | ~12.5 MB |

## 快速使用

### 前置

- Windows
- Python 3
- .NET SDK / Visual Studio（构建 `asm_tool` 需要）
- .NET Framework 4.8 引用程序集（构建 `RtLocalizer` 需要）

### 构建汉化包

项目根目录放好 `ASG_Slayed.exe`（游戏主程序），运行：

```bash
python build.py
```

输出到 `输出位置\ASG_<日期>_extended\`，包含 `ASG_zh.exe` + 运行时依赖。

常用选项：

```bash
python build.py --version 20260720              # 指定版本号
python build.py --game "D:\ASG_20260720"        # 自动整理文件到指定目录
```

### 流水线（推荐）

使用 `run_pipeline.py` 统一管理翻译全流程：

```bash
python run_pipeline.py                    # 显示帮助
python run_pipeline.py status             # 检查项目状态
python run_pipeline.py csv-to-json        # CSV → translations.json（合并翻译）
python run_pipeline.py build              # 构建汉化包
python run_pipeline.py all                # 全流程: csv-to-json → build
```

常见工作流：

```bash
# 1. 用 Excel/WPS 打开 scripts/xlf/xlf_merged_single.csv，编辑 target 列
# 2. 合并 CSV 翻译到构建数据
python run_pipeline.py csv-to-json
# 3. 构建汉化包
python run_pipeline.py build
```

### 部署

将 `ASG_zh.exe`、`RtLocalizer.dll`、`Newtonsoft.Json.dll`、`translations.json` 放入游戏目录，启动即可。

## 翻译

主翻译文件 `scripts/xlf/xlf_merged_single.csv` 包含过滤后的可翻译 UI 字符串。
用 Excel / WPS / LibreOffice 直接编辑 **target** 列即可。

### 提取新字符串

游戏更新后，使用 `extract-strings` 命令从 EXE 提取所有字符串和动态模式：

```bash
cd tools/asm_tool
dotnet run -- extract-strings ../../ASG_Slayed.exe ../../scripts/xlf/extracted_strings.csv
```

输出 CSV 包含：

| 列 | 说明 |
|---|---|
| `source` | 字符串原文（或重构的格式字符串） |
| `type` | `ldstr` / `concat` / `format` |
| `context` | 来源类型::方法名 |
| `in_translations` | 是否已在 translations.json 中 |
| `in_csv` | 是否已在主 CSV 中 |
| `occurrences` | 出现次数 |
| `likely_ui` | 启发式标记：`yes` = 可能为 UI 文本 |

筛选 `likely_ui=yes` 且 `in_translations=no` 即获得所有待翻译新字符串。

### 运行时捕获（补遗漏）

对于 `extract-strings` 无法提取的完全动态字符串（如拼接消息、数据驱动文本），
在游戏目录放一个空文件 `.log-misses`（注意：文件名以点开头，没有数字前缀），
RtLocalizer 会自动记录所有未命中翻译的字符串到 `getloc_misses.log`。
运行游戏触发相关事件后，收集日志中的字符串补充到 CSV。

创建 `.log-misses` 的方法：
```powershell
# PowerShell（游戏目录下执行）
New-Item -ItemType File -Path .log-misses

# 或 cmd
type nul > .log-misses
```

### 导出未翻译字符串给 AI

`scripts/export_untranslated.py` 一键导出所有未翻译的 UI 字符串为独立 CSV，
方便发给其他 AI 或翻译人员处理。

```bash
# 重新提取 + 过滤未翻译 UI → scripts/xlf/for_ai_translation.csv
python scripts/export_untranslated.py

# 或从已有 extracted_strings.csv 直接过滤（省去重新提取的时间）
python scripts/export_untranslated.py --from-csv scripts/xlf/extracted_strings.csv
```

输出 `for_ai_translation.csv` 格式：

| 列 | 说明 |
|---|---|
| `source` | 英文字符串原文 |
| `context` | 源代码位置 |
| `target` | 空列，留给 AI 填写翻译 |

目前可导出约 7,000+ 条未翻译 UI 字符串（按出现频率降序排列）。

### `{0}` 占位符匹配

条目 key 中含 `{0}` 的会被编译为正则，运行时动态替换。
例如 `##导航目标{0}月球##` 可匹配 `##导航目标￥月球##`、`##导航目标→月球##` 等变体，
提取中间符号并填入翻译模板。

```bash
# CSV → translations.json 合并
python scripts/csv_to_json.py
```

## 适配新版本

游戏更新后：

1. 替换 `ASG_Slayed.exe`、更新 `输出位置\参考文件\ASG_(1)_extended\` 中的依赖
2. `dotnet run -- extract-strings ASG_Slayed.exe scripts/xlf/extracted_strings.csv` 提取新字符串
3. 对照 `extracted_strings.csv`（筛选 `likely_ui=yes,in_translations=no`）翻译新增内容到 `xlf_merged_single.csv`
4. `python run_pipeline.py csv-to-json` 合并翻译
5. `python build.py --version 新版号`
6. 部署后放入 `.log-misses` 运行游戏，收集遗漏的动态字符串，补充到 CSV

## 技术原理

- **`patch-csm`**（asm_tool）：遍历程序集中对 `Control.set_Text`、`TextLayout.ctor`、`DrawText` 的调用，
  替换为 `RtLocalizer` 对应的 `SetTextLoc` / `CreateTextLayoutLoc` / `DrawTextLoc` 包装方法。
  这些包装方法在渲染前调用 `GetLoc` 进行运行时中文化。
- **`RtLocalizer.dll`**：加载 `translations.json`，`GetLoc` 先做 exact match（O(1)），miss 后 fallback 到 `{0}` 正则匹配。
  支持可选的运行时 miss 日志（放置 `.log-misses` 文件启用）。
- **`extract-strings`**（asm_tool）：IL 级静态分析。扫描所有方法的指令序列，收集 ldstr 字面量，检测 `String.Concat` / `String.Format` 调用，
  重构动态格式字符串（如 `"前缀" + 变量 + "后缀"` → `"前缀{0}后缀"`），输出带 UI 启发式标记的 CSV。
- **`csv_to_json.py`**：将 CSV 翻译合并入 `translations.json`（保留运行态翻译条目，CSV 条目优先覆盖）。

## 项目结构

```
ASG_Slayed.exe              # 游戏主程序（自行准备）
translations.json            # 翻译数据（合并 CSV + 历史运行态，共 ~7,500 条）
build.py                     # 一键构建脚本（仅 patch-csm，297 处渲染拦截）
run_pipeline.py              # 统一流水线脚本

tools/
  asm_tool/                  # GetLoc 注入工具 + extract-strings (C#, dnlib)
  rtlocalizer/               # RtLocalizer.dll 源码 (C#)，支持运行时 miss 日志

scripts/
  csv_to_json.py             # CSV → translations.json 转换器
  export_untranslated.py     # 从未翻译 UI 导出简洁 CSV，供 AI 翻译
  xlf/                       # XLF 提取数据 + 转换工具（版本更新时重新提取用）
    xlf_new/                 # 原始提取 (1,175 类型, ~76K 段)
    xlf_merged/              # 合并旧 TMX 翻译后
    xlf_clean/               # 过滤后的可翻译文件 (~15.8K 段)
    xlf_merged_single.csv    # ★ 主翻译 CSV（Excel/WPS 编辑 target 列）
    extracted_strings.csv    # extract-strings 输出（全部字符串 + 动态模式）
    for_ai_translation.csv   # export_untranslated.py 输出（未翻译 UI，发给 AI）
    xlf_to_csv.py            # XLF → CSV 转换
    csv_to_xlf.py            # CSV → XLF 回写
    clean_xlf.py             # 非 UI 文本过滤
    merge_xlf.py             # 合并 XLF
    merge_tmx.py             # 旧翻译记忆合并

glossary/                    # 术语参考
```

## 许可

本项目仅包含翻译数据和构建工具，不包含游戏本体。使用前需自行准备正版游戏文件。
