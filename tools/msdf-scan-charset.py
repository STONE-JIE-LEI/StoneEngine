"""扫描工程，提取实际用到的字符（ASCII + 工程内 CJK），写出 MSDF 字符集文件。

用法：python msdf-scan-charset.py <工程目录> <charset 输出文件>
"""
import json
import pathlib
import re
import sys

project = pathlib.Path(sys.argv[1])
charset_file = pathlib.Path(sys.argv[2])

chars = set(chr(c) for c in range(0x20, 0x7F))
chars.update("（）【】「」、，。：；！？—…《》·“”‘’￥％＃＠")


def decode_escapes(text):
    """JSON 里的中文以 \\uXXXX 转义存储；不解码的话子集图集永远收不到界面中文。"""
    if "\\u" not in text:
        return text
    return re.sub(r"\\u([0-9a-fA-F]{4})", lambda m: chr(int(m.group(1), 16)), text)


for root in (project / "Data", project / "CSharpProject-NET8.0"):
    if not root.exists():
        continue
    for p in root.rglob("*"):
        if not p.is_file():
            continue
        suffix = p.suffix.lower()
        try:
            if suffix in (".gui", ".comc", ".json", ".uith", ".lvlset", ".smgproj"):
                text = decode_escapes(p.read_text(encoding="utf-8", errors="ignore"))
                chars.update(ch for ch in text if "\u4e00" <= ch <= "\u9fff")
            elif suffix == ".cs":
                text = decode_escapes(p.read_text(encoding="utf-8", errors="ignore"))
                for m in re.finditer(r'"([^"\\]|\\.)*"', text):
                    chars.update(ch for ch in m.group(0) if "\u4e00" <= ch <= "\u9fff")
        except Exception:
            continue

out = "".join(sorted(chars))
charset_file.write_text(out, encoding="utf-8")
print("[subset] chars=" + str(len(out)))
