"""合并 xlf_clean/ 下所有 XLF 为单个文件，方便翻译。"""

import os
import re
import sys
from xml.etree import ElementTree as ET

CLEAN_DIR = os.path.join(os.path.dirname(__file__), 'xlf_clean')
OUTPUT = os.path.join(os.path.dirname(__file__), 'xlf_merged_single.xlf')

# XLIFF 2.0 命名空间
NS = 'urn:oasis:names:tc:xliff:document:2.0'
NS_MAP = {'ns0': NS}


def xpath(el, path):
    """兼容 ns0: 前缀"""
    parts = path.split('/')
    result = [el]
    for part in parts:
        tag = part.split(':')[-1]  # strip ns0:
        new_result = []
        for r in result:
            new_result.extend(r.findall(f'{{{NS}}}{tag}'))
        result = new_result
    return result


def get_text(el):
    return el.text or ''


def merge():
    ns = NS
    root = ET.Element(f'{{{ns}}}xliff')
    root.set('srcLang', 'en-us')
    root.set('trgLang', 'zh-cn')
    root.set('version', '2.0')

    file_el = ET.SubElement(root, f'{{{ns}}}file')
    file_el.set('id', 'merged')
    body = ET.SubElement(file_el, f'{{{ns}}}body')

    total_units = 0
    total_files = 0

    # 扫描 xlf_clean
    for fname in sorted(os.listdir(CLEAN_DIR)):
        if not fname.endswith('.xlf'):
            continue
        fpath = os.path.join(CLEAN_DIR, fname)
        try:
            tree = ET.parse(fpath)
        except ET.ParseError:
            print(f'  [WARN] 解析失败: {fname}')
            continue

        xliff = tree.getroot()
        # 提取所有 unit（支持 ns0: 前缀或无前缀）
        units = xpath(xliff, 'file/unit') or xpath(xliff, 'ns0:file/ns0:unit')
        if not units:
            continue

        total_files += 1
        for unit in units:
            # 记录来源文件
            notes = xpath(unit, 'notes')
            if not notes:
                notes_el = ET.SubElement(unit, f'{{{ns}}}notes')
            else:
                notes_el = notes[0]

            # 在 notes 开头插入来源标记
            src_note = ET.Element(f'{{{ns}}}note')
            src_note.set('id', 'sourceFile')
            src_note.text = fname
            notes_el.insert(0, src_note)

            body.append(unit)
            total_units += 1

        # 清理原始文件占位标记
        orig_file_els = xpath(xliff, 'file') or xpath(xliff, 'ns0:file')
        for of in orig_file_els:
            # 如果 file 没有 body 子元素（空文件占位），忽略
            pass

    if total_units == 0:
        print('[ERROR] 未找到任何可翻译的 unit')
        return 1

    # 写入
    tree_out = ET.ElementTree(root)
    ET.indent(tree_out, space='  ')
    tree_out.write(OUTPUT, encoding='utf-8', xml_declaration=True)

    print(f'  合并完成: {total_files} 个文件 → {total_units} 条 segment')
    print(f'  输出: {OUTPUT}')
    return 0


if __name__ == '__main__':
    sys.exit(merge())
