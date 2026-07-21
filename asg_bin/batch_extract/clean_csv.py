"""从翻译 CSV 中过滤非可翻译内容（hex数据、组件路径、序列化等）。"""

import os
import sys
import csv
import re
from xml.etree import ElementTree as ET


# ── 非可翻译规则 ──────────────────────────────────

def is_junk(source: str) -> bool:
    """返回 True 表示这条不用翻译，应从 CSV 移除。"""

    # 1. hex 序列化数据: XX-XX-XX-XX-XX-XX-XX-XX (8组以上)
    if re.search(r'(?:[0-9A-Fa-f]{2}-){7,}[0-9A-Fa-f]{2}', source):
        return True

    # 2. Unity 颜色常量
    if re.match(r'^Solid\.\w+$', source):
        return True
    if re.match(r'^Color\.\w+$', source):
        return True

    # 3. 序列化布尔标记
    if re.match(r'^(?:True|False)#(?:True|False)', source):
        return True

    # 4. 数字ID#NAME 结构化消息 (如 57767310131202#CMES CB TRIPPED#...)
    if re.match(r'^\d{8,}#[A-Z]', source):
        return True

    # 5. 组件/设备路径: 大写缩写开头, 含点分隔路径
    #    如 CMES.CB  CMPSMU A.ecCpnStaticLoad  PartModel.params
    if (re.match(r'^[A-Z][A-Z0-9 .]+\.\w+', source)
            and not source.startswith('Failed')
            and not source.startswith('Try')
            and not source.startswith('Check')
            and not source.startswith('Cannot')):
        return True

    # 7. 纯系统短名: 大写缩写 + 空格 + 数字 (如 ESCU 1, EDU 2)
    if re.match(r'^(?:CMES|ESCU|EDU|CMPSMU|CMPCU|COMMSU|EMAN|EMI|EPCU|CPV|DEC|DWR|APU)\s*\d*$', source):
        return True

    # 8. 字体路径: FontName.Style.Size (如 SegoeUISymbol.Regular.8)
    if re.match(r'^[A-Z][a-zA-Z]*\.[A-Z]\w*\.?\d*$', source):
        return True

    # 9. 多段点路径(4+段,无空格): Color.BasaltAndDust.Layer.1
    if re.match(r'^[\w.]+\.\w+\.\w+\.\w+$', source) and ' ' not in source:
        return True

    # 10. 测量值: 数字+单位 (20.0 kW, 12 V, 100 m/s, 45°C)
    if re.match(r'^\d+(\.\d+)?\s*[a-zA-Z/°²³²]+$', source):
        return True

    # 11. 无英文字母: 纯数字/符号/emoji (🔧 ┴ 🔃, 6 👥, 100%)
    if source and not re.search(r'[a-zA-Z]', source):
        return True

    # 12. 仅有缩写无完整单词 (≤2字母): =-- t, [🔧↦] ΔV, -888.88 V
    if re.search(r'[a-zA-Z]', source) and not re.search(r'[a-zA-Z]{3,}', source):
        return True

    # 13. 调试日志模板: 含 {0:g3} {1:%h} 等格式占位符
    if re.search(r'\{\d[\d,.:%a-zA-Z-]*\}', source):
        return True

    # 13. 程序内部错误日志, 不需要翻译
    if ('Could not load' in source
            or source.startswith('Failed to load')
            or source.startswith('Failed at')):
        return True

    return False


def main():
    if len(sys.argv) < 2:
        print('用法: python clean_csv.py <输入CSV> [输出CSV]')
        print('  不指定输出则覆盖原文件')
        return 1

    in_path = sys.argv[1]
    out_path = sys.argv[2] if len(sys.argv) > 2 else in_path

    if not os.path.exists(in_path):
        print(f'[ERROR] 文件不存在: {in_path}')
        return 1

    # 读取
    with open(in_path, 'r', encoding='utf-8-sig') as f:
        reader = csv.DictReader(f)
        rows = list(reader)

    total = len(rows)
    fieldnames = reader.fieldnames

    # 过滤
    kept = []
    removed_categories = {}  # reason -> count
    for r in rows:
        src = r['source']
        if is_junk(src):
            # 归类
            if re.search(r'(?:[0-9A-Fa-f]{2}-){7,}[0-9A-Fa-f]{2}', src):
                cat = 'hex数据'
            elif re.match(r'^Solid\.', src):
                cat = 'Unity常量'
            elif re.match(r'^(?:True|False)#', src):
                cat = '序列化标记'
            elif re.match(r'^\d{8,}#', src):
                cat = 'ID结构化消息'
            elif re.match(r'^[A-Z][A-Z0-9 .]+\.\w+', src):
                cat = '组件路径'
            elif re.match(r'^(?:CMES|ESCU|EDU|CMPSMU|CMPCU|COMMSU|EMAN|EMI|EPCU|CPV|DEC|DWR|APU)\s*\d*$', src):
                cat = '系统短名'
            elif re.match(r'^[A-Z][a-zA-Z]*\.[A-Z]\w*\.?\d*$', src):
                cat = '字体路径'
            elif re.match(r'^[\w.]+\.\w+\.\w+\.\w+$', src):
                cat = '多段点路径'
            elif re.match(r'^\d+(\.\d+)?\s*[a-zA-Z/°²³²]+$', src):
                cat = '数字+单位'
            elif not re.search(r'[a-zA-Z]', src):
                cat = '无英文字母'
            elif re.search(r'[a-zA-Z]', src) and not re.search(r'[a-zA-Z]{3,}', src):
                cat = '仅缩写无单词'
            elif re.search(r'\{\d[\d,.:%a-zA-Z-]*\}', src):
                cat = '调试日志模板'
            elif 'Could not load' in src or src.startswith('Failed to load') or src.startswith('Failed at'):
                cat = '内部错误日志'
            else:
                cat = '其他'
            removed_categories[cat] = removed_categories.get(cat, 0) + 1
        elif re.search(r'[\u4e00-\u9fff]', r['target']):
            removed_categories['已有中文翻译'] = removed_categories.get('已有中文翻译', 0) + 1
        else:
            kept.append(r)

    # 按 source 去重
    before_dedup = len(kept)
    seen = set()
    deduped = []
    for r in kept:
        s = r['source']
        if s not in seen:
            seen.add(s)
            deduped.append(r)
    kept = deduped
    dup_count = before_dedup - len(kept)

    # 写出
    with open(out_path, 'w', newline='', encoding='utf-8-sig') as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(kept)

    # 报告
    removed = total - len(kept)
    print(f'  原始: {total} 条')
    print(f'  过滤: {removed} 条 (非翻译 {total-before_dedup} + 重复 {dup_count})')
    print(f'  剩余: {len(kept)} 条')
    print()
    print('  分类:')
    for cat, cnt in sorted(removed_categories.items(), key=lambda x: -x[1]):
        print(f'    {cat}: {cnt}')
    print()
    print(f'  输出: {out_path}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
