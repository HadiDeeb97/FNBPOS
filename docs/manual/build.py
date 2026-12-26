"""Makes docs/UniPOS-Manual-en.pdf and docs/UniPOS-Manual-ar.pdf from manual.en.md and manual.ar.md.

    python docs/manual/build.py [en|ar]

Needs Python 3 and Microsoft Edge (or Chrome: set BROWSER to its path). Nothing else to install.

What the text files can hold:
    # Part            ## Chapter            ### Heading
    - bullet          1. numbered step      | table | rows |
    > a tip           >! a warning          **bold**            {F12} a key
    [[Shift.OpenShift]]   the words of a button or page, taken from the app's own texts, so they always match
    [[=any words]]        the same look for words that aren't in the app
    `250 g`               something to type
    !img name | caption | width in %                        one picture from img/<language>
    !row name, name | caption                               pictures side by side
    !dots name | x,y; x,y; ... | caption                    a picture with numbered dots (x and y in %, as in English)
"""
import html, json, os, re, subprocess, sys, tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
STRINGS = ROOT / "src/UniPos.Core/Localization/Strings"
BROWSER = os.environ.get("BROWSER") or next((p for p in (
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe") if os.path.exists(p)), "msedge")
VERSION = re.search(r"<Version>(.+?)</Version>", (ROOT / "Directory.Build.props").read_text("utf-8-sig")).group(1)

WORDS = {
    "en": dict(title="User manual", sub="Point of sale for restaurants, cafés and shops", contents="Contents", version="Version", tip="Tip", warn="Important"),
    "ar": dict(title="دليل الاستخدام", sub="نظام نقاط البيع للمطاعم والمقاهي والمحلات", contents="المحتويات", version="الإصدار", tip="نصيحة", warn="مهم"),
}


def load_texts(lang):
    texts = {}
    for f in STRINGS.glob(f"*.{lang}.json"):
        texts.update(json.loads(f.read_text("utf-8-sig")))
    return texts


def shape(jpg):
    """Width divided by height. Pictures side by side share the page by it, which makes them equally tall."""
    data, at = jpg.read_bytes(), 2
    while data[at + 1] not in (0xC0, 0xC1, 0xC2): at += 2 + int.from_bytes(data[at + 2:at + 4], "big")
    return int.from_bytes(data[at + 7:at + 9], "big") / int.from_bytes(data[at + 5:at + 7], "big")


class Manual:
    def __init__(self, lang):
        self.lang, self.texts, self.toc, self.used = lang, load_texts(lang), [], set()

    def inline(self, s):
        s = html.escape(s, quote=False)
        s = re.sub(r"\[\[(.+?)\]\]", lambda m: f'<b class="ui">{html.escape(self.label(m[1]), quote=False)}</b>', s)
        s = re.sub(r"\{(.+?)\}", r"<kbd>\1</kbd>", s)
        s = re.sub(r"`(.+?)`", r"<code>\1</code>", s)
        return re.sub(r"\*\*(.+?)\*\*", r"<b>\1</b>", s)

    def label(self, key):
        if key.startswith("="): return key[1:]
        if key not in self.texts:
            raise SystemExit(f"manual.{self.lang}.md: the app has no text called {key}")
        # Without the "required" star, the shortcut in brackets, and the colon or dots at the end
        return re.sub(r"\s*(\*|\((F\d+|Del|Esc)\)|:|…)$", "", self.texts[key]).strip()

    def picture(self, name, share=False):
        name = name.strip()
        file = HERE / "img" / self.lang / f"{name}.jpg"
        if not file.exists():
            raise SystemExit(f"manual.{self.lang}.md: there is no picture img/{self.lang}/{name}.jpg")
        self.used.add(name)
        style = f' style="flex-grow:{shape(file):.3f}"' if share else ""
        return f'<img src="img/{self.lang}/{name}.jpg" alt=""{style}>'

    def figure(self, body, caption, cls="", width=None):
        style = f' style="width:{width}%"' if width else ""
        cap = f"<figcaption>{self.inline(caption)}</figcaption>" if caption else ""
        return f'<figure class="{cls}"{style}>{body}{cap}</figure>'

    def body(self, text):
        out, kind, items = [], None, []

        def flush():
            nonlocal kind, items
            if kind == "ul": out.append("<ul>" + "".join(f"<li>{self.inline(i)}</li>" for i in items) + "</ul>")
            if kind == "ol": out.append("<ol>" + "".join(f"<li>{self.inline(i)}</li>" for i in items) + "</ol>")
            if kind == "p": out.append(f"<p>{self.inline(' '.join(items))}</p>")
            if kind in ("tip", "warn"): out.append(f'<div class="{kind}"><b>{WORDS[self.lang][kind]}</b><span>{self.inline(" ".join(items))}</span></div>')
            if kind == "table":
                rows = [[c.strip() for c in r.strip().strip("|").split("|")] for r in items if not re.match(r"^\|[\s\-|]+$", r)]
                cells = lambda r, t: "<tr>" + "".join(f"<{t}>{self.inline(c)}</{t}>" for c in r) + "</tr>"
                out.append(f'<table class="c{len(rows[0])}"><thead>{cells(rows[0], "th")}</thead><tbody>{"".join(cells(r, "td") for r in rows[1:])}</tbody></table>')
            kind, items = None, []

        def add(k, value):
            nonlocal kind
            if kind != k: flush(); kind = k
            items.append(value)

        chapter = 0
        for line in text.splitlines():
            line = line.strip()
            if not line: flush()
            elif line.startswith("### "): flush(); out.append(f"<h3>{self.inline(line[4:])}</h3>")
            elif line.startswith("## "):
                flush(); chapter += 1; plain = re.sub(r"<.+?>", "", self.inline(line[3:]))
                self.toc.append(("chapter", chapter, plain))
                out.append(f'<h2 id="ch{chapter}"><i>{chapter}</i>{plain}</h2>')
            elif line.startswith("# "):
                flush(); self.toc.append(("part", 0, line[2:]))
                out.append(f'<div class="part">{self.inline(line[2:])}</div>')
            elif line.startswith("!img "):
                flush(); name, cap, *w = [x.strip() for x in line[5:].split("|")] + ([] if "|" in line else [""])
                out.append(self.figure(self.picture(name), cap, width=w[0] if w else None))
            elif line.startswith("!row "):
                flush(); names, cap = (line[5:].split("|") + [""])[:2]
                out.append(self.figure("<div>" + "".join(self.picture(n, True) for n in names.split(",")) + "</div>", cap.strip(), "row"))
            elif line.startswith("!dots "):
                flush(); name, dots, cap = [x.strip() for x in line[6:].split("|")]
                points = [tuple(map(float, d.split(","))) for d in dots.split(";")]
                spans = "".join(f'<span style="left:{100 - x if self.lang == "ar" else x}%;top:{y}%">{i}</span>' for i, (x, y) in enumerate(points, 1))
                out.append(self.figure(f"<div>{self.picture(name)}{spans}</div>", cap, "dots"))
            elif line.startswith(">!"): add("warn", line[2:].strip())
            elif line.startswith(">"): add("tip", line[1:].strip())
            elif line.startswith("|"): add("table", line)
            elif line.startswith("- "): add("ul", line[2:])
            elif re.match(r"\d+\. ", line): add("ol", line.split(". ", 1)[1])
            else: add("p", line)
        flush()
        return "\n".join(out)

    def page(self, pages):
        w = WORDS[self.lang]
        body = self.body(self.source)
        toc = "".join(f'<div class="tp">{t}</div>' if k == "part" else
                      f'<a href="#ch{n}"><i>{n}</i><span>{t}</span><em></em><b>{pages.get(n, "")}</b></a>' for k, n, t in self.toc)
        logo = (HERE.parent / "logo.svg").read_text("utf-8")
        logo = logo[logo.index("<svg"):]
        return f"""<!doctype html><html lang="{self.lang}" dir="{'rtl' if self.lang == 'ar' else 'ltr'}"><head><meta charset="utf-8">
<title>UniPOS - {w['title']}</title><link rel="stylesheet" href="manual.css"></head><body>
<section class="cover">{logo}<h1>UniPOS</h1><p>{w['title']}</p><small>{w['sub']}</small><footer>{w['version']} {VERSION}</footer></section>
<section class="toc"><h2 class="plain">{w['contents']}</h2>{toc}</section>
{body}</body></html>"""

    def print(self, pages):
        """The PDF as bytes. The browser reports success even when it wrote nothing, so it prints to a new, empty place."""
        self.toc = []
        source = HERE / f".manual.{self.lang}.html"
        source.write_text(self.page(pages), "utf-8")
        try:
            with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as profile:
                pdf = Path(profile) / "manual.pdf"
                subprocess.run([BROWSER, "--headless", "--disable-gpu", f"--user-data-dir={profile}", "--no-pdf-header-footer",
                                "--generate-pdf-document-outline", "--virtual-time-budget=10000",
                                f"--print-to-pdf={pdf}", source.as_uri()], check=True, capture_output=True, timeout=120)
                if not pdf.exists(): raise SystemExit("The browser made no PDF. Try again.")
                return pdf.read_bytes()
        finally:
            source.unlink()

    def build(self):
        self.source = (HERE / f"manual.{self.lang}.md").read_text("utf-8")
        target = HERE.parent / f"UniPOS-Manual-{self.lang}.pdf"
        # Twice: the second time with the page numbers in the contents.
        target.write_bytes(self.print(chapter_pages(self.print({}))))
        unused = sorted({p.stem for p in (HERE / "img" / self.lang).glob("*.jpg")} - self.used)
        print(f"{target.name}: {len(self.toc)} entries, {target.stat().st_size / 1e6:.1f} MB", f"(pictures not used: {', '.join(unused)})" if unused else "")


def chapter_pages(pdf):
    """Which page each chapter starts on, read from the links in the finished PDF."""
    kids = {}
    objects = {int(m[1]): m[2] for m in re.finditer(rb"(?:^|\n)(\d+) 0 obj\s*(.*?)\s*endobj", pdf, re.S)}
    root = next(n for n, o in objects.items() if b"/Type /Pages" in o and b"/Parent" not in o)

    def walk(n):
        o = objects[n]
        if b"/Type /Pages" not in o:
            kids[n] = len(kids) + 1
            return
        for k in re.findall(rb"(\d+) 0 R", re.search(rb"/Kids\s*\[(.*?)\]", o, re.S)[1]): walk(int(k))
    walk(root)
    pages = {int(m[1]): kids[int(m[2])] for m in re.finditer(rb"[/(]ch(\d+)\)?\s*\[\s*(\d+) 0 R", pdf) if int(m[2]) in kids}
    if not pages: raise SystemExit("The chapter pages couldn't be read from the PDF.")
    return pages


if __name__ == "__main__":
    for language in sys.argv[1:] or ["en", "ar"]:
        Manual(language).build()
