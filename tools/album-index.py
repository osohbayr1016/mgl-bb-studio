# -*- coding: utf-8 -*-
"""Албомын PDF (Г1.000-1Г Дэвтэр 1) -> src/MglBbStudio/Resources/album-index.txt  («Албомын дүрэм» цонхны бүрэн текстийн хайлт).

    python tools/album-index.py ["E:\\...\\3.-Г1.000-1Г-Дэвтэр1.pdf"]

Формат (UTF-8, мөр мөрөөр):
    #P <TAB> PDF-ийн хуудас <TAB> бүлэг <TAB> шифр <TAB> гарчиг | гарчиг …
    хэсэг (догол мөр / зургийн бичвэр) — нэг мөр
Хуудасны хүрээний давтагддаг бичвэр (БАГАНА / СУУРЬ … таб, «Хуудас», «Бүх хуудас») орохгүй — эс бөгөөс «суурь» хуудас бүрт таарна.
"""
import io
import os
import re
import sys

import pymupdf

PDF = r"E:\dalai\260202 ЭТАЛОН ЗУРАГ\3.-Г1.000-1Г-Дэвтэр1.pdf"
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "MglBbStudio", "Resources", "album-index.txt")

FRAME = {"БАГАНА", "СУУРЬ", "ХЭРЭГЛЭГДЭХ", "ЭДЛЭХҮҮН", "ДАМНУРУУ", "ХУЧИЛТ", "ХАНА", "ШАТ", "БҮТЭЭЦЛЭЛИЙН", "ШААРДЛАГУУД",
         "ХЭРЭГЛЭГДЭХ ЭДЛЭХҮҮН", "БҮТЭЭЦЛЭЛИЙН ШААРДЛАГУУД", "Хуудас", "Бүх хуудас"}
BOILER = ("БАРИЛГЫН НЭГ МАЯГИЙН БҮТЭЭЦ", "ЭДЛЭХҮҮН БА ХЭСЭГЛЭЛИЙН ЦУВРАЛ", "БАРИЛГЫН ХӨГЖЛИЙН ТӨВ", "ГОСТ ")
SKIP_PAGES = set(range(1, 10))          # нүүр, зургийн жагсаалт — бүх гарчгийг давтдаг тул хайлтыг бохирдуулна
CYR = re.compile(r"[А-Яа-яӨөҮүЁё]{3}")
CODE = re.compile(r"^Г1\.\d+[\w.\-]*")
ITEM = re.compile(r"^(\d+(\.\d+)*[.)]|[а-яa-z]\)|[-–•]|[IVX]+\.)\s")
TAB, NL = chr(9), chr(10)


def decode(s):
    """Шатны хуудсуудын (х.149–197) фонтын ToUnicode хүснэгт эвдэрхий: кирилл үсэг U+01CB.. мужид шилжсэн — буцааж засна."""
    out = []
    for ch in s:
        c = ord(ch)
        if c == 1:
            ch = " "                       # эвдэрхий фонтын зайн тэмдэгт
        elif c == 0x01BD:
            ch = "Ё"
        elif c == 0x020B:
            ch = "ё"
        elif 0x01CB <= c <= 0x020A:
            ch = chr(c + 0x245)
        elif c in (0x0258, 0x0259):
            ch = "Ү"
        elif c == 0x025A:
            ch = "ү"
        elif c in (0x025B, 0x025C):
            ch = chr(c - 0x025B + 0x04E8)  # Ө ө
        out.append(ch)
    return "".join(out)


def clean(s):
    return re.sub(r"\s+", " ", decode(s)).strip()


def is_title(l):
    return bool(len(l) > 12 and l.upper() == l and re.search(r"[А-ЯӨҮ]{4}", l) and not any(b in l for b in BOILER))


FRAME_NS = {f.replace(" ", "") for f in FRAME}


def line_text(l, dx, dy):
    """Мөрийн бичвэр; зайн тэмдэгтгүй фонтод (шатны хуудсууд) үсэг хоорондын завсраар үгийг тусгаарлана."""
    out, prev_end, prev_ch = [], None, " "
    for sp in l["spans"]:
        lim = 0.22 * sp["size"]
        for c in sp["chars"]:
            x0, y0, x1, y1 = c["bbox"]
            pr = [x * dx + y * dy for x in (x0, x1) for y in (y0, y1)]
            a, b = min(pr), max(pr)
            ch = c["c"]
            if prev_end is not None and a - prev_end > lim and ch != " " and prev_ch != " ":
                out.append(" ")
            out.append(ch)
            prev_end, prev_ch = b, ch
    return "".join(out)


def page_passages(page):
    """Хуудасны бичвэрийг унших чиглэлд нь (эргүүлсэн хуудас!) мөр -> эгнээ -> догол мөр болгон нийлүүлнэ."""
    m = page.rotation_matrix
    horiz, other = [], []
    for b in page.get_text("rawdict")["blocks"]:
        if b["type"] != 0:
            continue
        for l in b["lines"]:
            dx, dy = l["dir"]
            t = clean(line_text(l, dx, dy))
            if not t or t.replace(" ", "") in FRAME_NS:
                continue
            rx, ry = dx * m.a + dy * m.c, dx * m.b + dy * m.d
            r = pymupdf.Rect(l["bbox"]) * m
            r.normalize()
            size = l["spans"][0]["size"]
            if rx > 0.99 and abs(ry) < 0.1:
                horiz.append([r.x0, r.y0, r.x1, r.y1, size, t])
            else:
                other.append(t)
    # 1) нэг эгнээний хэсгүүд (тэгшитгэсэн бичвэр үг үгээр тасардаг)
    horiz.sort(key=lambda a: (round(a[1] / 3.0), a[0]))
    rows = []
    for a in horiz:
        p = rows[-1] if rows else None
        if p and abs(p[1] - a[1]) < 2.5 and abs(p[4] - a[4]) < 0.4 and -1 <= a[0] - p[2] < 2.5 * a[4]:
            p[2], p[3], p[5] = a[2], max(p[3], a[3]), p[5] + " " + a[5]
        else:
            rows.append(list(a))
    # 2) эгнээнүүд -> догол мөр (зүүн ирмэг ойролцоо, мөр хоорондын зай бага, ижил фонт)
    rows.sort(key=lambda a: (a[1], a[0]))
    paras, used = [], [False] * len(rows)
    for i, a in enumerate(rows):
        if used[i]:
            continue
        used[i] = True
        cur = list(a)
        title = is_title(a[5])
        while True:
            nxt = -1
            for j in range(i + 1, len(rows)):
                b = rows[j]
                if used[j]:
                    continue
                gap = b[1] - cur[3]
                if gap > 0.9 * cur[4]:
                    break                                  # эгнээнүүд y-ээр эрэмбэлэгдсэн — цаашид ойр эгнээ байхгүй
                if gap < -0.5 * cur[4] or abs(b[4] - cur[4]) > 0.4:
                    continue
                if abs(b[0] - a[0]) > 4 * cur[4]:
                    continue
                if min(b[2], cur[2]) - max(b[0], cur[0]) < 0.3 * min(b[2] - b[0], cur[2] - cur[0]):
                    continue
                if ITEM.match(b[5]) or is_title(b[5]) != title:
                    continue
                nxt = j
                break
            if nxt < 0:
                break
            b = rows[nxt]
            used[nxt] = True
            cur[5] = cur[5][:-1] + b[5] if cur[5].endswith("-") and b[5][:1].islower() else cur[5] + " " + b[5]
            cur[0], cur[2], cur[3] = min(cur[0], b[0]), max(cur[2], b[2]), b[3]
        paras.append(cur[5])
    return paras + other


def main():
    pdf = sys.argv[1] if len(sys.argv) > 1 else PDF
    doc = pymupdf.open(pdf)
    secs = [(t[2], t[1]) for t in doc.get_toc() if t[0] == 1 and re.match(r"^\d", t[1])]
    secs.sort()
    out = io.StringIO()
    n_pages = n_pass = 0
    for i, page in enumerate(doc):
        no = i + 1
        if no in SKIP_PAGES:
            continue
        sec = ""
        for start, name in secs:
            if start <= no:
                sec = name
        code, titles, passages, seen = "", [], [], set()
        for text in page_passages(page):
            if CODE.match(text) and len(text) < 30:
                code = code or text
                continue
            if any(bo in text for bo in BOILER[:3]):
                continue
            if is_title(text) and text not in titles:
                titles.append(text)
            if not CYR.search(text) or text in seen:
                continue
            seen.add(text)
            passages.append(text)
        if not passages and not titles:
            continue
        out.write(TAB.join(["#P", str(no), sec, code, " | ".join(titles)]) + NL)
        for p in passages:
            out.write(p + NL)
        n_pages += 1
        n_pass += len(passages)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline=NL) as f:
        f.write(out.getvalue())
    print("pages %d, passages %d, %d KB -> %s" % (n_pages, n_pass, os.path.getsize(OUT) // 1024, os.path.normpath(OUT)))


if __name__ == "__main__":
    main()
