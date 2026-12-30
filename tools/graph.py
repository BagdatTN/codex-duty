from pathlib import Path
import json
from datetime import datetime, timezone
from graphify.detect import detect, save_manifest
from graphify.extract import extract
from graphify.build import build_from_json
from graphify.cluster import cluster, score_all
from graphify.analyze import god_nodes, surprising_connections, suggest_questions
from graphify.report import generate
from graphify.export import to_json

root = Path.cwd()
out = root / "graphify-out"
d = detect(root)
print("Corpus", d.get("total_files"), "files", d.get("total_words"), "words", {k:len(v) for k,v in d["files"].items()}, "sensitive", d.get("skipped_sensitive",[]))
assert d["total_files"] < 500 and d["total_words"] < 2000000
assert all(not d["files"].get(k) for k in ("document","paper","image","video"))
files = [Path(f) for f in d["files"]["code"]]
ast = extract(files,cache_root=root)
print("Failed", ast.get("failed_sources", []))
G = build_from_json(ast, root=str(root), directed=False)
assert len(G)>0
groups=cluster(G)
scores=score_all(G,groups)
labels={}
for k,nodes in groups.items():
    focus=sorted(nodes,key=lambda node:G.degree(node),reverse=True)
    labels[k]=" / ".join(str(G.nodes[n].get("label",n)) for n in focus[:2])
questions=suggest_questions(G,groups,labels)
assert to_json(G,groups,str(out/"graph.json"),community_labels=labels)
report=generate(G,groups,scores,labels,god_nodes(G),surprising_connections(G,groups),d,{"input":0,"output":0},str(root),suggested_questions=questions)
(out/"GRAPH_REPORT.md").write_text(report,encoding="utf-8")
(out/".graphify_labels.json").write_text(json.dumps(labels,ensure_ascii=False),encoding="utf-8")
save_manifest(d["files"],root=root)
(out/"cost.json").write_text(json.dumps({"runs":[{"timestamp":datetime.now(timezone.utc).isoformat(),"files":d["total_files"],"input_tokens":0,"output_tokens":0}],"total_input_tokens":0,"total_output_tokens":0}),encoding="utf-8")
print("Structural only",len(G),"nodes",G.number_of_edges(),"edges")
