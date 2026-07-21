"""将合并 XLF 导出为 CSV，自动过滤非可翻译内容，可直接用 Excel/WPS 打开翻译。

用法:
  python xlf_to_csv.py <合并XLF> [输出CSV]
  python xlf_to_csv.py xlf_merged_single.xlf
"""

import os
import sys
import csv
import re
from xml.etree import ElementTree as ET

NS = 'urn:oasis:names:tc:xliff:document:2.0'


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

    tree = ET.parse(xlf_path)
    root = tree.getroot()

    units = xpath(root, 'file/body/unit')
    if not units:
        print(f'[ERROR] 未找到任何 unit')
        return 1

    rows = []
    filtered_count = 0
    already_count = 0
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

            # 过滤非可翻译内容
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

            # 已有中文翻译的跳过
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
    if filtered_count:
        print(f'  已自动过滤 {filtered_count} 条非可翻译内容:')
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
