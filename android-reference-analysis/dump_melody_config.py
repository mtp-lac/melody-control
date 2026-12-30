import sqlite3,json,pathlib
p=pathlib.Path('F:/Melody driver port/android-reference-analysis')
db=sqlite3.connect('file:'+str(p/'apk/assets/flutter_assets/assets/database/sc_config_default.db')+'?mode=ro',uri=True)
db.row_factory=sqlite3.Row
for table in ['sc_product_info','sc_func_info']:
 rows=[dict(r) for r in db.execute("SELECT * FROM "+table+" WHERE device_name LIKE '%MELODY%'")]
 for row in rows:
  for k,v in row.copy().items():
   if isinstance(v,str) and v[:1] in ['{','[']:
    try: row[k]=json.loads(v)
    except: pass
 out=p/(table+'-melody.json')
 out.write_text(json.dumps(rows,indent=2,ensure_ascii=False),encoding='utf-8')
 print(str(out)); print(out.read_text(encoding='utf-8'))
