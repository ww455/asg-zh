"""将合并 XLF 导出为 CSV，自动过滤非可翻译内容，可直接用 Excel/WPS 打开翻译。

用法:
  python xlf_to_csv.py <合并XLF> [输出CSV]
  python xlf_to_csv.py xlf_merged_single.xlf
"""

import os
import sys
import csv
import re
import json
from xml.etree import ElementTree as ET

NS = 'urn:oasis:names:tc:xliff:document:2.0'

# ── IL 上下文分类结果 ──────────────────────────
CLASSIFY_JSON = os.path.join(os.path.dirname(__file__), '..', '..', 'classify_context.json')
_il_skip_strings: set | None = None


def load_il_classification() -> set:
    """加载 IL 分析结果，返回应跳过的字符串集合（exception_ctor 等可靠信号）"""
    global _il_skip_strings
    if _il_skip_strings is not None:
        return _il_skip_strings

    path = os.path.abspath(CLASSIFY_JSON)
    if not os.path.exists(path):
        print(f'  [INFO] IL classification not found: {path}')
        _il_skip_strings = set()
        return _il_skip_strings

    try:
        with open(path, 'r', encoding='utf-8') as f:
            data = json.load(f)
        # 只取可靠的非 UI 信号: exception_ctor, argument_exception, console_log, debug_log
        reliable = {'exception_ctor', 'argument_exception'}
        skipped = set()
        for item in data.get('skipped_strings', []):
            ctx = item.get('contexts', '')
            if any(r in ctx for r in reliable):
                skipped.add(item['text'])
        _il_skip_strings = skipped
        print(f'  [IL] Loaded {len(skipped)} strings to skip (from classify_context.json)')
    except Exception as e:
        print(f'  [WARN] Failed to load IL classification: {e}')
        _il_skip_strings = set()

    return _il_skip_strings


# ── 断言/验证消息模式 ───────────────────────────
# 这些是 .NET 内部 Debug.Assert / Contract.Requires / throw 的参数，
# 不是面向玩家的 UI 文本
ASSERT_PATTERNS = [
    # ═══════════════════════════════════════════════════
    # 第一层：硬规则（0% 误伤）
    # ═══════════════════════════════════════════════════

    # 路径: 含反斜杠或正斜杠的连续路径
    re.compile(r'\\'),                                   # Windows 路径: SOFTWARE\Microsoft\...
    re.compile(r'/\w+\.\w+'),                            # 类路径: /path/file.ext

    # 以 . 开头的标识符: .sequenceFactory, .transferSolver
    re.compile(r'^\.[a-zA-Z]'),

    # 含 * 通配符: *.amf, Checklists*_??.xml
    re.compile(r'\*'),

    # 全大写无空格（3+字符，允许下划线）: LOAD, SAVE, SETTIMEWARP, RDV
    re.compile(r'^[A-Z][A-Z_]{2,}$'),

    # 文件扩展名
    re.compile(r'\*?\.(amf|wav|txt|xml|cfg|ini|dll|exe|png|jpg|bmp|tga|dds|csv|tmx|log|dat|bin|json|lua|cs|shader|hlsl|xaml|resx|config)\b', re.IGNORECASE),

    # 版权声明
    re.compile(r'©\s*[dD]\.?\s*[cC]\.?\s*el|all rights reserved|copyright\s+\d{4}', re.IGNORECASE),

    # 注册表路径 (全串匹配，兼容前面 \\ 通配)
    re.compile(r'HKEY_'),

    # ═══════════════════════════════════════════════════
    # 第二层：结构规则（95% 安全）
    # ═══════════════════════════════════════════════════

    # 驼峰命名 首字母小写中间大写: maxTransferTimeMult, burnTimeOverPeriod
    re.compile(r'^[a-z]+[A-Z]\w*$'),

    # 帕斯卡命名(复合) 首字母大写且含内部大写: FlightControllerParams, ApproachTask
    # 不会误杀单字: Graphics, System, Error, Warning
    re.compile(r'^[A-Z][a-z]+\w*[A-Z]\w*$'),

    # 下划线命名(行内，2+段): num_nav_legs, pool_of_state_vectors, bp_param
    re.compile(r'\b[a-z]+(?:_[a-z]+)+\b'),

    # 含数字的标识符: Crew1Mass, RVm1100S, CargoMission3
    re.compile(r'\b[A-Za-z]{2,}\d\w*\b'),

    # PascalCase *Index 结尾: ColorFormatIndex, AdapterIndex, ModeIndex
    re.compile(r'\w+Index$'),

    # 架构组件名: Task, Module, Solver, Factory, Toolbox 等
    re.compile(r'\b(Task|Module|Solver|Factory|Toolbox|Service|Provider|Handler|Builder|Manager|Writer|Reader|Processor|Context|Helper|Utility|Extension|Attribute|Option|Config)\b'),

    # 超长无空格连续字符串 (≥21 字符)
    re.compile(r'^[^\s]{21,}$'),

    # ═══════════════════════════════════════════════════
    # 原有断言/验证模式（不变）
    # ═══════════════════════════════════════════════════

    # null/空值验证
    re.compile(r"can't be null"),
    re.compile(r"cannot be null"),
    re.compile(r"can't be null or empty"),
    re.compile(r"must not be null"),

    # must/should 契约断言
    re.compile(r'must be '),
    re.compile(r'must have '),
    re.compile(r'must return '),
    re.compile(r'must (equal|match|not be)\b'),
    re.compile(r'should be '),
    re.compile(r'should have '),

    # Invalid + 类型名 (大写或小写开头, 如 "Invalid FormFactor", "invalid brush")
    re.compile(r'\b[Ii]nvalid\s+[A-Za-z]\w*'),

    # 属性名: Xxx.set (如 "MaxTriangles.set")
    re.compile(r'\w+\.set$'),

    # 属性访问: get_ / set_ 方式调用
    re.compile(r'\w+\.get_\w*'),

    # Xxx enabled/disabled — 状态切换调试消息
    re.compile(r'\b(enabled|disabled)\s*$', re.IGNORECASE),

    # is null / was null — 断言检查
    re.compile(r'\b(is|was) null\b'),

    # should exist / should have been / should contain — 断言
    re.compile(r'\bshould (exist|have|contain|return|be)\b'),

    # 失败/错误日志 (不区分大小写)
    re.compile(r'\bfailed\b', re.IGNORECASE),
    re.compile(r'\b[Cc]ould not\b'),
    re.compile(r'[Uu]nknown format'),
    re.compile(r'\bError\s+in\b', re.IGNORECASE),
    re.compile(r'\bproblem\s+(applying|computing|getting)\b', re.IGNORECASE),

    # 调试信息标记
    re.compile(r'thread\s+id\b', re.IGNORECASE),
    re.compile(r'^\s*<<<'),  # dump 标记

    # 边界检查
    re.compile(r'\btoo large\b'),
    re.compile(r'\btoo many\b'),
    re.compile(r'\bexceeded maximum\b'),

    # 数值/参数错误
    re.compile(r'inconsistent numbers? of'),
    re.compile(r'invalid number of'),

    # 已经由 IL exception_ctor 确认的一些特殊模式
    re.compile(r': not installed'),
    re.compile(r': parent body is null'),
    re.compile(r'not a SharedPerfPoint'),
    re.compile(r'not a PerfPoint'),
    re.compile(r'node was not properly released'),
    re.compile(r'undefined variable'),
    re.compile(r'invalid spec point'),
    re.compile(r'complex log', re.IGNORECASE),

    # 错误日志固定串
    re.compile(r'^Unknown error[:.]', re.IGNORECASE),
    re.compile(r'^Error\s*='),
    re.compile(r'\bPlaySound\b'),

    # 特定内部变量名 (用户提供)
    re.compile(r'^(Release|Graphics|ColorFormatIndex|AdapterIndex|OutputIndex|ModeIndex|MSAACountIndex|MSAAQualityIndex|System|ExtendedLog|SetProcessorAffinity)$'),

    # 数据Key: 大写缩写+连字符+编号: EQPT-B0, CRYO-B0
    re.compile(r'^[A-Z]{2,}-[A-Z][A-Z0-9]+$'),

    # 数据Key: 驼峰.大写缩写+连字符+编号: ThSw.EQPT-B0, ThSw.CRYO-B0
    re.compile(r'^[A-Z][a-zA-Z0-9]+\.[A-Z]{2,}-[A-Z0-9]+$'),

    # 下划线前缀变量: _num, _sys, _jdA_Fault 等
    re.compile(r'^_[a-zA-Z]'),

    # 单字母+下划线前缀变量: s_timeOfLastBeacon, p_nomVoltage, v_suppliesOK
    re.compile(r'^[a-z]_\w+'),

    # bp_param_N 参数变量
    re.compile(r'\bbp_param_\d+'),

    # 双下划线前缀: __sFltNavErr, __sPosB (编译器生成)
    re.compile(r'^__\w'),

    # 函数调用: prnt_numPts(0), prnt_t0(3) 等
    re.compile(r'\b[a-z]\w*\(\d+\)'),

    # 混合 snake_case+PascalCase: sys_gatesAir, sys_airTransient
    re.compile(r'\b[a-z]+_[a-z]+\w*[A-Z]'),

    # 首字全大写+PascalCase: FFTNoiseSamples, YFovDegSetting
    re.compile(r'^[A-Z]{2,}[a-z]\w*[A-Z]\w*$'),

    # 三段点路径(纯标识符): Spc.MilArmorB.Edges
    re.compile(r'^\w+\.\w+\.\w+$'),

    # 两点路径: flFsDomain.Fluidic, lnet.mdlCMES_R, cndsCat.extCond_0
    re.compile(r'^\w+\.\w+$'),

    # 全大写常量+版本标识符: GS_VTF_GTF_33, VS_IA_VCN_2C_Lrp
    re.compile(r'^[A-Z]{2,}_[A-Z]\w*\d'),

    # ALLCAPS_函数名: MI_SetMissionStatus, IRV_PxThNoiseRefTemp
    re.compile(r'^[A-Z]{2,}_[A-Z][a-z]'),

    # 全大写前缀+snake_case: IRV_wavelength_upper, IR_temperature_upper
    re.compile(r'^[A-Z]{2,}_[a-z]'),

    # 全大写+下划线+混合大小写: IRV_HR_Pixels, UVX_HR_PixelSize, PS_GTA_T_C_Pa_F
    re.compile(r'^[A-Z]{2,}_[A-Z_]+[a-z]'),

    # acronym单字PascalCase: PPSDistance, MTBFDamage, UIVolume
    re.compile(r'^[A-Z]{2,}[A-Z][a-z]+\w*$'),

    # lower+digit+Pascal: h2ManCap, o2LeakageRefMass, d2ManCap
    re.compile(r'^[a-z]\d[A-Z][a-z]+\w*[A-Z]'),

    # 化学式前缀PascalCase: O2LeakageRefMass, H2EmaLines, N2MaxOutletFlow
    re.compile(r'^[A-Z]\d[A-Z][a-z]+\w*[A-Z]'),

    # VGPipeline 等流水线资源名
    re.compile(r'^(VGPipeline|TextQuadBatchingTemplate|QuadBatch|PipelineTemplate|ShaderPass)\b'),
]


def is_assertion_string(source: str) -> bool:
    """返回 True = 这条是断言/异常消息，不是游戏 UI"""
    return any(p.search(source) for p in ASSERT_PATTERNS)


def xpath(el, path):
    parts = path.split('/')
    result = [el]
    for part in parts:
        tag = part.split(':')[-1]
        new_result = []
        for r in result:
            new_result.extend(r.findall(f'{{{NS}}}{tag}'))
        result = new_result
    return result


# ── 非可翻译过滤器 ─────────────────────────────

def is_junk(source: str) -> bool:
    """返回 True = 这条不用翻译，从 CSV 移除"""

    # hex 序列化: XX-XX-XX-XX-XX-XX-XX-XX (8组以上)
    if re.search(r'(?:[0-9A-Fa-f]{2}-){7,}[0-9A-Fa-f]{2}', source):
        return True

    # Unity 颜色常量
    if re.match(r'^Solid\.\w+$', source) or re.match(r'^Color\.\w+$', source):
        return True

    # 序列化布尔标记
    if re.match(r'^(?:True|False)#(?:True|False)', source):
        return True

    # 数字ID#NAME 结构化消息
    if re.match(r'^\d{8,}#[A-Z]', source):
        return True

    # 组件/设备路径: 大写缩写开头含点, 如 CMES.CB  PartModel.params
    if (re.match(r'^[A-Z][A-Z0-9 .]+\.\w+', source)
            and not source.startswith('Failed')
            and not source.startswith('Try')
            and not source.startswith('Check')
            and not source.startswith('Cannot')):
        return True

    # 纯系统短名
    if re.match(r'^(?:CMES|ESCU|EDU|CMPSMU|CMPCU|COMMSU|EMAN|EMI|EPCU|CPV|DEC|DWR|APU)\s*\d*$', source):
        return True

    # 字体路径: FontName.Style.Size  (如 SegoeUISymbol.Regular.8)
    if re.match(r'^[A-Z][a-zA-Z]*\.[A-Z]\w*\.?\d*$', source):
        return True

    # 多段点路径(4+段, 无空格): 如 Color.BasaltAndDust.Layer.1
    if re.match(r'^[\w.]+\.\w+\.\w+\.\w+$', source) and ' ' not in source:
        return True

    # 测量值: 数字+单位 (20.0 kW, 12 V, 100 m/s, 45°C)
    if re.match(r'^\d+(\.\d+)?\s*[a-zA-Z/°²³²]+$', source):
        return True

    # 无英文字母: 纯数字/符号/emoji (🔧 ┴ 🔃, 6 👥, 100%)
    if source and not re.search(r'[a-zA-Z]', source):
        return True

    # 仅有缩写无完整单词 (≤2字母): =-- t, [🔧↦] ΔV, -888.88 V, CB ○
    if re.search(r'[a-zA-Z]', source) and not re.search(r'[a-zA-Z]{3,}', source):
        return True

    # 调试日志模板: 含 {0:g3} {1:%h} 等格式占位符 (数字开头的大括号)
    if re.search(r'\{\d[\d,.:%a-zA-Z-]*\}', source):
        return True

    # 程序内部错误日志, 不需要翻译
    if ('Could not load' in source
            or source.startswith('Failed to load')
            or source.startswith('Failed at')):
        return True

    return False


# ── 导出 ───────────────────────────────────────

def export():
    if len(sys.argv) < 2:
        print('用法: python xlf_to_csv.py <合并XLF> [输出CSV]')
        return 1

    xlf_path = sys.argv[1]
    csv_path = sys.argv[2] if len(sys.argv) > 2 else xlf_path.replace('.xlf', '.csv')

    if not os.path.exists(xlf_path):
        print(f'[ERROR] 文件不存在: {xlf_path}')
        return 1

    # 加载 IL 分类结果
    il_skip = load_il_classification()

    tree = ET.parse(xlf_path)
    root = tree.getroot()

    units = xpath(root, 'file/body/unit')
    if not units:
        print(f'[ERROR] 未找到任何 unit')
        return 1

    rows = []
    filtered_count = 0
    already_count = 0
    assert_filtered = 0
    il_filtered = 0
    filter_categories = {}

    for unit in units:
        notes = xpath(unit, 'notes')
        source_file = ''
        method_name = ''
        if notes:
            for note in xpath(notes[0], 'note'):
                if note.get('id') == 'sourceFile':
                    source_file = note.text or ''
                elif note.get('id') == 'methodName':
                    method_name = note.text or ''

        unit_id = unit.get('id', '')

        for seg in xpath(unit, 'segment'):
            seg_id = seg.get('id', '')

            # 跳过方法边界标记
            if seg_id == '__IGNORABLE_method_begin_mark':
                continue

            src_el = xpath(seg, 'source')
            source = src_el[0].text or '' if src_el else ''
            tgt_el = xpath(seg, 'target')
            target = tgt_el[0].text or '' if tgt_el else ''

            # ── 过滤非可翻译内容 ──

            # (A) 已有 is_junk 过滤（hex/路径/数字等）
            if is_junk(source):
                filtered_count += 1
                # 归类统计
                if re.search(r'(?:[0-9A-Fa-f]{2}-){7,}[0-9A-Fa-f]{2}', source):
                    cat = 'hex数据'
                elif re.match(r'^Solid\.', source):
                    cat = 'Unity常量'
                elif re.match(r'^(?:True|False)#', source):
                    cat = '序列化标记'
                elif re.match(r'^\d{8,}#', source):
                    cat = 'ID结构化消息'
                elif re.match(r'^[A-Z][A-Z0-9 .]+\.\w+', source):
                    cat = '组件路径'
                elif re.match(r'^(?:CMES|ESCU|EDU|CMPSMU|CMPCU|COMMSU|EMAN|EMI|EPCU|CPV|DEC|DWR|APU)\s*\d*$', source):
                    cat = '系统短名'
                elif re.match(r'^[A-Z][a-zA-Z]*\.[A-Z]\w*\.?\d*$', source):
                    cat = '字体路径'
                elif re.match(r'^[\w.]+\.\w+\.\w+\.\w+$', source):
                    cat = '多段点路径'
                elif re.match(r'^\d+(\.\d+)?\s*[a-zA-Z/°²³²]+$', source):
                    cat = '数字+单位'
                elif not re.search(r'[a-zA-Z]', source):
                    cat = '无英文字母'
                elif re.search(r'[a-zA-Z]', source) and not re.search(r'[a-zA-Z]{3,}', source):
                    cat = '仅缩写无单词'
                elif re.search(r'\{\d[\d,.:%a-zA-Z-]*\}', source):
                    cat = '调试日志模板'
                elif 'Could not load' in source or source.startswith('Failed to load') or source.startswith('Failed at'):
                    cat = '内部错误日志'
                else:
                    cat = '其他'
                filter_categories[cat] = filter_categories.get(cat, 0) + 1
                continue

            # (B) IL 上下文分析 → exception_ctor
            if source in il_skip:
                il_filtered += 1
                filter_categories['IL-异常构造参数'] = filter_categories.get('IL-异常构造参数', 0) + 1
                continue

            # (C) 断言/验证消息模式
            if is_assertion_string(source):
                assert_filtered += 1
                filter_categories['断言/验证消息'] = filter_categories.get('断言/验证消息', 0) + 1
                continue

            # (D) 已有中文翻译的跳过
            if re.search(r'[\u4e00-\u9fff]', target):
                already_count += 1
                continue

            rows.append({
                'source_file': source_file,
                'unit_id': unit_id,
                'segment_id': seg_id,
                'source': source,
                'target': target,
                'context': method_name,
            })

    if not rows:
        print('[ERROR] 没有可翻译的 segment')
        return 1

    # 按 source 去重，只保留第一次出现的
    before_dedup = len(rows)
    seen = set()
    deduped = []
    for r in rows:
        s = r['source']
        if s not in seen:
            seen.add(s)
            deduped.append(r)
    rows = deduped
    dup_count = before_dedup - len(rows)
    if dup_count:
        print(f'  已去重: 移除 {dup_count} 条重复')

    with open(csv_path, 'w', newline='', encoding='utf-8-sig') as f:
        writer = csv.DictWriter(f, fieldnames=['source_file', 'unit_id', 'segment_id', 'source', 'target', 'context'])
        writer.writeheader()
        writer.writerows(rows)

    print(f'  导出完成: {len(rows)} 条 segment → {csv_path}')
    total_filtered = filtered_count + il_filtered + assert_filtered
    if total_filtered:
        print(f'  已自动过滤 {total_filtered} 条非可翻译内容:')
        for cat, cnt in sorted(filter_categories.items(), key=lambda x: -x[1]):
            print(f'    {cat}: {cnt}')
    if already_count:
        print(f'  已跳过 {already_count} 条已有中文翻译')
    print()
    print(f'  下一步: 用 Excel/WPS 打开 {os.path.basename(csv_path)}，编辑 target 列')
    print(f'  完成后: python csv_to_xlf.py {os.path.basename(csv_path)}')
    return 0


if __name__ == '__main__':
    sys.exit(export())
