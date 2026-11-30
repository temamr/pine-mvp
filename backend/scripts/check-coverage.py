from pathlib import Path
import sys
import xml.etree.ElementTree as ET
files=list(Path(sys.argv[1]).rglob('coverage.cobertura.xml'))
if not files: raise SystemExit('No coverage report found')
report=max(files,key=lambda p:p.stat().st_mtime)
# Business behavior includes HTTP command/query handlers, authentication and media validation,
# as well as domain rules. Exclude migrations and infrastructure, not untested branches.
scope={'Controllers.cs','Models.cs','Security.cs','MediaController.cs','Chat.cs','Offers.cs','MarketplaceEventConsumer.cs','NotificationJobs.cs'}
lines={}
for cls in ET.parse(report).findall('.//class'):
 filename=cls.get('filename','')
 if Path(filename).name in scope:
  for line in cls.findall('./lines/line'):
   key=(filename,line.get('number'))
   lines[key]=lines.get(key,False) or int(line.get('hits','0'))>0
if not lines: raise SystemExit('Business coverage missing')
covered=sum(lines.values()); total=len(lines); ratio=covered/total
print(f'Business behavior line coverage: {ratio:.1%} ({covered}/{total}); scope: {sorted(scope)}')
if ratio<=.60: raise SystemExit('Business logic coverage must exceed 60%')
