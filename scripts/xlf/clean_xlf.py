"""基于 classify-context 输出的 IL 分析结果过滤 XLF 文件。

用法:
  python clean_xlf.py                          # 读取 xlf_merged/, 写入 xlf_clean/
  python clean_xlf.py <源目录> [目标目录]
"""

import os
import sys
import re
import json
import shutil
from xml.etree import ElementTree as ET

NS = "urn:oasis:names:tc:xliff:document:2.0"
ET.register_namespace("", NS)

# ── IL 分类数据 ────────────────────────────
CLASSIFY_JSON = os.path.join(os.path.dirname(__file__), "..", "..", "classify_context.json")

# ── 断言/验证模式过滤（同 xlf_to_csv.py）───
ASSERT_PATTERNS = [
    re.compile(r"\\"),
    re.compile(r"/\w+\.\w+"),
    re.compile(r"^\.[a-zA-Z]"),
    re.compile(r"\*"),
    re.compile(r"^[A-Z][A-Z_]{2,}$"),
    re.compile(r"\*?\.(amf|wav|txt|xml|cfg|ini|dll|exe|png|jpg|bmp|tga|dds|csv|tmx|log|dat|bin|json|lua|cs|shader|hlsl|xaml|resx|config)\b", re.IGNORECASE),
    re.compile(r"©\s*[dD]\.?\s*[cC]\.?\s*el|all rights reserved|copyright\s+\d{4}", re.IGNORECASE),
    re.compile(r"HKEY_"),
    re.compile(r"^[a-z]+[A-Z]\w*$"),
    re.compile(r"^[A-Z][a-z]+\w*[A-Z]\w*$"),
    re.compile(r"\b[a-z]+(?:_[a-z]+)+\b"),
    re.compile(r"\b[A-Za-z]{2,}\d\w*\b"),
    re.compile(r"\w+Index$"),
    re.compile(r"\b(Task|Module|Solver|Factory|Toolbox|Service|Provider|Handler|Builder|Manager|Writer|Reader|Processor|Context|Helper|Utility|Extension|Attribute|Option|Config)\b"),
    re.compile(r"^[^\s]{21,}$"),
    re.compile(r"can't be null"),
    re.compile(r"cannot be null"),
    re.compile(r"can't be null or empty"),
    re.compile(r"must not be null"),
    re.compile(r"must be "),
    re.compile(r"must have "),
    re.compile(r"must return "),
    re.compile(r"must (equal|match|not be)\b"),
    re.compile(r"should be "),
    re.compile(r"should have "),
    re.compile(r"\b[Ii]nvalid\s+[A-Za-z]\w*"),
    re.compile(r"\w+\.set$"),
    re.compile(r"\w+\.get_\w*"),
    re.compile(r"\b(enabled|disabled)\s*$", re.IGNORECASE),
    re.compile(r"\b(is|was) null\b"),
    re.compile(r"\bshould (exist|have|contain|return|be)\b"),
    re.compile(r"\bfailed\b", re.IGNORECASE),
    re.compile(r"\b[Cc]ould not\b"),
    re.compile(r"[Uu]nknown format"),
    re.compile(r"\bError\s+in\b", re.IGNORECASE),
    re.compile(r"\bproblem\s+(applying|computing|getting)\b", re.IGNORECASE),
    re.compile(r"thread\s+id\b", re.IGNORECASE),
    re.compile(r"^\s*<<<"),
    re.compile(r"\btoo large\b"),
    re.compile(r"\btoo many\b"),
    re.compile(r"\bexceeded maximum\b"),
    re.compile(r"inconsistent numbers? of"),
    re.compile(r"invalid number of"),
    re.compile(r": not installed"),
    re.compile(r": parent body is null"),
    re.compile(r"not a SharedPerfPoint"),
    re.compile(r"not a PerfPoint"),
    re.compile(r"node was not properly released"),
    re.compile(r"undefined variable"),
    re.compile(r"invalid spec point"),
    re.compile(r"complex log", re.IGNORECASE),
    re.compile(r"^Unknown error[:.]", re.IGNORECASE),
    re.compile(r"^Error\s*="),
    re.compile(r"\bPlaySound\b"),
    re.compile(r"^(Release|Graphics|ColorFormatIndex|AdapterIndex|OutputIndex|ModeIndex|MSAACountIndex|MSAAQualityIndex|System|ExtendedLog|SetProcessorAffinity)$"),
    re.compile(r"^_[a-zA-Z]"),
    re.compile(r"^[a-z]_\w+"),
    re.compile(r"\bbp_param_\d+"),
    re.compile(r"^__\w"),
    re.compile(r"\b[a-z]\w*\(\d+\)"),
    re.compile(r"\b[a-z]+_[a-z]+\w*[A-Z]"),
    re.compile(r"^[A-Z]{2,}[a-z]\w*[A-Z]\w*$"),
    re.compile(r"^\w+\.\w+\.\w+$"),
    re.compile(r"^\w+\.\w+$"),
    re.compile(r"^[A-Z]{2,}_[A-Z]\w*\d"),
    re.compile(r"^[A-Z]{2,}_[A-Z][a-z]"),
    re.compile(r"^[A-Z]{2,}_[a-z]"),
    re.compile(r"^[A-Z]{2,}_[A-Z_]+[a-z]"),
    re.compile(r"^[A-Z]{2,}[A-Z][a-z]+\w*$"),
    re.compile(r"^[a-z]\d[A-Z][a-z]+\w*[A-Z]"),
    re.compile(r"^[A-Z]\d[A-Z][a-z]+\w*[A-Z]"),
    re.compile(r"^(VGPipeline|TextQuadBatchingTemplate|QuadBatch|PipelineTemplate|ShaderPass)\b"),
]

def is_assertion_string(s):
    return any(p.search(s) for p in ASSERT_PATTERNS)

def is_junk(s):
    # 同 xlf_to_csv.py 的 is_junk 逻辑
    if re.search(r"(?:[0-9A-Fa-f]{2}-){7,}[0-9A-Fa-f]{2}", s):
        return True
    if re.match(r"^Solid\.\w+$", s) or re.match(r"^Color\.\w+$", s):
        return True
    if re.match(r"^(?:True|False)#(?:True|False)", s):
        return True
    if re.match(r"^\d{8,}#[A-Z]", s):
        return True
    if re.match(r"^[A-Z][A-Z0-9 .]+\.\w+", s) and not s.startswith("Failed") and not s.startswith("Try") and not s.startswith("Check") and not s.startswith("Cannot"):
        return True
    if re.match(r"^(?:CMES|ESCU|EDU|CMPSMU|CMPCU|COMMSU|EMAN|EMI|EPCU|CPV|DEC|DWR|APU)\s*\d*$", s):
        return True
    if re.match(r"^[A-Z][a-zA-Z]*\.[A-Z]\w*\.?\d*$", s):
        return True
    if re.match(r"^[\w.]+\.\w+\.\w+\.\w+$", s) and " " not in s:
        return True
    if re.match(r"^\d+(\.\d+)?\s*[a-zA-Z/°²³²]+$", s):
        return True
    if s and not re.search(r"[a-zA-Z]", s):
        return True
    if re.search(r"[a-zA-Z]", s) and not re.search(r"[a-zA-Z]{3,}", s):
        return True
    if re.search(r"\{\d[\d,.:%a-zA-Z-]*\}", s):
        return True
    if "Could not load" in s or s.startswith("Failed to load") or s.startswith("Failed at"):
        return True
    return False


# ── 主过滤函数 ──────────────────────────────

def load_classification():
    """加载 classify_context.json 并返回 (skip_set, keep_set)。"""
    skip_set = set()
    keep_set = set()
    path = os.path.abspath(CLASSIFY_JSON)
    if not os.path.exists(path):
        print(f"  [WARN] IL classification not found: {path}")
        return skip_set, keep_set

    with open(path, "r", encoding="utf-8") as f:
        data = json.load(f)

    # 确认 UI 的字符串：保留
    for item in data.get("confirmed_ui", []):
        keep_set.add(item["text"])
    for item in data.get("ui_and_other", []):
        keep_set.add(item["text"])

    # 仅含非 UI 上下文的字符串：跳过
    # 上下文: exception_ctor, io_method, field_assign, prop_accessor, nameof, console_log, debug_log, assert_debug, assert_contract
    for item in data.get("skipped_strings", []):
        ctx = item.get("contexts", "")
        # 如果字符串是纯非 UI 上下文 → 跳过
        pure_non_ui = all(c in ("exception_ctor","io_method","field_assign","prop_accessor","nameof","console_log","debug_log","assert_debug","assert_contract") for c in ctx.split(","))
        if pure_non_ui:
            skip_set.add(item["text"])

    print(f"  [IL] {len(keep_set)} confirmed UI, {len(skip_set)} confirmed non-UI")
    return skip_set, keep_set


def clean_xlf(src_dir, dst_dir):
    """过滤 src_dir 中所有 XLF 文件，写入 dst_dir。"""
    il_skip, il_keep = load_classification()

    # 确保输出目录存在
    os.makedirs(dst_dir, exist_ok=True)

    xlf_files = sorted(f for f in os.listdir(src_dir) if f.endswith(".xlf"))
    print(f"  源目录: {src_dir} ({len(xlf_files)} XLF 文件)")
    print()

    total_segments = 0
    total_kept = 0
    total_removed = 0
    removed_reasons = {"is_junk": 0, "assert_pattern": 0, "il_skip": 0}

    for fname in xlf_files:
        src_path = os.path.join(src_dir, fname)
        dst_path = os.path.join(dst_dir, fname)

        try:
            tree = ET.parse(src_path)
        except Exception as e:
            print(f"  [WARN] Skipping {fname}: {e}")
            continue

        root = tree.getroot()

        # 收集所有 unit（XLIFF 2.0: file > unit，无 body）
        file_el = root.find(f"{{{NS}}}file")
        if file_el is None:
            continue

        modified = False
        keep_count = 0
        remove_count = 0
        for unit_elem in list(file_el):
            if unit_elem.tag != f"{{{NS}}}unit":
                continue

            total_segs = 0
            removed_segs = 0
            for seg in list(unit_elem.findall(f"{{{NS}}}segment")):
                seg_id = seg.get("id", "")
                src_el = seg.find(f"{{{NS}}}source")
                source = src_el.text or "" if src_el is not None else ""

                # 方法边界标记 — 保留（结构需要）
                if seg_id == "__IGNORABLE_method_begin_mark":
                    continue

                if not source:
                    unit_elem.remove(seg)
                    continue

                total_segs += 1

                # 已有中文翻译 → 保留
                tgt_el = seg.find(f"{{{NS}}}target")
                target = tgt_el.text or "" if tgt_el is not None else ""
                if re.search(r"[\u4e00-\u9fff]", target):
                    continue  # keep

                # 分类确认的 UI → 保留
                if source in il_keep:
                    continue

                # 分类确认的非 UI → 移除
                if source in il_skip:
                    unit_elem.remove(seg)
                    removed_segs += 1
                    removed_reasons["il_skip"] = removed_reasons.get("il_skip", 0) + 1
                    continue

                # 模式过滤
                if is_junk(source):
                    unit_elem.remove(seg)
                    removed_segs += 1
                    removed_reasons["is_junk"] = removed_reasons.get("is_junk", 0) + 1
                    continue
                if is_assertion_string(source):
                    unit_elem.remove(seg)
                    removed_segs += 1
                    removed_reasons["assert_pattern"] = removed_reasons.get("assert_pattern", 0) + 1
                    continue

                # 未知字符串 → 保留（宁多勿少）

            if total_segs == 0 or removed_segs == total_segs:
                # 所有 seg 都被移除 → 删除整个 unit
                file_el.remove(unit_elem)
                modified = True
                remove_count += 1
            elif removed_segs > 0:
                modified = True
                keep_count += 1
            else:
                keep_count += 1

        total_segments += (keep_count + remove_count)
        total_kept += keep_count
        total_removed += remove_count

        if modified:
            tree.write(dst_path, encoding="utf-8", xml_declaration=True)
        else:
            shutil.copy2(src_path, dst_path)

    print(f"  总段数: {total_segments}")
    print(f"  保留:   {total_kept}")
    print(f"  移除:   {total_removed}")
    if removed_reasons:
        print(f"\n  移除原因统计:")
        for reason, count in sorted(removed_reasons.items(), key=lambda x: -x[1]):
            print(f"    {reason}: {count}")


def main():
    project_root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    batch_dir = os.path.join(project_root, "scripts", "xlf")

    if len(sys.argv) >= 2:
        src_dir = sys.argv[1]
    else:
        src_dir = os.path.join(batch_dir, "xlf_merged")

    if len(sys.argv) >= 3:
        dst_dir = sys.argv[2]
    else:
        dst_dir = os.path.join(batch_dir, "xlf_clean")

    if not os.path.isdir(src_dir):
        print(f"[ERROR] 源目录不存在: {src_dir}")
        return 1

    print(f"=== XLF Filter (clean_xlf) ===")
    print()
    clean_xlf(src_dir, dst_dir)
    print()
    print(f"  输出: {dst_dir}")
    return 0


if __name__ == "__main__":
    exit(main())
