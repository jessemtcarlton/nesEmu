"""Build a "definitive" one-file-per-game NES set from a GoodNES (V3.23b AlphaSorted) collection.

  python -I tools/romset/definitive.py <AlphaSorted dir> <output dir> [--dry-run] [--region U,W,E,J]

Each AlphaSorted folder is one game (regional retitles grouped by GoodNES). From it the best clean dump is chosen:
no [b] bad / [o] overdump / [h] hack / [t] trainer / [p] pirate / [f] fixed / [T] translation / [U] universal
hack, no "(... Hack)" — then by region preference, verified [!], latest revision, non-[a], non-(VC).
Output layout:
  <out>/                       licensed + well-known unlicensed games, "Title (Region).nes"
  <out>/_Translations/         best English translation of games that never had an English release
  <out>/_Homebrew/             (PD) public domain / homebrew
  <out>/_Prototypes/           unreleased games only known as (Prototype)/(Beta)
  <out>/_Arcade/               PlayChoice-10 (PC10) and Vs. System (VS) versions
  <out>/_Asia Unlicensed/      Chinese (Ch), Waixing (Wxn), Russian (R), FDS conversions
  <out>/index.csv              one row per copied file (category, title, file, source, CRC32s, mapper, ...)
Hacks are left out. The source collection is only read; files are copied, never moved.
"""
import csv, os, re, shutil, sys, zlib

FLAG_BAD = re.compile(r"\[(b|o|h|t|p|f|T)[^\]]*\]")
# Fallback when a game has no clean dump (e.g. FDS conversions only exist as [p]): least-bad first.
FALLBACK = ["p", "f", "o", "b"]
HACK = re.compile(r"\([^)]*Hack[^)]*\)", re.I)
ASIA = {"Ch", "Wxn", "R", "FDS Conversion", "Ch-Wxn"}
REVS = re.compile(r"\((PRG\d|REV\w+|V\d+(?:\.\d+)*|Rev \w+)\)")


def parens(name):
    return re.findall(r"\(([^)]*)\)", name)


def region_of(name, pref):
    best = None
    for p in parens(name):
        codes = re.findall(r"[A-Z][a-z]*", p) if re.fullmatch(r"[A-Z][A-Za-z]*", p) else []
        if p in ("JU", "UE", "JUE", "EU", "UJ"):
            codes = list(p)
        for c in codes:
            if c in pref:
                r = pref.index(c) if p not in ("JU", "UE", "JUE") else min(pref.index(x) for x in p if x in pref)
                best = r if best is None else min(best, r)
    return best


def rev_key(name):
    m = REVS.findall(name)
    if not m:
        return (0, "")
    s = m[-1]
    num = re.findall(r"\d+", s)
    return (1, tuple(int(x) for x in num) if num else s)


def category(name):
    ps = set(parens(name))
    if HACK.search(name):
        return None
    if "PD" in ps:
        return "_Homebrew"
    if ps & {"PC10", "VS"}:
        return "_Arcade"
    if ps & ASIA or any("FDS Conversion" in p for p in ps):
        return "_Asia Unlicensed"
    if ps & {"Prototype", "Beta", "Sample", "Demo"} or any(p.startswith(("Prototype", "Beta")) for p in ps):
        return "_Prototypes"
    return ""


def score(name, pref):
    reg = region_of(name, pref)
    return (
        reg if reg is not None else 99,
        0 if "[!]" in name else 1,
        0 if "(VC)" not in name else 1,
        0 if not re.search(r"\[a\d*\]", name) else 1,
        0 if "[U]" not in name else 1,
        tuple(-x for x in rev_key(name)[1]) if isinstance(rev_key(name)[1], tuple) else (0,),
        len(name),
    )


def clean_name(name):
    base, ext = os.path.splitext(name)
    base = re.sub(r"\s*\[[^\]]*\]", "", base)        # drop [!] [a1] ...
    base = re.sub(r"\s*\((PRG\d|REV\w+)\)", r" (\1)", base)
    return re.sub(r"\s+", " ", base).strip() + ext.lower()


def translation_rank(name):
    m = re.search(r"\[T([+-])Eng([\d.]*)[^\]]*\]", name)
    if not m:
        return None
    ver = tuple(int(x) for x in re.findall(r"\d+", m.group(2))) or (0,)
    return (0 if m.group(1) == "+" else 1,                     # T+ = newest translation
            0 if not re.search(r"\[(b|o|a|p|t|f)\d*\]", name) else 1,
            tuple(-v for v in ver), len(name))


def rom_info(path):
    with open(path, "rb") as f:
        data = f.read()
    whole = zlib.crc32(data) & 0xFFFFFFFF
    if data[:4] == b"NES\x1a":
        mapper = (data[6] >> 4) | (data[7] & 0xF0)
        trainer = 512 if data[6] & 4 else 0
        body = data[16 + trainer:]
        return whole, zlib.crc32(body) & 0xFFFFFFFF, mapper
    return whole, whole, ""


def main():
    a = sys.argv[1:]
    dry = "--dry-run" in a
    pref = ["U", "W", "E", "J"]
    if "--region" in a:
        pref = a[a.index("--region") + 1].split(",")
    pos = [x for i, x in enumerate(a) if not x.startswith("--") and (i == 0 or a[i - 1] != "--region")]
    src, out = pos[0], pos[1]
    if os.path.abspath(out).startswith(os.path.abspath(src)):
        sys.exit("output must not be inside the source set")

    picks, skipped_hack, skipped_none, fallback_used = [], 0, [], set()
    for letter in sorted(os.listdir(src)):
        ld = os.path.join(src, letter)
        if not os.path.isdir(ld):
            continue
        for game in sorted(os.listdir(ld)):
            gd = os.path.join(ld, game)
            if not os.path.isdir(gd):
                continue
            files = [f for f in os.listdir(gd) if f.lower().endswith((".nes", ".unf"))]
            clean = [f for f in files if not FLAG_BAD.search(f) and not HACK.search(f)]
            if game == "Public Domain":           # GoodNES keeps all homebrew in one folder: best file per title
                titles = {}
                for f in clean:
                    titles.setdefault(re.sub(r"\s*[\(\[].*", "", f).lower(), []).append(f)
                for t in sorted(titles):
                    picks.append(("_Homebrew", game, gd, max(titles[t], key=lambda f: (rev_key(f), "[!]" in f, -len(f)))))
                continue
            if not clean:                         # least-bad dump, never hacks/trainers/translations
                for flag in FALLBACK:
                    alt = [f for f in files if not HACK.search(f) and not re.search(r"\[(h|t|T)[^\]]*\]", f)
                           and all(re.match(r"\[(%s|a|U|!)" % flag, x) for x in re.findall(r"\[[^\]]*\]", f))]
                    if alt:
                        clean = alt
                        fallback_used.add(game)
                        break
            by_cat = {}
            for f in clean:
                c = category(f)
                if c is not None:
                    by_cat.setdefault(c, []).append(f)
            if not by_cat:
                if all(HACK.search(f) for f in files):
                    skipped_hack += 1
                else:
                    skipped_none.append(game)
                continue
            # A game with a real release goes to the main folder only (its PC10/Vs./proto versions are extras).
            if "" in by_cat:
                best = min(by_cat[""], key=lambda f: score(f, pref))
                picks.append(("", game, gd, best))
                if region_of(best, pref) == pref.index("J") if "J" in pref else False:
                    tr = [(translation_rank(f), f) for f in files if translation_rank(f) and not HACK.search(f)]
                    if tr:
                        picks.append(("_Translations", game, gd, min(tr)[1]))
                for extra in ("_Arcade",):
                    if extra in by_cat:
                        picks.append((extra, game, gd, min(by_cat[extra], key=lambda f: score(f, pref))))
            else:
                for c in ("_Prototypes", "_Arcade", "_Asia Unlicensed", "_Homebrew"):
                    if c in by_cat:
                        picks.append((c, game, gd, min(by_cat[c], key=lambda f: score(f, pref))))
                        break

    counts = {}
    for c, *_ in picks:
        counts[c or "(main)"] = counts.get(c or "(main)", 0) + 1
    print("picked:", counts, "| hack-only folders skipped:", skipped_hack, "| best-available (no clean dump):", len(fallback_used), "| nothing usable:", len(skipped_none))
    if skipped_none:
        print("  no clean dump (first 15):", skipped_none[:15])
    if dry:
        for c, game, gd, f in picks[:: max(1, len(picks) // 60)]:
            print(f"  {c or '.':18} {f}   ->  {clean_name(f) if c != '_Translations' else f}")
        return

    os.makedirs(out, exist_ok=True)
    used, rows = set(), []
    for c, game, gd, f in picks:
        dest_dir = os.path.join(out, c) if c else out
        os.makedirs(dest_dir, exist_ok=True)
        name = f if c == "_Translations" else clean_name(f)
        stem, ext = os.path.splitext(name)
        n = 2
        while (c, name.lower()) in used:
            name = f"{stem} ({n}){ext}"
            n += 1
        used.add((c, name.lower()))
        srcf, dst = os.path.join(gd, f), os.path.join(dest_dir, name)
        if not (os.path.exists(dst) and os.path.getsize(dst) == os.path.getsize(srcf)):
            shutil.copy2(srcf, dst)
        whole, body, mapper = rom_info(srcf)
        rows.append({"category": c or "Games", "game": game, "file": os.path.relpath(dst, out).replace("\\", "/"),
                     "source": os.path.relpath(srcf, os.path.dirname(src.rstrip("/\\"))).replace("\\", "/"),
                     "region": ",".join(p for p in parens(f) if re.fullmatch(r"[A-Z][A-Za-z]{0,2}", p)),
                     "verified": "yes" if "[!]" in f else "", "note": "best available (no clean dump)" if game in fallback_used else "", "mapper": mapper,
                     "crc32": f"{whole:08X}", "crc32_no_header": f"{body:08X}", "size": os.path.getsize(srcf)})
    with open(os.path.join(out, "index.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)
    print(f"copied {len(rows)} files to {out} (index.csv written)")


if __name__ == "__main__":
    main()
