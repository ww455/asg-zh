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

### 部署

将 `ASG_zh.exe`、`RtLocalizer.dll`、`Newtonsoft.Json.dll`、`zh-cn.json` 放入游戏目录，启动即可。

## 翻译

约 **15,800 条** UI 字符串需要翻译（已自动过滤掉 ~55K 代码标识符、路径、格式字符串等无用内容）。

**工作流：**

1. **提取** — `BatchExtract.exe ASG_Slayed.exe asg_bin\batch_extract\xlf_new`
2. **合并旧翻译** — `python asg_bin\batch_extract\merge_tmx.py`
3. **过滤** — `python asg_bin\batch_extract\clean_xlf.py`
4. **翻译** — 用 OmegaT（需 Okapi Filters 插件）打开 `xlf_clean\`，完成后输出到 `xlf_clean\target\`
5. **构建** — `python build.py --xlf xlf_clean\target`

已有翻译记忆（可导入 OmegaT 提高效率）：

- `asg-zh-omegat-master\omegat_share\tm\ui-omegat.tmx` — ~8K 条 UI 翻译
- `asg-zh-omegat-master\omegat_share\tm\runtime-omegat.tmx` — ~2.5K 条运行时翻译

## 技术原理

- **`asm_tool replace-strings`**: 基于 dnlib 遍历 EXE 中所有 `ldstr` 指令，经 9 种安全规则过滤后替换为中文（跳过路径、代码标识符、格式化字符串、I/O 上下文等）
- **`asm_tool patch-csm`**: 对动态生成的字符串（告警、导航参数等）注入 `GetLoc` 运行时调用（98 处补丁）
- **`zh-cn.json`**: 运行时翻译数据（Units 1-7, ~2,500 条），程序启动时通过 `RtLocalizer.dll` 加载
- **`clean_xlf.py`**: 从原始 ~76K 段中过滤出 ~15.8K 条 UI 文本，去除非 UI 内容

## 适配新版本

游戏更新后：

1. 替换 `ASG_Slayed.exe`、更新 `输出位置\参考文件\ASG_(1)_extended\` 中的依赖
2. `python asg_bin\batch_extract\merge_tmx.py` 复用旧翻译
3. `python asg_bin\batch_extract\clean_xlf.py` 生成新翻译文件
4. 用 Beyond Compare 对比新旧 `xlf_clean\`，翻译新增内容
5. `python build.py --version 新版号`

## 项目结构

```
ASG_Slayed.exe              # 游戏主程序（自行准备）
zh-cn.json                  # 运行时翻译数据
build.py                    # 一键构建脚本
asg_bin/
  asm_tool/                 # 字符串替换 + GetLoc 注入工具 (C#, dnlib)
  rtlocalizer/              # 运行时翻译库 (RtLocalizer.dll)
  batch_extract/            # XLF 提取 + 合并 + 清理
    xlf_new/                # 原始提取 (1,175 类型, ~76K 段)
    xlf_merged/             # 合并旧 TMX 翻译后
    xlf_clean/              # 过滤后的可翻译文件 (~15.8K 段)
    merge_tmx.py            # 旧 TMX 匹配合并
    clean_xlf.py            # 非 UI 文本过滤
asg-zh-omegat-master/       # OmegaT 翻译项目
```

## 许可

本项目仅包含翻译数据和构建工具，不包含游戏本体。使用前需自行准备正版游戏文件。
