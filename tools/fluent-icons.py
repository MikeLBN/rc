#!/usr/bin/env python3
"""Builds src/FluentIcons.cs and shell/fluent_icons.h from Microsoft's Fluent UI System Icons (MIT).

Only the icons listed below are fetched and embedded. Each SVG path is rewritten as absolute M/L/C/Z commands
(arcs and quadratic curves become cubic curves), so the C# side can build a GraphicsPath and the C++ side
(rc-shell.dll's menu icons) can fill it with its own tiny rasterizer. Run from the repository root:
    python3 tools/fluent-icons.py
"""
import math, re, sys, urllib.request, xml.etree.ElementTree as ET

BASE = "https://raw.githubusercontent.com/microsoft/fluentui-system-icons/main/assets"

# icons rc draws (C#), and the subset rc-shell.dll needs (C++)
ICONS = [
    "copy_20_regular", "copy_20_filled", "folder_arrow_right_20_regular", "folder_arrow_right_20_filled",
    "archive_20_regular", "archive_20_filled", "link_20_regular", "link_20_filled",
    "dismiss_16_regular", "checkmark_circle_16_filled", "dismiss_circle_16_filled", "warning_16_filled",
    "play_16_filled", "circle_small_20_filled", "checkmark_16_regular", "chevron_down_16_regular",
    "chevron_right_16_regular", "folder_16_regular", "document_16_regular",
]
# the website's icons, in the order they appear in docs/index.html (download button, section links, feature cards)
WEBSITE = [
    "arrow_download_16_regular", "data_trending_16_regular", "shield_checkmark_16_regular", "folder_16_regular", "grid_16_regular",
    "data_trending_16_regular", "pause_16_regular", "text_bullet_list_ltr_16_regular", "top_speed_16_regular",
    "warning_16_regular", "folder_arrow_right_16_regular", "lock_closed_16_regular", "archive_16_regular",
    "cursor_click_20_regular", "star_16_regular", "folder_open_16_regular", "window_console_20_regular",
    "weather_moon_16_regular", "shield_16_regular", "arrow_sync_16_regular", "flash_16_regular", "arrow_download_16_regular",
]
SHELL = ["copy_20_regular", "folder_arrow_right_20_regular", "link_20_regular", "archive_20_regular"]

def folder(name):
    base = re.sub(r"_\d+_(regular|filled)$", "", name)
    return " ".join(w.upper() if w in ("ltr", "rtl") else w.capitalize() for w in base.split("_"))

def fetch(name):
    url = "%s/%s/SVG/ic_fluent_%s.svg" % (BASE, folder(name).replace(" ", "%20"), name)
    with urllib.request.urlopen(url) as r:
        return r.read().decode("utf-8")

TOKEN = re.compile(r"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")

def arc_to_cubics(x1, y1, rx, ry, phi, fa, fs, x2, y2):
    """SVG arc (endpoint form) to cubic Bezier segments: returns [(c1x,c1y,c2x,c2y,x,y), ...]."""
    if rx == 0 or ry == 0: return [(x1, y1, x2, y2, x2, y2)]
    rx, ry = abs(rx), abs(ry)
    phi = math.radians(phi); cp, sp = math.cos(phi), math.sin(phi)
    dx, dy = (x1 - x2) / 2, (y1 - y2) / 2
    x1p, y1p = cp * dx + sp * dy, -sp * dx + cp * dy
    lam = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry)
    if lam > 1: s = math.sqrt(lam); rx *= s; ry *= s
    num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p
    den = rx * rx * y1p * y1p + ry * ry * x1p * x1p
    co = math.sqrt(max(0, num / den)) if den else 0
    if fa == fs: co = -co
    cxp, cyp = co * rx * y1p / ry, -co * ry * x1p / rx
    cx, cy = cp * cxp - sp * cyp + (x1 + x2) / 2, sp * cxp + cp * cyp + (y1 + y2) / 2
    def ang(ux, uy, vx, vy):
        a = math.atan2(ux * vy - uy * vx, ux * vx + uy * vy)
        return a
    t1 = ang(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry)
    dt = ang((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry)
    if not fs and dt > 0: dt -= 2 * math.pi
    elif fs and dt < 0: dt += 2 * math.pi
    n = max(1, int(math.ceil(abs(dt) / (math.pi / 2) - 1e-9)))
    d = dt / n; k = 4 / 3 * math.tan(d / 4)
    out = []; t = t1
    def pt(a): return (cx + rx * math.cos(a) * cp - ry * math.sin(a) * sp, cy + rx * math.cos(a) * sp + ry * math.sin(a) * cp)
    def dv(a): return (-rx * math.sin(a) * cp - ry * math.cos(a) * sp, -rx * math.sin(a) * sp + ry * math.cos(a) * cp)
    for _ in range(n):
        p0, p3 = pt(t), pt(t + d); d0, d3 = dv(t), dv(t + d)
        out.append((p0[0] + k * d0[0], p0[1] + k * d0[1], p3[0] - k * d3[0], p3[1] - k * d3[1], p3[0], p3[1]))
        t += d
    return out

def normalize(d):
    """Path data to a list of ('M',x,y) ('L',x,y) ('C',x1,y1,x2,y2,x,y) ('Z',)."""
    toks = TOKEN.findall(d); i = 0; out = []
    x = y = sx = sy = 0.0; lc = None; cmd = None; prev = None
    def num():
        nonlocal i
        v = float(toks[i]); i += 1; return v
    while i < len(toks):
        if re.match(r"[A-Za-z]", toks[i]): cmd = toks[i]; i += 1
        elif cmd is None: raise ValueError("path starts with a number")
        rel = cmd.islower(); c = cmd.upper()
        ox, oy = (x, y) if rel else (0.0, 0.0)
        if c == "M":
            x, y = ox + num(), oy + num(); sx, sy = x, y; out.append(("M", x, y)); cmd = "l" if rel else "L"; lc = None
        elif c == "L": x, y = ox + num(), oy + num(); out.append(("L", x, y)); lc = None
        elif c == "H": x = (x if rel else 0) + num(); out.append(("L", x, y)); lc = None
        elif c == "V": y = (y if rel else 0) + num(); out.append(("L", x, y)); lc = None
        elif c == "C":
            x1, y1, x2, y2, ex, ey = ox + num(), oy + num(), ox + num(), oy + num(), ox + num(), oy + num()
            out.append(("C", x1, y1, x2, y2, ex, ey)); lc = (x2, y2); x, y = ex, ey
        elif c == "S":
            x1, y1 = (2 * x - lc[0], 2 * y - lc[1]) if prev in ("C", "S") and lc else (x, y)
            x2, y2, ex, ey = ox + num(), oy + num(), ox + num(), oy + num()
            out.append(("C", x1, y1, x2, y2, ex, ey)); lc = (x2, y2); x, y = ex, ey
        elif c in ("Q", "T"):
            if c == "Q": qx, qy = ox + num(), oy + num()
            else: qx, qy = (2 * x - lc[0], 2 * y - lc[1]) if prev in ("Q", "T") and lc else (x, y)
            ex, ey = ox + num(), oy + num()
            out.append(("C", x + 2 / 3 * (qx - x), y + 2 / 3 * (qy - y), ex + 2 / 3 * (qx - ex), ey + 2 / 3 * (qy - ey), ex, ey))
            lc = (qx, qy); x, y = ex, ey
        elif c == "A":
            rx, ry, phi, fa, fs = num(), num(), num(), num(), num()
            ex, ey = ox + num(), oy + num()
            for seg in arc_to_cubics(x, y, rx, ry, phi, int(fa), int(fs), ex, ey): out.append(("C",) + seg)
            x, y = ex, ey; lc = None
        elif c == "Z": out.append(("Z",)); x, y = sx, sy; lc = None
        prev = c
    return out

def fmt(v):
    s = ("%.3f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s

def cfloat(v):
    s = fmt(v)
    return (s if "." in s else s + ".0") + "f"

def load(name):
    root = ET.fromstring(fetch(name))
    size = int(root.get("width"))
    cmds = []; evenodd = False
    for p in root.iter("{http://www.w3.org/2000/svg}path"):
        cmds += normalize(p.get("d"))
        if p.get("fill-rule") == "evenodd": evenodd = True
    return size, evenodd, cmds

def pascal(name): return "".join(w.capitalize() for w in name.split("_"))

def main():
    icons = {n: load(n) for n in ICONS}
    cs = ["// Generated by tools/fluent-icons.py from Microsoft's Fluent UI System Icons (MIT license,",
          "// https://github.com/microsoft/fluentui-system-icons). Only the icons rc uses. Don't edit by hand.",
          "namespace Rc", "{", "    public static partial class FluentIcons", "    {"]
    for n in ICONS:
        size, eo, cmds = icons[n]
        d = " ".join(c[0] + " ".join(fmt(v) for v in c[1:]) for c in cmds)
        cs.append('        public static readonly FluentIcon %s = new FluentIcon("%s", %d, %s, "%s");' % (pascal(n), n, size, "true" if eo else "false", d))
    cs += ["    }", "}", ""]
    open("src/FluentIcons.Data.cs", "w", newline="\r\n").write("\n".join(cs))

    h = ["// Generated by tools/fluent-icons.py from Microsoft's Fluent UI System Icons (MIT license,",
         "// https://github.com/microsoft/fluentui-system-icons). Don't edit by hand.",
         "// Each icon: commands as floats - 0 x y = move, 1 x y = line, 2 x1 y1 x2 y2 x y = curve, 3 = close; 4 = end.",
         "#pragma once", ""]
    names = []
    for n in SHELL:
        size, eo, cmds = icons[n]
        vals = []
        for c in cmds: vals += [str({"M": 0, "L": 1, "C": 2, "Z": 3}[c[0]])] + [cfloat(v) for v in c[1:]]
        vals.append("4")
        h.append("static const float kIcon_%s[] = { %s };" % (n, ", ".join(vals)))
        names.append(n)
    h.append("")
    h.append("static const float kIconGrid = 20.0f;")
    h.append("static const float* const kIcons[] = { %s };" % ", ".join("kIcon_" + n for n in names))
    h.append("")
    open("shell/fluent_icons.h", "w", newline="\r\n").write("\n".join(h))
    # website: swap each <svg class="i" ...> for the Fluent icon, path data as published
    html = open("docs/index.html", encoding="utf-8").read()
    svgs = list(re.finditer(r'<svg class="i"[^>]*>.*?</svg>', html, re.S))
    if len(svgs) != len(WEBSITE): sys.exit("docs/index.html has %d icons, the list has %d" % (len(svgs), len(WEBSITE)))
    cache = {}
    for m, n in reversed(list(zip(svgs, WEBSITE))):
        if n not in cache:
            root = ET.fromstring(fetch(n))
            paths = "".join('<path d="%s"%s/>' % (p.get("d"), ' fill-rule="evenodd"' if p.get("fill-rule") == "evenodd" else "")
                            for p in root.iter("{http://www.w3.org/2000/svg}path"))
            cache[n] = '<svg class="i" viewBox="0 0 %s %s" aria-hidden="true">%s</svg>' % (root.get("width"), root.get("height"), paths)
        html = html[:m.start()] + cache[n] + html[m.end():]
    open("docs/index.html", "w", encoding="utf-8", newline="").write(html)
    print("wrote %d icons (%d for the shell), %d on the website" % (len(ICONS), len(SHELL), len(WEBSITE)))

if __name__ == "__main__": main()
