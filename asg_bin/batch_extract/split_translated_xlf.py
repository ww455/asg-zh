"""将翻译后的合并 XLF 拆分回 xlf_clean/target/ 下的单文件。"""

import os
import sys
import shutil
from xml.etree import ElementTree as ET

NS = 'urn:oasis:names:tc:xliff:document:2.0'

TARGET_DIR = os.path.join(os.path.dirname(__file__), 'xlf_clean', 'target')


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


def detect_ns(el):
    """从元素 tag 中提取命名空间"""
    tag = el.tag
    if tag.startswith('{'):
        return tag[1:tag.index('}')]
    return NS


def split():
    if len(sys.argv) < 2:
        print('用法: python split_translated_xlf.py <合并后的XLF文件>')
        return 1

    merged_path = sys.argv[1]
    if not os.path.exists(merged_path):
        print(f'[ERROR] 文件不存在: {merged_path}')
        return 1

    tree = ET.parse(merged_path)
    root = tree.getroot()
    ns = detect_ns(root)

    # 提取所有 unit，按 sourceFile note 分组
    units = xpath(root, 'file/body/unit') or xpath(root, 'ns0:file/ns0:body/ns0:unit')
    if not units:
        print(f'[ERROR] 未找到任何 unit')
        return 1

    groups = {}  # sourceFile -> [unit elements]
    for unit in units:
        notes = xpath(unit, 'notes') or xpath(unit, 'ns0:notes')
        source_file = None
        if notes:
            for note in xpath(notes[0], 'note') or xpath(notes[0], 'ns0:note'):
                if note.get('id') == 'sourceFile':
                    source_file = note.text
                    # 移除这个标记 note
                    notes[0].remove(note)
                    break

        if not source_file:
            print(f'  [WARN] unit {unit.get("id")} 缺少 sourceFile note，跳过')
            continue

        groups.setdefault(source_file, []).append(unit)

        # 如果移除 sourceFile 后 notes 空了，也删掉 notes 元素
        if notes and len(notes[0]) == 0:
            unit.remove(notes[0])

    if not groups:
        print('[ERROR] 未找到任何有 sourceFile 标记的 unit')
        return 1

    # 清空 target 目录
    if os.path.exists(TARGET_DIR):
        shutil.rmtree(TARGET_DIR)
    os.makedirs(TARGET_DIR)

    # 按来源文件写出
    for fname, file_units in sorted(groups.items()):
        # 构建与原始 xlf_clean 相同的结构
        xliff = ET.Element(f'{{{ns}}}xliff')
        xliff.set('srcLang', 'en-us')
        xliff.set('trgLang', 'zh-cn')
        xliff.set('version', '2.0')

        file_el = ET.SubElement(xliff, f'{{{ns}}}file')
        file_el.set('id', fname.replace('.xlf', ''))

        for u in file_units:
            file_el.append(u)

        out_path = os.path.join(TARGET_DIR, fname)
        tree_out = ET.ElementTree(xliff)
        ET.indent(tree_out, space='  ')
        tree_out.write(out_path, encoding='utf-8', xml_declaration=True)

    print(f'  拆分完成: {len(groups)} 个文件 → {TARGET_DIR}\\')
    return 0


if __name__ == '__main__':
    sys.exit(split())
