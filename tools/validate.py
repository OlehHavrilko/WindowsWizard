#!/usr/bin/env python3
"""Офлайн-проверка Playbook/ без запуска AME (docs/BUILD.md §2). Код 0 — можно упаковывать."""
import re, sys, uuid
import xml.etree.ElementTree as ET
from pathlib import Path

for _s in (sys.stdout, sys.stderr):
    try: _s.reconfigure(encoding='utf-8')
    except Exception: pass

root = Path(__file__).resolve().parent.parent / "Playbook"
errors = []
def err(m): errors.append(m)

conf = root / "playbook.conf"
if not conf.exists():
    sys.exit("нет playbook.conf")
try:
    t = ET.parse(conf).getroot()
except ET.ParseError as e:
    sys.exit(f"playbook.conf: {e}")
for k in ("Name", "Username", "UniqueId", "ShortDescription", "Title", "Description", "Details", "Version"):
    if t.findtext(k, "").strip() == "": err(f"playbook.conf: нет {k}")
try: uuid.UUID(t.findtext("UniqueId", ""))
except ValueError: err("playbook.conf: UniqueId не GUID")
if not re.fullmatch(r"\d+(\.\d+){0,2}", t.findtext("Version", "")): err("playbook.conf: неверный Version")

main = root / "Configuration" / "main.yml"
if not main.exists(): err("нет Configuration/main.yml")
else:
    refs = re.findall(r"!task:\s*\{path:\s*'([^']+)'", main.read_text(encoding="utf-8"))
    names = [Path(r).name for r in refs]
    if names != sorted(names): err("порядок !task не совпадает с числовыми префиксами")
    for r in refs:
        if not (root / "Configuration" / r).exists(): err(f"!task: нет файла {r}")
for f in (root / "Configuration").rglob("*.yml"):
    for m in re.findall(r"exe:\s*'([^']+)'", f.read_text(encoding="utf-8")):
        if not (root / "Executables" / m).exists(): err(f"{f.name}: нет Executables/{m}")
png = root / "playbook.png"
if not png.exists(): err("нет playbook.png")
elif png.read_bytes()[16:24] != b"\x00\x00\x01\x00\x00\x00\x01\x00": err("playbook.png должен быть 256x256")

# ISO-путь (D-039): SupportsISO требует ISO/OOBE по D-003 и PLAYBOOK-CONF §4;
# динамические действия не должны попадать в injection (R-04) и обязаны быть явно iso: false.
if t.findtext("SupportsISO", "").strip().lower() == "true":
    iso = t.find("ISO")
    if iso is None or iso.findtext("DisableBitLocker", "").strip().lower() != "true":
        err("SupportsISO: нужен <ISO><DisableBitLocker>true</DisableBitLocker> (D-003)")
    oobe = t.find("OOBE")
    if oobe is None:
        err("SupportsISO: нужен <OOBE> с тремя BulletPoint")
    else:
        bps = oobe.findall("./BulletPoints/BulletPoint")
        if len(bps) != 3: err("OOBE: BulletPoint должно быть ровно три")
        if sorted(b.findtext("Icon", "") for b in bps) != ["Lock", "Privacy", "Rocket"]:
            err("OOBE: иконки BulletPoint — Lock, Privacy, Rocket")
        if oobe.findtext("Internet", "").strip() not in ("Request", "Force"):
            err("OOBE: <Internet> должен быть Request или Force")
    dyn = ("!cmd", "!run", "!powerShell", "!appx", "!scheduledTask", "!taskKill", "!systemPackage")
    for f in (root / "Configuration").rglob("*.yml"):
        for line in f.read_text(encoding="utf-8").splitlines():
            if not any(d in line for d in dyn): continue
            if re.search(r"iso:\s*(true|only)", line):
                err(f"{f.name}: динамическое действие с iso: true/only ломает injection (R-04)")
            elif not re.search(r"iso:\s*false", line):
                err(f"{f.name}: динамическое действие должно быть явно iso: false (D-039)")
txt = " ".join(p.read_text(encoding="utf-8", errors="ignore") for p in root.rglob("*") if p.suffix in (".yml", ".conf"))
for bad in ("Windows Defender", "WinDefend", "Hyper-V", "LxssManager"):
    if bad in txt and "не затрагиваются" not in txt: err(f"запрещённая тема: {bad}")

if errors:
    print("\n".join("ОШИБКА: " + e for e in errors)); sys.exit(1)
print("OK: playbook валиден")
