"""Builds Logs/videos.html: every video under Logs/, newest first, grouped by folder (2026-11-28).

python Tools/Gallery/make_gallery.py      rerun after new videos; open Logs/videos.html in a browser
The page only points at the videos, so it stays a few hundred KB.
"""
import datetime
import html
import json
import os
from urllib.parse import quote

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Logs"))
OUT = os.path.join(ROOT, "videos.html")


def collect():
    items = []
    for d, _, files in os.walk(ROOT):
        for f in files:
            if f.lower().endswith((".mp4", ".webm", ".mov")):
                p = os.path.join(d, f)
                rel = os.path.relpath(p, ROOT).replace(os.sep, "/")
                st = os.stat(p)
                folder = os.path.dirname(rel)
                items.append({
                    "src": "/".join(quote(part) for part in rel.split("/")),
                    "name": os.path.splitext(f)[0],
                    "folder": folder.split("/", 1)[1] if "/" in folder else folder,
                    "time": st.st_mtime,
                    "date": datetime.datetime.fromtimestamp(st.st_mtime).strftime("%Y-%m-%d %H:%M"),
                    "mb": round(st.st_size / 1e6, 1),
                })
    items.sort(key=lambda x: -x["time"])
    return items


PAGE = """<!doctype html>
<html lang="bg">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Видеа: Tower Defense</title>
<style>
  :root { color-scheme: light dark; --bg:#f6f5f2; --card:#fff; --ink:#1d1d1b; --muted:#6b6a66; --line:#e3e1dc; --accent:#3b6fd8; }
  @media (prefers-color-scheme: dark) { :root { --bg:#151514; --card:#1f1f1d; --ink:#ecebe7; --muted:#9a9892; --line:#2e2d2a; --accent:#7aa2ff; } }
  * { box-sizing: border-box; }
  body { margin:0; font:15px/1.45 system-ui, "Segoe UI", sans-serif; background:var(--bg); color:var(--ink); }
  header { position:sticky; top:0; z-index:5; background:var(--bg); border-bottom:1px solid var(--line); padding:14px 24px; display:flex; gap:16px; align-items:center; flex-wrap:wrap; }
  h1 { font-size:18px; margin:0; font-weight:600; }
  .count { color:var(--muted); font-variant-numeric:tabular-nums; }
  input, select { font:inherit; padding:7px 10px; border:1px solid var(--line); border-radius:8px; background:var(--card); color:var(--ink); }
  input { flex:1; min-width:200px; max-width:420px; }
  main { padding:20px 24px 60px; }
  h2 { font-size:15px; font-weight:600; margin:28px 0 12px; color:var(--muted); }
  h2 span { font-weight:400; }
  .grid { display:grid; grid-template-columns:repeat(auto-fill, minmax(340px, 1fr)); gap:16px; }
  .card { background:var(--card); border:1px solid var(--line); border-radius:10px; overflow:hidden; }
  video { display:block; width:100%; aspect-ratio:16/9; background:#000; }
  .meta { padding:9px 12px 11px; }
  .name { font-weight:600; word-break:break-word; }
  .sub { color:var(--muted); font-size:13px; font-variant-numeric:tabular-nums; display:flex; gap:10px; flex-wrap:wrap; margin-top:2px; }
  .sub a { color:var(--accent); text-decoration:none; }
  .empty { color:var(--muted); padding:40px 0; }
</style>
</head>
<body>
<header>
  <h1>Видеа</h1>
  <span class="count" id="count"></span>
  <input id="q" type="search" placeholder="Търси по име или папка…">
  <select id="group">
    <option value="date">Подреди: най-новите първо</option>
    <option value="folder">Групирай по папка</option>
  </select>
</header>
<main id="main"></main>
<script>
const VIDEOS = __DATA__;
const main = document.getElementById("main");
const q = document.getElementById("q");
const group = document.getElementById("group");
// Only load a video's first frame when it scrolls into view: hundreds of videos on one page.
const seen = new IntersectionObserver(entries => {
  for (const e of entries) if (e.isIntersecting) { e.target.preload = "metadata"; e.target.src = e.target.dataset.src + "#t=0.5"; seen.unobserve(e.target); }
}, { rootMargin: "600px" });
function card(v) {
  const c = document.createElement("div");
  c.className = "card";
  c.innerHTML = `<video controls preload="none" data-src="${v.src}"></video>
    <div class="meta"><div class="name"></div>
    <div class="sub"><span>${v.date}</span><span>${v.mb} MB</span><span class="folder"></span><a href="${v.src}" target="_blank">отвори</a></div></div>`;
  c.querySelector(".name").textContent = v.name;
  c.querySelector(".folder").textContent = v.folder;
  seen.observe(c.querySelector("video"));
  return c;
}
function section(title, list) {
  const h = document.createElement("h2");
  h.innerHTML = `<span></span>`;
  h.textContent = title + " ";
  const n = document.createElement("span"); n.textContent = `(${list.length})`; h.appendChild(n);
  const g = document.createElement("div"); g.className = "grid";
  list.forEach(v => g.appendChild(card(v)));
  main.append(h, g);
}
function render() {
  main.innerHTML = "";
  const words = q.value.toLowerCase().split(/\\s+/).filter(Boolean);
  const list = VIDEOS.filter(v => words.every(w => (v.name + " " + v.folder).toLowerCase().includes(w)));
  document.getElementById("count").textContent = `${list.length} от ${VIDEOS.length}`;
  if (!list.length) { main.innerHTML = '<div class="empty">Няма видеа с това име.</div>'; return; }
  const by = new Map();
  for (const v of list) {
    const key = group.value === "folder" ? v.folder : v.date.slice(0, 10);
    if (!by.has(key)) by.set(key, []);
    by.get(key).push(v);
  }
  const keys = [...by.keys()];
  if (group.value === "folder") keys.sort((a, b) => a.localeCompare(b));
  for (const k of keys) section(k, by.get(k));
}
q.addEventListener("input", render);
group.addEventListener("change", render);
render();
</script>
</body>
</html>
"""


def main():
    items = collect()
    data = json.dumps(items, ensure_ascii=False).replace("</", "<\\/")
    with open(OUT, "w", encoding="utf-8") as f:
        f.write(PAGE.replace("__DATA__", data))
    print(len(items), "videos ->", OUT)


if __name__ == "__main__":
    main()
