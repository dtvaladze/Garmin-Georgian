"""Save what Garmin's update catalog says about the AMOLED's font parts: name, version, size, MD5.

Downloads no font. It sends one request with upstream's placeholder device and the public part
numbers from an upstream report, never anything from your watch.
Usage: python -I -X utf8 tools/catalog_metadata.py
Method from georgian-for-garmin (MIT), builder/garmin_fonts/catalog.py.
"""
import json
import sys
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPORT = ROOT / "upstream/georgian-for-garmin/crates/core/tests/reports/issue-33.json"
OUT = ROOT / "docs/evidence/catalog-amoled50.md"
ENDPOINT = "https://omt.garmin.com/api/device-software/v1/updates"
FILE = ("<UpdateFile><PartNumber>{part}</PartNumber><Version><Major>0</Major><Minor>0</Minor></Version>"
        "<Path>Garmin/ExtData</Path><FileName>{file}</FileName></UpdateFile>")
DEVICE = ('<Device xmlns="http://www.garmin.com/xmlschemas/GarminDevice/v2"><Model>'
          "<PartNumber>006-B0000-00</PartNumber><SoftwareVersion>0</SoftwareVersion>"
          "<Description>Research lookup</Description></Model><Id>1</Id>"
          "<MassStorageMode>{files}</MassStorageMode></Device>")


def request(declared):
    xml = DEVICE.format(files="".join(FILE.format(**d) for d in declared))
    body = json.dumps({"IsUserInteractive": False, "GarminDeviceXml": xml}).encode()
    call = urllib.request.Request(ENDPOINT, body, {"Content-Type": "application/json", "Accept": "application/json"})
    with urllib.request.urlopen(call, timeout=60) as response:
        return {u["partNumber"]: u for u in json.load(response)["updates"]}


def render(report, served, day):
    sizes = {f["name"].rsplit(".", 1)[0]: f["bytes"] for f in report["hidden"]["files"]}
    declared = [d for d in report["declared"] if d["path"] == "Garmin/ExtData"]
    lines = [
        "# Garmin catalog: fonts of the Instinct 3 AMOLED 50 mm", "",
        f"Written by `tools/catalog_metadata.py` on {day}. Metadata only; no font was downloaded.",
        "Part list and watch sizes: upstream report #33 (50 mm, 16.12). `–` means the catalog did not serve the part.", "",
        "| Part | Watch version | Catalog version | Watch bytes | Catalog bytes | Catalog MD5 | Catalog name |",
        "|---|---|---|---:|---:|---|---|",
    ]
    for d in sorted(declared, key=lambda d: d["part"]):
        u = served.get(d["part"])
        got = u["deliverable"] if u else {}
        name = (u or {}).get("productName", "–").replace("|", "/")
        lines.append(f"| `{d['part']}` | {d['version']} | {u['version'] if u else '–'} | {sizes.get(d['part'], '–')} | "
                     f"{got.get('sizeInBytes', '–')} | {'`' + got['md5'] + '`' if got.get('md5') else '–'} | {name} |")
    return "\n".join(lines) + "\n"


if __name__ == "__main__":
    import datetime
    report = json.loads(REPORT.read_text(encoding="utf-8"))
    served = request([{"part": d["part"], "file": d["file"]} for d in report["declared"] if d["path"] == "Garmin/ExtData"])
    if not served:
        sys.exit("the catalog returned nothing")
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(render(report, served, datetime.date.today().isoformat()), encoding="utf-8", newline="\n")
    print(f"wrote {OUT.relative_to(ROOT)}: {len(served)} parts served")
