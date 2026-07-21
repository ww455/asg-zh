"""将合并 XLF 导出为 CSV，可直接用 Excel/WPS 打开翻译。"""

import os
import sys
import csv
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
    for unit in units:
        # 提取来源文件和上下文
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

            # 跳过方法边界标记（不是实际翻译内容）
            if seg_id == '__IGNORABLE_method_begin_mark':
                continue

            src_el = xpath(seg, 'source')
            source = src_el[0].text or '' if src_el else ''
            tgt_el = xpath(seg, 'target')
            target = tgt_el[0].text or '' if tgt_el else ''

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

    with open(csv_path, 'w', newline='', encoding='utf-8-sig') as f:
        writer = csv.DictWriter(f, fieldnames=['source_file', 'unit_id', 'segment_id', 'source', 'target', 'context'])
        writer.writeheader()
        writer.writerows(rows)

    print(f'  导出完成: {len(rows)} 条 segment → {csv_path}')
    print(f'  提示: 在 Excel/WPS 中编辑 target 列即可，source 列不要改动')
    return 0


if __name__ == '__main__':
    sys.exit(export())
