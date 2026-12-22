# Keeping the documentation site up to date

[All platforms](index.md)

The site has two kinds of pages.

| Kind | Pages | How they change |
|---|---|---|
| Generated | `index.md`, `compat/*.md`, `modes/*.md`, `known-issues.md`, `improvements.md` | Never edited by hand. `NesTest docsite` writes them from the data files. |
| Hand-written | `how-we-build-cores.md`, `errata.md`, `layercheck.md`, `app.md`, `sdk.md`, `cores/*.md`, `manual/*`, `tools/*`, `lua/*`, this page | Edited like any document, checked against the code |

The data files are in `docs/site/data`:

| File | Written by | Holds |
|---|---|---|
| `site.json` | hand | The intro, improvements shared by every system, test results that are not per platform |
| `platforms/<id>.json` | hand | One platform: name, status (`done`, `partial`, `in progress`, `queued`), branch, summary, variants with their status, firmware, test results with their source, compat set ids, improvements, known issues (with `games` to link titles on the compat page), the code folders counted for its size |
| `compat/<set>.json` | the sweep runners | One game set's last sweep: date, tool, source, sample size if not the whole set, and every title's status, check and reason, and for cores with a layer report the hidden-layer check's numbers (`layers`) |
| `modes/<set>.json` | the sweep runners | The same sweep's priority-mode log: every rarely used priority, mixing, blending or window mode a game set, the games, the sampled frames and the layers' shown share while it was in effect ([the hidden-layer check](layercheck.md)) |

## Checklist for every platform change

When a platform is added, gains a variant, fixes or finds a gap, or changes status:

- [ ] Update `docs/site/data/platforms/<id>.json`: status, variants, firmware, known issues, improvements. Give every known
      issue a `source` (a file path, a clean-room doc or a commit).
- [ ] Add test results to its `tests` with the command and where the number comes from. Do not copy a number you have not
      seen in a test run, a commit message or a doc.
- [ ] For a new core, write `docs/site/cores/<id>.md` from the code (timing, buses, registers, media, firmware, states, tests,
      gaps). Cite file paths, and mark anything unverified.
- [ ] Update the user manual and tool tutorials if a menu, setting, hotkey or tool changed.
- [ ] Run `NesTest docsite` and commit the data and the regenerated pages together.

## Checklist for every compatibility sweep

- [ ] Run the sweep with `--json`:
  - NES, Game Boy / Color, Sega 8-bit, Mega Drive, 32X, PC Engine, SuperGrafx, Atari, Commodore, Virtual Boy: `NesTest compat
    <set folder> --jobs 8 --json docs/site/data/compat` (one file per system found, and the mode logs in `data/modes`)
  - Super NES: `NesTest snessweep <set folder> --count <all> --json docs/site/data/compat/snes.json`
  - GBA: `NesTest gbatest --part library --dir <set folder> --sample <all> --json docs/site/data/compat/gba.json`
- [ ] Run the sweep over the whole set when you can. A sample is marked as one on the page.
- [ ] Older outputs can be imported: `NesTest docsite import <file> --set <id> --name "<set name>" --format csv|snessweep|tsv
      [--system NES] [--date yyyy-mm-dd] [--source "<where it came from>"]`.
- [ ] Look at the titles that are not ok. When one is explained, add it to a known issue's `games` in the platform file.
      For `cutout`, `hidden-layer` and `layer-missing`, look at the game's pictures (`NesTest layertest game <rom>` prints the
      layer table) and follow [the hidden-layer check](layercheck.md): a real bug becomes a known issue; a false positive is
      listed there with its reason.
- [ ] Read the mode pages (`modes/<set>.md`) for modes only flagged games use.
- [ ] Run `NesTest docsite`.

Never put ROM data, hashes beyond those the baselines already store, or anything personal (paths, names) in the data files.
Titles are the set's file names.

## Building the HTML copy

`NesTest docsite --html <folder>` writes a static copy of the site, with one stylesheet in the app's Night Drive palette and no
scripts, fonts or other files fetched from elsewhere. The site's index is `<folder>/docs/site/index.html`. Every Markdown page
in the repository that the site links to is converted too, so links keep working. GitHub Pages is not set up; the folder can
be published as it is.

## Platforms in progress

Platforms that are being built on a branch, or are planned, have a platform file with status `in progress` or `queued`, the
branch, and the planned scope in `summary`. When the work merges, the status becomes `done` or `partial` and the rest of the
file is filled in.
