import json
import sys
from pathlib import Path

try:
    import yaml
except ImportError:
    print("Missing PyYAML. Install with: pip install pyyaml", file=sys.stderr)
    sys.exit(2)

schema_path = Path("schemas/power-sequence.schema.json")
seq_root = Path("data/sequences")

if not schema_path.exists():
    print("Missing schemas/power-sequence.schema.json", file=sys.stderr)
    sys.exit(1)

schema = json.loads(schema_path.read_text(encoding="utf-8-sig"))
required_top = set(schema.get("required", []))
required_meta = set(schema["properties"]["metadata"]["required"])
allowed_classes = set(schema["properties"]["metadata"]["properties"]["device_class"]["enum"])
required_step = set(schema["properties"]["steps"]["items"]["required"])

files = sorted(seq_root.rglob("*.seq.yaml"))
if not files:
    print("No *.seq.yaml files found.")
    sys.exit(1)

errors = []
for f in files:
    data = yaml.safe_load(f.read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict):
        errors.append(f"{f}: root must be mapping")
        continue
    missing = required_top - set(data.keys())
    if missing:
        errors.append(f"{f}: missing top keys {sorted(missing)}")
    meta = data.get("metadata", {})
    missing_meta = required_meta - set(meta.keys())
    if missing_meta:
        errors.append(f"{f}: missing metadata keys {sorted(missing_meta)}")
    if meta.get("device_class") not in allowed_classes:
        errors.append(f"{f}: invalid device_class {meta.get('device_class')}")
    steps = data.get("steps", [])
    if not isinstance(steps, list) or not steps:
        errors.append(f"{f}: steps must be non-empty list")
    else:
        for i, st in enumerate(steps):
            miss_s = required_step - set(st.keys())
            if miss_s:
                errors.append(f"{f} step[{i}]: missing {sorted(miss_s)}")

if errors:
    for e in errors:
        print("ERROR:", e)
    sys.exit(1)

print(f"OK: {len(files)} sequence file(s) passed basic schema check.")
