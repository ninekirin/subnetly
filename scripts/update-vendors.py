"""Build the offline MAC prefix list from IEEE public registries (Python 3)."""
import csv
import gzip
import io
import re
import sys
from pathlib import Path
from urllib.request import urlopen

registries = {"oui/oui": 6, "oui28/mam": 7, "oui36/oui36": 9, "iab/iab": 9}
vendors = {}
for registry, digits in registries.items():
    if len(sys.argv) == 2:
        data = (Path(sys.argv[1]) / (Path(registry).name + ".csv")).read_bytes()
    else:
        with urlopen(f"https://standards-oui.ieee.org/{registry}.csv", timeout=60) as response:
            data = response.read()
    rows = csv.DictReader(io.StringIO(data.decode("utf-8-sig")))
    for row in rows:
        prefix = row["Assignment"].strip().upper()
        name = " ".join(row["Organization Name"].split())
        if len(prefix) != digits or not re.fullmatch("[0-9A-F]+", prefix) or not name:
            raise ValueError(registry)
        vendors.setdefault(prefix, set()).add(name)
    if rows.line_num < 1000:
        raise ValueError(registry)

target = Path(__file__).resolve().parents[1] / "src/Subnetly/Resources/vendors.tsv.gz"
lines = (key + "\t" + " / ".join(sorted(names)) for key, names in sorted(vendors.items()))
target.write_bytes(gzip.compress("\n".join(lines).encode(), mtime=0))
print(len(vendors), "prefixes")
