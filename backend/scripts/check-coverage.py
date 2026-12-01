from argparse import ArgumentParser
from pathlib import Path
import xml.etree.ElementTree as ET

parser = ArgumentParser()
parser.add_argument("directory", type=Path)
parser.add_argument("--unit", action="store_true")
args = parser.parse_args()
reports = sorted(args.directory.rglob("coverage.cobertura.xml"), key=lambda path: path.stat().st_mtime)
if not reports:
    raise SystemExit("No coverage report found")

# Include the pure domain rules and validators in the unit-only run.
# The complete suite also covers HTTP commands and database operations.
unit_classes = {"Pine.WebApi.ListingRules", "Pine.Worker.NotificationContent"}
business_files = {
    "Chat.cs", "Controllers.cs", "MarketplaceEventConsumer.cs", "MediaController.cs",
    "Models.cs", "NotificationJobs.cs", "Offers.cs", "Security.cs",
}
covered_lines = {}
for cls in ET.parse(reports[-1]).findall(".//class"):
    filename = cls.attrib["filename"]
    class_name = cls.attrib["name"]
    if args.unit:
        if class_name == "Pine.WebApi.MediaController":
            lines = cls.findall("./methods/method[@name='ImageType']/lines/line")
        elif class_name in unit_classes:
            lines = cls.findall("./lines/line")
        else:
            continue
    elif Path(filename).name in business_files:
        lines = cls.findall("./lines/line")
    else:
        continue
    for line in lines:
        key = (filename, line.attrib["number"])
        covered_lines[key] = covered_lines.get(key, False) or int(line.attrib["hits"]) > 0

label = "Unit business rules" if args.unit else "Business behavior (full suite)"
if not covered_lines:
    raise SystemExit(f"{label} coverage missing")
covered, total = sum(covered_lines.values()), len(covered_lines)
ratio = covered / total
print(f"{label} line coverage: {ratio:.1%} ({covered}/{total})")
if ratio <= .60:
    raise SystemExit(f"{label} coverage must exceed 60%")
