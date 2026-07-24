"""将主 CSV 翻译文件转换为 translations.json（patch-csm 输入格式）。

用法:
  python scripts/csv_to_json.py                        # 默认: scripts/xlf/xlf_merged_single.csv
  python scripts/csv_to_json.py --csv path/to/file.csv
  python scripts/csv_to_json.py --output path/to/translations.json

CSV 格式要求:
  source,target 两列为必须，其余列忽略。
  只导入 target 包含中文且 target ≠ source 的行。
"""

import os
import re
import csv
import json
import sys
from datetime import date

PROJECT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_CSV = os.path.join(PROJECT_ROOT, 'scripts', 'xlf', 'xlf_merged_single.csv')
DEFAULT_OUTPUT = os.path.join(PROJECT_ROOT, 'translations.json')


def csv_to_entries(csv_path: str) -> dict:
    """读 CSV，返回 {source: target} 字典。"""
    entries = {}
    with open(csv_path, 'r', encoding='utf-8-sig') as f:
        reader = csv.DictReader(f)
        for row in reader:
            src = (row.get('source') or '').strip()
            tgt = (row.get('target') or '').strip()
            if not src or not tgt:
                continue
            if src == tgt:
                continue
            if not re.search(r'[\u4e00-\u9fff]', tgt):
                continue
            entries[src] = tgt
    return entries


def main():
    csv_path = DEFAULT_CSV
    output_path = DEFAULT_OUTPUT

    args = sys.argv[1:]
    for i, a in enumerate(args):
        if a == '--csv' and i + 1 < len(args):
            csv_path = os.path.abspath(args[i + 1])
        elif a == '--output' and i + 1 < len(args):
            output_path = os.path.abspath(args[i + 1])

    if not os.path.exists(csv_path):
        print(f'[ERROR] CSV 文件不存在: {csv_path}')
        return 1

    # 加载现有 translations.json（保留运行态翻译等 CSV 外的条目）
    existing = {}
    if os.path.exists(output_path):
        try:
            with open(output_path, 'r', encoding='utf-8') as f:
                existing_data = json.load(f)
            existing = existing_data.get('entries', {})
            print(f'  现有条目: {len(existing)}')
        except Exception as e:
            print(f'  [WARN] 读取现有文件失败: {e}')

    # 从 CSV 读新翻译
    csv_entries = csv_to_entries(csv_path)
    print(f'  CSV 条目: {len(csv_entries)}')

    # 合并: 现有为基底，CSV 覆盖（CSV 更新优先）
    merged = dict(existing)
    merged.update(csv_entries)
    added = len(merged) - len(existing)

    output = {
        'version': 1,
        'updated': date.today().strftime('%Y-%m-%d'),
        'entries': dict(sorted(merged.items())),
    }

    with open(output_path, 'w', encoding='utf-8') as f:
        json.dump(output, f, ensure_ascii=False, indent=2)

    print(f'  合并后:  {len(merged)} 条目 (新增 {added})')
    print(f'  输出:    {output_path}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
