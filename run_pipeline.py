"""ASG 汉化一键流水线 — 统一自动化入口。

用法:
  python run_pipeline.py                        # 显示帮助
  python run_pipeline.py clean                  # 清理构建中间产物
  python run_pipeline.py merge                  # 合并旧翻译 → 过滤 → 合并为单 XLF
  python run_pipeline.py export-csv             # XLF → CSV（用 Excel/WPS 编辑 target 列）
  python run_pipeline.py import-csv <csv文件>   # CSV → XLF target 目录
  python run_pipeline.py build [--version ...]  # 构建汉化包
  python run_pipeline.py all                    # 全流程: merge → export-csv

典型翻译流程:
  1. python run_pipeline.py export-csv     → 生成 CSV
  2. 用 Excel/WPS 打开 CSV，编辑 target 列
  3. python run_pipeline.py import-csv 路径/xxx.csv  → 导回 XLF
  4. python run_pipeline.py build           → 构建汉化包
"""

import os
import sys
import subprocess
import shutil

PROJECT_ROOT = os.path.dirname(os.path.abspath(__file__))
SCRIPTS_DIR = os.path.join(PROJECT_ROOT, 'scripts', 'xlf')
BUILD_SCRIPT = os.path.join(PROJECT_ROOT, 'build.py')


# ── Helpers ──────────────────────────────────────────────


def run_py(script_path, args=None, cwd=None):
    """运行 Python 脚本并检查返回值。"""
    cmd = [sys.executable, script_path]
    if args:
        cmd.extend(args)
    cwd = cwd or os.path.dirname(script_path)
    print(f'>>> 运行: python {os.path.relpath(script_path, PROJECT_ROOT)} {args or ""}')
    ret = subprocess.run(cmd, cwd=cwd)
    if ret.returncode != 0:
        print(f'[ERROR] 脚本失败 (exit={ret.returncode}): {script_path}')
        sys.exit(ret.returncode)
    return ret.returncode


def run_build(extra_args=None):
    """运行 build.py。"""
    cmd = [sys.executable, BUILD_SCRIPT]
    if extra_args:
        cmd.extend(extra_args)
    print(f'>>> 运行: python build.py {extra_args or ""}')
    ret = subprocess.run(cmd, cwd=PROJECT_ROOT)
    if ret.returncode != 0:
        print(f'[ERROR] 构建失败 (exit={ret.returncode})')
        sys.exit(ret.returncode)
    return ret.returncode


# ── 子命令 ───────────────────────────────────────────────


def cmd_clean():
    """清理构建中间产物。"""
    print('=== 清理构建中间产物 ===')
    patterns = ['__pycache__', '**/__pycache__', '*.pyc']
    for root, dirs, files in os.walk(PROJECT_ROOT):
        # 跳过 .git
        if '.git' in root.split(os.sep):
            continue
        for d in list(dirs):
            if d == '__pycache__':
                path = os.path.join(root, d)
                shutil.rmtree(path, ignore_errors=True)
                print(f'  [del] {os.path.relpath(path, PROJECT_ROOT)}')
        for f in files:
            if f.endswith('.pyc'):
                path = os.path.join(root, f)
                os.remove(path)
                print(f'  [del] {os.path.relpath(path, PROJECT_ROOT)}')

    # 清理 .NET out/ 目录
    out_dirs = [
        os.path.join(PROJECT_ROOT, 'tools', 'asm_tool', 'out'),
        os.path.join(PROJECT_ROOT, 'ILocalizer2-master', 'out'),
    ]
    for d in out_dirs:
        if os.path.isdir(d):
            shutil.rmtree(d, ignore_errors=True)
            print(f'  [del] {os.path.relpath(d, PROJECT_ROOT)}')

    print('  清理完成。')
    return 0


def cmd_merge():
    """合并旧翻译 → 过滤 → 合并为单 XLF。"""
    print('=== 翻译合并与过滤 ===')

    merge_tmx = os.path.join(SCRIPTS_DIR, 'merge_tmx.py')
    clean_xlf = os.path.join(SCRIPTS_DIR, 'clean_xlf.py')
    merge_xlf = os.path.join(SCRIPTS_DIR, 'merge_xlf.py')

    # Step 1: TMX 合并（如有）
    if os.path.exists(merge_tmx):
        print()
        print('>>> [1/3] merge_tmx: 合并旧翻译记忆...')
        run_py(merge_tmx, cwd=SCRIPTS_DIR)
    else:
        print('  [SKIP] merge_tmx.py 不存在，跳过')

    # Step 2: 过滤非 UI 文本
    print()
    print('>>> [2/3] clean_xlf: 过滤非可翻译内容...')
    run_py(clean_xlf, cwd=SCRIPTS_DIR)

    # Step 3: 合并为单文件
    print()
    print('>>> [3/3] merge_xlf: 合并为单文件...')
    run_py(merge_xlf, cwd=SCRIPTS_DIR)

    merged_csv = os.path.join(SCRIPTS_DIR, 'xlf_merged_single.xlf')
    if os.path.exists(merged_csv):
        print(f'  合并输出: {os.path.relpath(merged_csv, PROJECT_ROOT)}')

    print('  合并完成。')
    return 0


def cmd_export_csv():
    """合并 XLF → CSV（用于翻译）。"""
    print('=== 导出 CSV（用于翻译） ===')

    # 先确保有合并 XLF
    merged_xlf = os.path.join(SCRIPTS_DIR, 'xlf_merged_single.xlf')
    if not os.path.exists(merged_xlf):
        print(f'  [INFO] 未找到合并 XLF：{merged_xlf}')
        print('  [INFO] 先运行 merge 步骤...')
        cmd_merge()

    xlf_to_csv = os.path.join(SCRIPTS_DIR, 'xlf_to_csv.py')
    if not os.path.exists(xlf_to_csv):
        print(f'[ERROR] 未找到 xlf_to_csv.py: {xlf_to_csv}')
        return 1

    run_py(xlf_to_csv, args=[merged_xlf], cwd=SCRIPTS_DIR)

    csv_path = merged_xlf.replace('.xlf', '.csv')
    if os.path.exists(csv_path):
        print()
        print(f'  CSV 输出: {os.path.relpath(csv_path, PROJECT_ROOT)}')
        print()
        print('  下一步: 用 Excel/WPS 打开 CSV，编辑 target 列')
        print(f'  完成后: python run_pipeline.py import-csv {os.path.relpath(csv_path, PROJECT_ROOT)}')
    return 0


def cmd_import_csv(csv_path):
    """CSV → XLF target 目录。"""
    print('=== 导入 CSV → XLF ===')

    if not os.path.exists(csv_path):
        print(f'[ERROR] CSV 文件不存在: {csv_path}')
        return 1

    csv_to_xlf = os.path.join(SCRIPTS_DIR, 'csv_to_xlf.py')
    if not os.path.exists(csv_to_xlf):
        print(f'[ERROR] 未找到 csv_to_xlf.py: {csv_to_xlf}')
        return 1

    run_py(csv_to_xlf, args=[csv_path], cwd=SCRIPTS_DIR)

    target_dir = os.path.join(SCRIPTS_DIR, 'xlf_clean', 'target')
    if os.path.isdir(target_dir):
        print()
        print(f'  目标目录: {os.path.relpath(target_dir, PROJECT_ROOT)}')
        print('  下一步: python run_pipeline.py build')
    return 0


def cmd_build(extra_args=None):
    """构建汉化包。"""
    print('=== 构建汉化包 ===')
    return run_build(extra_args)


def cmd_all():
    """全流程: merge → export-csv。"""
    print('=== 全自动流水线 ===')
    cmd_merge()
    cmd_export_csv()
    print()
    print('全流程完成。')
    print()
    print('现在你需要:')
    print('  1. 打开 CSV 文件，编辑 target 列完成翻译')
    print('  2. 运行: python run_pipeline.py import-csv <csv文件>')
    print('  3. 运行: python run_pipeline.py build')
    return 0


def cmd_status():
    """检查当前项目状态。"""
    print('=== 项目状态检查 ===')

    checks = [
        ('游戏主程序', os.path.join(PROJECT_ROOT, 'ASG_Slayed.exe')),
        ('合并 XLF', os.path.join(SCRIPTS_DIR, 'xlf_merged_single.xlf')),
        ('CSV 翻译文件', os.path.join(SCRIPTS_DIR, 'xlf_merged_single.csv')),
        ('XLF target 目录', os.path.join(SCRIPTS_DIR, 'xlf_clean', 'target')),
        ('运行时翻译数据', os.path.join(PROJECT_ROOT, 'zh-cn.json')),
        ('参考文件模板', os.path.join(PROJECT_ROOT, '输出位置', '参考文件', 'ASG_(1)_extended')),
    ]

    all_ok = True
    for label, path in checks:
        exists = os.path.exists(path)
        status = '✓' if exists else '✗'
        if not exists:
            all_ok = False
        print(f'  [{status}] {label}: {os.path.relpath(path, PROJECT_ROOT) if exists else "未找到"}')

    # 统计 xlf_clean 文件数
    xlf_clean = os.path.join(SCRIPTS_DIR, 'xlf_clean')
    if os.path.isdir(xlf_clean):
        xlf_files = [f for f in os.listdir(xlf_clean) if f.endswith('.xlf')]
        print(f'  [i] 可翻译 XLF 文件: {len(xlf_files)} 个')

    print()
    if all_ok:
        print('  所有必要文件就绪。')
    else:
        print('  部分文件缺失，根据需求运行相应的子命令。')
    return 0


# ── 主入口 ───────────────────────────────────────────────


def print_help():
    print(__doc__)


def main():
    args = sys.argv[1:]
    if not args:
        print_help()
        return 0

    cmd = args[0]
    cmd_args = args[1:]

    commands = {
        'clean': cmd_clean,
        'merge': cmd_merge,
        'export-csv': cmd_export_csv,
        'import-csv': lambda: cmd_import_csv(cmd_args[0]) if cmd_args else print('[ERROR] 需要指定 CSV 文件路径'),
        'import': lambda: cmd_import_csv(cmd_args[0]) if cmd_args else print('[ERROR] 需要指定 CSV 文件路径'),
        'build': lambda: cmd_build(cmd_args),
        'all': cmd_all,
        'status': cmd_status,
        'help': print_help,
        '--help': print_help,
    }

    if cmd in commands:
        return commands[cmd]() or 0
    else:
        print(f'[ERROR] 未知子命令: {cmd}')
        print()
        print_help()
        return 1


if __name__ == '__main__':
    sys.exit(main())
