import json, subprocess, urllib.request, urllib.parse, sys
ep = "https://svnasha-cosmos.documents.azure.com"
tok = subprocess.check_output(["az","account","get-access-token","--resource",ep,"--query","accessToken","-o","tsv"],text=True).strip()
auth = urllib.parse.quote("type=aad&ver=1.0&sig=" + tok, safe="")
def q(sql):
    req = urllib.request.Request(f"{ep}/dbs/nasha/colls/logbook/docs", method="POST",
      data=json.dumps({"query": sql, "parameters": []}).encode(),
      headers={"Authorization": auth, "x-ms-version": "2018-12-31",
               "Content-Type": "application/query+json",
               "x-ms-documentdb-isquery": "true",
               "x-ms-documentdb-query-enablecrosspartition": "true",
               "x-ms-max-item-count": "1000"})
    return json.load(urllib.request.urlopen(req))["Documents"]
docs = q("SELECT * FROM c WHERE STARTSWITH(c.id, 'segment:')")
print(len(docs), "segment documents")
keys = set()
for d in docs: keys |= set(d.keys())
print(sorted(k for k in keys if not k.startswith("_")))
def start(d): return d.get("start") or d.get("startedAt") or ""
for d in sorted(docs, key=start)[-4:]:
    print(json.dumps({k:v for k,v in d.items() if not k.startswith("_")}, default=str)[:600])
import datetime
print("---")
for d in sorted(docs, key=start)[-6:]:
    f=lambda ms: datetime.datetime.fromtimestamp(ms/1000, datetime.timezone.utc).strftime("%Y-%m-%d %H:%M")
    print(d["kind"], f(d["start"]), "->", f(d["end"]), "open" if d["open"] else "closed", d.get("stayKind"), d.get("stayKindSource"), d.get("place"), d.get("publicVisible"))
from collections import Counter
print(Counter((d["kind"], d.get("stayKind")) for d in docs))
