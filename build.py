"""构建汉化包并输出到输出位置。

用法:
  python build.py                                 # 默认构建（含旧翻译）
  python build.py --xlf <目录>                    # 从指定翻译目录构建
  python build.py --version 20260720              # 指定版本号
   python build.py --game <游戏目录>               # 把需要的文件自动整理到指定目录

输出位置:
   输出位置/ASG_<version>_extended/
   目录内容: ASG_zh.exe + 参考文件中的依赖
"""

import json
import subprocess
import os
import shutil
import sys
from datetime import date

ASM_TOOL_DIR = os.path.join(os.path.dirname(__file__), 'asg_bin', 'asm_tool')
ASM_TOOL = ['dotnet', 'run', '--project', ASM_TOOL_DIR, '--']

RUNTIME_TMX = os.path.join(
    os.path.dirname(__file__),
    'asg-zh-omegat-master', 'omegat_share', 'tm', 'runtime-omegat.tmx'
)

REF_DIR = os.path.join(
    os.path.dirname(__file__),
    '输出位置', '参考文件'
)


def main():
    args = sys.argv[1:]
    xlf_dir = None
    game_dir = None
    version = date.today().strftime('%Y%m%d')

    for i, a in enumerate(args):
        if a == '--xlf' and i + 1 < len(args):
            xlf_dir = args[i + 1]
        elif a == '--game' and i + 1 < len(args):
            game_dir = args[i + 1]
        elif a == '--version' and i + 1 < len(args):
            version = args[i + 1]

    project_root = os.path.dirname(__file__) or '.'
    project_root = os.path.abspath(project_root)
    if xlf_dir is None:
        xlf_dir = os.path.join(project_root, 'asg_bin', 'batch_extract', 'xlf_merged')
    else:
        xlf_dir = os.path.abspath(xlf_dir)

    asm_path = os.path.join(project_root, 'ASG_Slayed.exe')

    if not os.path.exists(asm_path):
        print(f'[ERROR] 未找到主程序: {asm_path}')
        return 1
    if not os.path.isdir(xlf_dir):
        print(f'[ERROR] 未找到 XLF 目录: {xlf_dir}')
        return 1

    output_dir = os.path.join(project_root, '输出位置', f'ASG_{version}_extended')

    print('=== ASG 汉化构建 ===')
    print(f'  主程序:   {asm_path}')
    print(f'  翻译文件: {xlf_dir}')
    print(f'  版本:     {version}')
    print(f'  输出:     {output_dir}')
    print()

    # --- Step 1: 静态翻译注入 ---
    print('>>> [1/3] replace-strings: 字符串级静态翻译替换...')
    cmd = ASM_TOOL + ['replace-strings', asm_path, xlf_dir]
    if os.path.exists(RUNTIME_TMX):
        cmd.append(RUNTIME_TMX)
    ret = subprocess.run(cmd, cwd=ASM_TOOL_DIR)
    if ret.returncode != 0:
        print('[ERROR] replace-strings 失败')
        return ret.returncode

    static_exe = asm_path.replace('.exe', '_static.exe')
    if not os.path.exists(static_exe):
        print(f'[ERROR] replace-strings 未生成 {static_exe}')
        return 1

    # --- Step 2: GetLoc 运行时补丁 ---
    print()
    print('>>> [2/3] patch-csm: GetLoc 运行时补丁...')
    ret = subprocess.run(ASM_TOOL + ['patch-csm', static_exe], cwd=ASM_TOOL_DIR)
    if ret.returncode != 0:
        print('[ERROR] patch-csm 失败')
        return ret.returncode

    static_mod_exe = static_exe.replace('.exe', '_mod.exe')
    zh_exe = os.path.join(project_root, 'ASG_Slayed_zh.exe')
    if os.path.exists(static_mod_exe):
        shutil.move(static_mod_exe, zh_exe)
    else:
        print(f'[ERROR] patch-csm 未生成输出文件')
        return 1
    if os.path.exists(static_exe):
        os.remove(static_exe)

    print(f'  汉化版: {zh_exe}')

    # --- Step 3: 组装输出包 ---
    print()
    print('>>> [3/3] 组装输出包...')

    # 清空输出目录（外层）
    if os.path.exists(output_dir):
        shutil.rmtree(output_dir)
    os.makedirs(output_dir)

    # 内层版本包目录：ASG_<版本>_extended\
    version_dir_name = f'ASG_{version}_extended'
    package_dir = os.path.join(output_dir, version_dir_name)
    os.makedirs(package_dir)

    # 复制参考文件到内层目录
    ref_template = os.path.join(REF_DIR, 'ASG_(1)_extended')
    if os.path.isdir(ref_template):
        for item in os.listdir(ref_template):
            src = os.path.join(ref_template, item)
            dst = os.path.join(package_dir, item)
            if os.path.isdir(src):
                shutil.copytree(src, dst, dirs_exist_ok=True)
            else:
                shutil.copy2(src, dst)
    else:
        print('  [WARN] 未找到参考文件模板，仅输出主程序')

    # 复制汉化版主程序到内层目录
    shutil.copy(zh_exe, os.path.join(package_dir, 'ASG_zh.exe'))
    print(f'  ASG_zh.exe         ← {zh_exe}')

    # 复制 README.txt 到外层目录
    ref_readme = os.path.join(REF_DIR, 'README.txt')
    if os.path.exists(ref_readme):
        shutil.copy(ref_readme, output_dir)
        print(f'  README.txt         ← {ref_readme}')

    # 清理临时文件
    if os.path.exists(zh_exe):
        os.remove(zh_exe)

    print()
    print(f'  输出包: {output_dir}')
    print(f'  内容:')
    for f in sorted(os.listdir(output_dir)):
        fp = os.path.join(output_dir, f)
        if os.path.isdir(fp):
            print(f'    {f}/')
            for sub in sorted(os.listdir(fp)):
                subfp = os.path.join(fp, sub)
                size = os.path.getsize(subfp)
                print(f'      {sub}  ({size:,} bytes)')
        else:
            size = os.path.getsize(fp)
            print(f'    {f}  ({size:,} bytes)')

    # --- 可选：整理文件到指定目录 ---
    if game_dir:
        print()
        print('>>> 整理文件到指定目录...')
        os.makedirs(game_dir, exist_ok=True)
        for item in os.listdir(package_dir):
            src = os.path.join(package_dir, item)
            dst = os.path.join(game_dir, item)
            if os.path.isdir(src):
                shutil.copytree(src, dst, dirs_exist_ok=True)
            else:
                shutil.copy2(src, dst)
        print(f'  已整理到: {game_dir}')
        print(f'  文件: {", ".join(os.listdir(package_dir))}')

    return 0


if __name__ == '__main__':
    exit(main())
