# setsettings.py <data.json> key=value ...   (value "null" clears; true/false booleans)
import json, sys, io
p = sys.argv[1]
d = json.load(io.open(p, encoding='utf-8-sig'))
for kv in sys.argv[2:]:
    k, v = kv.split('=', 1)
    d['Settings'][k] = None if v == 'null' else True if v == 'true' else False if v == 'false' else int(v) if v.isdigit() else v
json.dump(d, io.open(p, 'w', encoding='utf-8'))
