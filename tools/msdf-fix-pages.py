"""把 msdf-bmfont 产出的 JSON/PNG 改名并改写 pages，落到工程 Content 目录。

msdf-bmfont 的 JSON 文件名固定为字体的 face 名，PNG 名取 -o 前缀；
本脚本统一成 <name>.json + <name>.png（单页）或 <name>.<i>.png（多页）。

用法：python msdf-fix-pages.py <work 目录> <输出目录> <name>
"""
import json
import pathlib
import shutil
import sys

work = pathlib.Path(sys.argv[1])
outdir = pathlib.Path(sys.argv[2])
name = sys.argv[3]

# 只认"含 chars 字段"的 BMFont JSON：work 目录里还有 package.json 等小文件，不能盲取第一个。
candidates = []
for p in work.glob("*.json"):
    if not p.is_file() or p.stat().st_size < 4096:
        continue
    try:
        data = json.loads(p.read_text(encoding="utf-8"))
    except Exception:
        continue
    if isinstance(data, dict) and data.get("chars"):
        candidates.append((p, data))
if not candidates:
    raise SystemExit("[subset] 找不到 msdf-bmfont 产出的 BMFont JSON（含 chars）")
candidates.sort(key=lambda item: item[0].stat().st_size, reverse=True)
src_json, data = candidates[0]

pages = data.get("pages") or ["subset-msdf.png"]
outdir.mkdir(parents=True, exist_ok=True)
new_pages = []
for i, page in enumerate(pages):
    src = work / page
    if not src.exists():
        raise SystemExit("[subset] 缺少图集页：" + str(src))
    target = name + "_atlas.png" if len(pages) == 1 else name + "_atlas" + str(i) + ".png"
    shutil.copyfile(src, outdir / target)
    new_pages.append(target)

data["pages"] = new_pages
(outdir / (name + ".msdf")).write_text(
    json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8"
)
print("[subset] wrote " + str(outdir / (name + ".msdf"))
      + " pages=" + str(len(new_pages)) + " chars=" + str(len(data.get("chars", []))))
