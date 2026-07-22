"""Translate the static CSV from English to Chinese for ASG space simulator.

Usage: python translate_csv.py
Input:  xlf_merged_single_static.csv
Output: xlf_merged_single_static_translated.csv
"""
import csv
import re
import os
import sys

CSV_IN = os.path.join(os.path.dirname(__file__), "xlf_merged_single_static.csv")
CSV_OUT = os.path.join(os.path.dirname(__file__), "xlf_merged_single_static_translated.csv")

# ── ASG/Space Simulator Known Terms ──────────────────────────
# Unit/system/part names
TERMS = {
    # Resources
    "ElectricCharge": "电力",
    "Electric charge": "电力",
    "LiquidFuel": "液氢",
    "Liquid fuel": "液氢",
    "Oxidizer": "氧化剂",
    "MonoPropellant": "单组元推进剂",
    "Monopropellant": "单组元推进剂",
    "XenonGas": "氙气",
    "Xenon": "氙",
    "Xenon gas": "氙气",
    "Ore": "矿石",
    "Ablator": "烧蚀材料",
    "Deuterium": "氘",
    "Deuterium fuel": "氘燃料",
    "Helium-3": "氦-3",
    "He3": "氦-3",
    "Hydrogen": "氢",
    "Oxygen": "氧",
    "Nitrogen": "氮",
    "Water": "水",
    "CarbonDioxide": "二氧化碳",
    "CO2": "二氧化碳",

    # Systems
    "RCS": "RCS",
    "SAS": "SAS",
    "TCA": "TCA",
    "ECS": "环控系统",
    "EPS": "电力系统",
    "TCS": "热控系统",
    "GNC": "制导导航控制",
    "ACS": "姿控系统",
    "OMS": "轨道机动系统",
    "RCS thrusters": "RCS推进器",
    "Solar panels": "太阳帆板",
    "Radiator": "散热器",
    "Radiators": "散热器",
    "Battery": "电池",
    "Batteries": "电池组",
    "Fuel cell": "燃料电池",
    "Fuel cells": "燃料电池",
    "Generator": "发电机",
    "RTG": "放射性同位素发电机",
    "Reactor": "反应堆",
    "Nuclear reactor": "核反应堆",
    "Fusion reactor": "聚变反应堆",

    # Flight
    "Altitude": "高度",
    "Velocity": "速度",
    "Speed": "速度",
    "Acceleration": "加速度",
    "Throttle": "节流阀",
    "Thrust": "推力",
    "DeltaV": "ΔV",
    "Delta-V": "ΔV",
    "dV": "ΔV",
    "TWR": "推重比",
    "Mass": "质量",
    "Wet mass": "湿质量",
    "Dry mass": "干质量",
    "Payload": "有效载荷",
    "Payload mass": "有效载荷质量",
    "Stage": "级",
    "Stages": "级数",

    # Navigation
    "Pitch": "俯仰",
    "Yaw": "偏航",
    "Roll": "滚转",
    "Heading": "航向",
    "Bearing": "方位角",
    "Azimuth": "方位角",
    "Elevation": "仰角",
    "Inclination": "轨道倾角",
    "Prograde": "顺向",
    "Retrograde": "逆向",
    "Normal": "法向",
    "Anti-normal": "反法向",
    "Radial": "径向",
    "Anti-radial": "反径向",
    "Apoapsis": "远地点",
    "Periapsis": "近地点",
    "Apogee": "远地点",
    "Perigee": "近地点",
    "Aphelion": "远日点",
    "Perihelion": "近日点",
    "Eccentricity": "离心率",
    "Semi-major axis": "半长轴",
    "Orbit": "轨道",
    "Orbital": "轨道的",
    "Trajectory": "轨迹",
    "Burn": "点火",
    "Maneuver": "机动",
    "Node": "节点",
    "Encounter": "交会",

    # UI
    "Warning": "警告",
    "Caution": "注意",
    "Docked": "已对接",
    "Docking": "对接中",
    "Undocking": "分离中",
    "Docked Inhibit": "对接抑制",
    "Master Warning": "主警告",
    "Master Caution": "主注意",
    "Information": "信息",
    "Electrical": "电气",
    "Disabled": "已禁用",
    "Enabled": "已启用",
    "Error": "错误",
    "Reset": "重置",
    "Status": "状态",
    "Active": "激活",
    "Inactive": "未激活",
    "Armed": "待发",
    "Safe": "安全",
    "Nominal": "正常",
    "Fault": "故障",
    "Failure": "失效",
    "Critical": "严重",
    "Shutter": "遮光板",
    "Render mode": "渲染模式",
    "Renderer": "渲染器",
    "renderer": "渲染器",
    "Frame rate": "帧率",
    "FPS": "帧率",
    "Resolution": "分辨率",
    "Fullscreen": "全屏",
    "Windowed": "窗口",
    "VSync": "垂直同步",
    "Antialiasing": "抗锯齿",
    "Texture quality": "纹理质量",
    "Shadow quality": "阴影质量",
    "Graphics": "图形",
    "Audio": "音频",
    "Volume": "音量",
    "Master volume": "主音量",
    "SFX volume": "音效音量",
    "Music volume": "音乐音量",
    "Language": "语言",
    "Controls": "控制",
    "Key bindings": "按键绑定",
    "Mouse sensitivity": "鼠标灵敏度",
    "Invert Y": "反转Y轴",
    "Camera": "相机",
    "Field of view": "视野",
    "FOV": "视野",

    # Time
    "UT": "宇宙时",
    "Mission time": "任务时间",
    "MET": "任务经过时间",
    "Timestamp": "时间戳",
    "Time scale": "时间倍率",
    "Timewarp": "时间加速",
    "Warp": "加速",
    "Physics warp": "物理加速",
    "Rails warp": "轨道加速",

    # MFD/Panels
    "MFD": "多功能显示器",
    "Map": "地图",
    "Orbit map": "轨道图",
    "Navball": "导航球",
    "HUD": "平视显示器",
    "Display": "显示",
    "Screen": "屏幕",
    "Panel": "面板",
    "Monitor": "监视器",
    "Popup": "弹出窗口",

    # Common UI
    "Save": "保存",
    "Load": "加载",
    "Delete": "删除",
    "Rename": "重命名",
    "Create": "创建",
    "Edit": "编辑",
    "Copy": "复制",
    "Paste": "粘贴",
    "Cut": "剪切",
    "Select": "选择",
    "Deselect": "取消选择",
    "Select all": "全选",
    "Clear": "清除",
    "Confirm": "确认",
    "Cancel": "取消",
    "Apply": "应用",
    "Close": "关闭",
    "Open": "打开",
    "Exit": "退出",
    "Quit": "退出",
    "OK": "确定",
    "Yes": "是",
    "No": "否",
    "On": "开",
    "Off": "关",
    "Auto": "自动",
    "Manual": "手动",
    "Default": "默认",
    "Custom": "自定义",
    "None": "无",
    "All": "全部",
    "Search": "搜索",
    "Filter": "筛选",
    "Sort": "排序",
    "Refresh": "刷新",
    "Update": "更新",
    "Install": "安装",
    "Uninstall": "卸载",
    "Properties": "属性",
    "Settings": "设置",
    "Configuration": "配置",
    "Options": "选项",
    "Help": "帮助",
    "About": "关于",
    "Version": "版本",
    "Progress": "进度",
    "Loading": "加载中",
    "Please wait": "请稍候",

    # Parameters
    "Enabled": "已启用",
    "Disabled": "已禁用",
    "Visible": "可见",
    "Hidden": "隐藏",
    "Locked": "已锁定",
    "Unlocked": "已解锁",
    "Connected": "已连接",
    "Disconnected": "已断开",
    "Attached": "已附加",
    "Detached": "已分离",
    "Deployed": "已展开",
    "Retracted": "已收回",
    "Extended": "已伸出",
    "Open": "打开",
    "Closed": "关闭",

    # Colours
    "Red": "红色",
    "Green": "绿色",
    "Blue": "蓝色",
    "Yellow": "黄色",
    "White": "白色",
    "Black": "黑色",
    "Orange": "橙色",
    "Purple": "紫色",
    "Cyan": "青色",
    "Magenta": "品红",
    "Grey": "灰色",
    "Gray": "灰色",
    "Dark": "深",
    "Light": "浅",

    # Directions
    "Forward": "前",
    "Aft": "后",
    "Port": "左",
    "Starboard": "右",
    "Up": "上",
    "Down": "下",
    "Left": "左",
    "Right": "右",
    "Center": "中心",
    "Top": "顶部",
    "Bottom": "底部",
    "Front": "前面",
    "Back": "后面",
    "Inner": "内侧",
    "Outer": "外侧",
    "Upper": "上部",
    "Lower": "下部",

    # Misc
    "Invalid": "无效",
    "Undefined": "未定义",
    "Unknown": "未知",
    "Empty": "空",
    "Missing": "缺失",
    "Total": "总计",
    "Average": "平均",
    "Minimum": "最小值",
    "Maximum": "最大值",
    "Range": "范围",
    "Limit": "限制",
    "Threshold": "阈值",
    "Factor": "系数",
    "Coefficient": "系数",
    "Efficiency": "效率",
    "Temperature": "温度",
    "Pressure": "压力",
    "Flow rate": "流量",
    "Density": "密度",
    "Volume": "体积",
    "Area": "面积",
    "Length": "长度",
    "Width": "宽度",
    "Height": "高度",
    "Depth": "深度",
    "Diameter": "直径",
    "Radius": "半径",
    "Angle": "角度",
    "Degrees": "度",
}

# Patterns that should NOT be translated (keep English)
NO_TRANSLATE_PATTERNS = [
    re.compile(r'^[A-Z0-9_]{2,}$'),           # ALLCAPS identifiers
    re.compile(r'^\.'),                        # .dotPrefixed fields
    re.compile(r'^[a-z_]\w*$'),               # snake_case identifiers
    re.compile(r'^[a-z]+[A-Z]\w*$'),          # camelCase identifiers
    re.compile(r'^\w+\.\w+'),                  # dot.paths
    re.compile(r'^[A-Z]\w*\.\w+'),            # PascalCase.Paths
    re.compile(r'\{0\}'),                      # format placeholders only
    re.compile(r'^\d'),                        # starts with digit
    re.compile(r'^[⚠️☀⚓⎘]'),                 # emoji/symbol starts
    re.compile(r'^\[.*\]$'),                   # [bracketed] only
    re.compile(r'^[<>]'),                      # arrows
    re.compile(r'^ui_'),                       # ui_ prefixed (sound names)
    re.compile(r'^Segoe'),                     # font names
    re.compile(r'^Solid\.'),                   # Unity color constants
    re.compile(r'^Color\.'),                   # Unity color constants
]


def should_keep_english(source: str) -> bool:
    """Return True if this string should stay in English."""
    for p in NO_TRANSLATE_PATTERNS:
        if p.search(source):
            return True
    return False


def translate_term(source: str) -> str | None:
    """Look up in term dictionary."""
    return TERMS.get(source)


def translate_sentence(source: str) -> str:
    """Translate a sentence/phrase using term substitution + basic rules."""
    # If it's a known term, return directly
    if source in TERMS:
        return TERMS[source]

    # Skip non-translatable
    if should_keep_english(source):
        return source

    # Try exact match (case-insensitive)
    source_lower = source.lower()
    for eng, chn in TERMS.items():
        if eng.lower() == source_lower:
            return chn

    # If contains format placeholders, keep them
    # Translate word by word for phrases
    words = source.split()
    translated_words = []
    for w in words:
        if w in TERMS:
            translated_words.append(TERMS[w])
        elif w.lower() in {k.lower() for k in TERMS}:
            # case-insensitive match
            for k, v in TERMS.items():
                if k.lower() == w.lower():
                    translated_words.append(v)
                    break
        else:
            translated_words.append(w)

    result = " ".join(translated_words).strip()
    return result


def main():
    if not os.path.exists(CSV_IN):
        print(f"[ERROR] Input CSV not found: {CSV_IN}")
        return 1

    with open(CSV_IN, "r", encoding="utf-8-sig") as f:
        rows = list(csv.DictReader(f))

    print(f"Loaded {len(rows)} rows from {os.path.basename(CSV_IN)}")
    fieldnames = list(rows[0].keys()) if rows else [
        "source_file", "unit_id", "segment_id", "source", "target", "context"
    ]

    # Stats
    term_hits = 0
    kept_english = 0
    translated = 0
    already_filled = 0

    for row in rows:
        source = row["source"]
        current_target = row.get("target", "").strip()

        # Already has Chinese translation (from TMX merge)
        if re.search(r'[\u4e00-\u9fff]', current_target):
            already_filled += 1
            continue

        # Skip non-translatable
        if should_keep_english(source):
            row["target"] = source
            kept_english += 1
            continue

        # Known term
        t = translate_term(source)
        if t:
            row["target"] = t
            term_hits += 1
            continue

        # Sentence translation
        t = translate_sentence(source)
        if t and t != source:
            row["target"] = t
            translated += 1
        else:
            # Fallback: copy source as target
            row["target"] = source
            kept_english += 1

    # Write output
    with open(CSV_OUT, "w", newline="", encoding="utf-8-sig") as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)

    print(f"\n  Translation stats:")
    print(f"    Already translated (Chinese target): {already_filled}")
    print(f"    Term dictionary hits: {term_hits}")
    print(f"    Sentence translated: {translated}")
    print(f"    Kept English (code/non-translate): {kept_english}")
    print(f"    Total rows: {len(rows)}")
    print(f"\n  Output: {CSV_OUT}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
