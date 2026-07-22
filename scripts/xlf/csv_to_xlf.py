"""将翻译后的 CSV 导入回 XLF，拆分到 xlf_clean/target/。"""

import os
import sys
import csv
import shutil
from xml.etree import ElementTree as ET

NS = 'urn:oasis:names:tc:xliff:document:2.0'
TARGET_DIR = os.path.join(os.path.dirname(__file__), 'xlf_clean', 'target')


def import_csv():
    if len(sys.argv) < 2:
        print('用法: python csv_to_xlf.py <翻译后的CSV>')
        return 1

    csv_path = sys.argv[1]
    if not os.path.exists(csv_path):
        print(f'[ERROR] 文件不存在: {csv_path}')
        return 1

    # 按 source_file 分组
    groups = {}  # source_file -> [{unit_id, segment_id, source, target, context}]
    with open(csv_path, 'r', encoding='utf-8-sig') as f:
        reader = csv.DictReader(f)
        for row in reader:
            sf = row['source_file'].strip()
            groups.setdefault(sf, []).append({
                'unit_id': row['unit_id'].strip(),
                'segment_id': row['segment_id'].strip(),
                'source': row['source'],
                'target': row['target'],
                'context': row.get('context', '').strip(),
            })

    if not groups:
        print('[ERROR] CSV 为空或格式不正确')
        return 1

    # 清空 target 目录
    if os.path.exists(TARGET_DIR):
        shutil.rmtree(TARGET_DIR)
    os.makedirs(TARGET_DIR)

    total_segments = 0
    for fname, segments in sorted(groups.items()):
        # 按 unit_id 分组
        unit_groups = {}
        for s in segments:
            unit_groups.setdefault(s['unit_id'], []).append(s)

        # 构建 XLF
        xliff = ET.Element(f'{{{NS}}}xliff')
        xliff.set('srcLang', 'en-us')
        xliff.set('trgLang', 'zh-cn')
        xliff.set('version', '2.0')

        file_el = ET.SubElement(xliff, f'{{{NS}}}file')
        file_el.set('id', fname.replace('.xlf', ''))

        for uid, segs in unit_groups.items():
            unit_el = ET.SubElement(file_el, f'{{{NS}}}unit')
            unit_el.set('id', uid)
            unit_el.set('xml:space', 'preserve')

            # 添加方法名上下文
            ctx = segs[0].get('context', '')
            if ctx:
                notes_el = ET.SubElement(unit_el, f'{{{NS}}}notes')
                note_el = ET.SubElement(notes_el, f'{{{NS}}}note')
                note_el.set('id', 'methodName')
                note_el.text = ctx

            for s in segs:
                seg_el = ET.SubElement(unit_el, f'{{{NS}}}segment')
                seg_el.set('id', s['segment_id'])

                src_el = ET.SubElement(seg_el, f'{{{NS}}}source')
                src_el.text = s['source']

                tgt = s['target']
                if tgt and tgt.strip() != s['source'].strip():
                    tgt_el = ET.SubElement(seg_el, f'{{{NS}}}target')
                    tgt_el.text = tgt

        total_segments += len(segments)

        out_path = os.path.join(TARGET_DIR, fname)
        tree_out = ET.ElementTree(xliff)
        ET.indent(tree_out, space='  ')
        tree_out.write(out_path, encoding='utf-8', xml_declaration=True)

    print(f'  导入完成: {len(groups)} 个文件, {total_segments} 条 segment → {TARGET_DIR}\\')
    print(f'  运行: python build.py --xlf xlf_clean\\target')
    return 0


if __name__ == '__main__':
    sys.exit(import_csv())
