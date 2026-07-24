"""导出未翻译的 UI 字符串为独立 CSV，方便发给 AI 翻译。

用法:
  python scripts/export_untranslated.py                        # 重新提取 + 过滤输出
  python scripts/export_untranslated.py --from-csv <路径>      # 从已有 extracted_strings.csv 过滤

输出:
  scripts/xlf/for_ai_translation.csv  — 只含 likely_ui=yes 且未翻译的字符串
"""

import os
import sys
import csv
import subprocess

PROJECT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASM_TOOL_DIR = os.path.join(PROJECT_ROOT, 'tools', 'asm_tool')
EXTRACTED_CSV = os.path.join(PROJECT_ROOT, 'scripts', 'xlf', 'extracted_strings.csv')
OUTPUT_CSV = os.path.join(PROJECT_ROOT, 'scripts', 'xlf', 'for_ai_translation.csv')


def run_extract_strings():
    """运行 asm_tool extract-strings 命令。"""
    exe_path = os.path.join(PROJECT_ROOT, 'ASG_Slayed.exe')
    if not os.path.exists(exe_path):
        print(f'[ERROR] 未找到主程序: {exe_path}')
        sys.exit(1)

    print('>>> 运行 extract-strings...')
    cmd = ['dotnet', 'run', '--project', ASM_TOOL_DIR, '--',
           'extract-strings', exe_path, EXTRACTED_CSV]
    ret = subprocess.run(cmd, cwd=ASM_TOOL_DIR)
    if ret.returncode != 0:
        print(f'[ERROR] extract-strings 失败 (exit={ret.returncode})')
        sys.exit(ret.returncode)
    print()


def filter_untranslated(from_csv=None):
    """从 extracted CSV 过滤出未翻译的 UI 字符串。"""
    csv_path = from_csv or EXTRACTED_CSV

    if not os.path.exists(csv_path):
        print(f'[ERROR] 未找到 CSV: {csv_path}')
        print('  请先运行 python scripts/export_untranslated.py')
        sys.exit(1)

    rows = []
    with open(csv_path, 'r', encoding='utf-8-sig') as f:
        reader = csv.DictReader(f)
        for row in reader:
            # 只保留 likely UI 且未翻译的字符串
            likely_ui = (row.get('likely_ui') or '').strip()
            in_translations = (row.get('in_translations') or '').strip()
            if likely_ui == 'yes' and in_translations == 'no':
                rows.append(row)

    if not rows:
        print('  没有找到未翻译的 UI 字符串。')
        return

    # 按 occurrences 降序排列（高频优先）
    rows.sort(key=lambda r: int((r.get('occurrences') or 0)), reverse=True)

    with open(OUTPUT_CSV, 'w', encoding='utf-8-sig', newline='') as f:
        writer = csv.writer(f)
        writer.writerow(['source', 'context', 'target'])  # target 列留给 AI 填写
        for row in rows:
            writer.writerow([row['source'], row['context'], ''])

    # 统计
    types = {}
    for row in rows:
        t = row.get('type') or 'unknown'
        types[t] = types.get(t, 0) + 1

    print(f'  输出: {OUTPUT_CSV}')
    print(f'  总计未翻译 UI 字符串: {len(rows)}')
    for t, c in sorted(types.items()):
        print(f'    {t}: {c}')
    print()

    # 展示前 20 条预览
    print('  预览（前 20 条）:')
    for row in rows[:20]:
        ctx = row['context']
        if len(ctx) > 60:
            ctx = ctx[:57] + '...'
        try:
            src = row['source']
            print(f'    "{src}"')
            print(f'      ← {ctx}')
        except UnicodeEncodeError:
            # Console is GBK — replace non-encodable chars with ?
            src = row['source'].encode('gbk', errors='replace').decode('gbk')
            ctx = ctx.encode('gbk', errors='replace').decode('gbk')
            print(f'    "{src}"')
            print(f'      ← {ctx}')
    if len(rows) > 20:
        print(f'    ... 还有 {len(rows) - 20} 条')


def main():
    args = sys.argv[1:]

    if '--from-csv' in args:
        idx = args.index('--from-csv')
        from_csv = args[idx + 1] if idx + 1 < len(args) else None
        filter_untranslated(from_csv)
    elif '--help' in args or '-h' in args:
        print(__doc__)
    else:
        run_extract_strings()
        filter_untranslated()


if __name__ == '__main__':
    main()
