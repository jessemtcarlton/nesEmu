# Code style and house rules

This is how the code in this repository is written, and why. `.editorconfig` and `Directory.Build.props` enforce the parts a
tool can check: every project builds with the .NET analyzers at `latest-all` and code style checks on (`EnforceCodeStyleInBuild`),
and a build is expected to finish with **zero warnings**. A rule that is switched off has a one-line reason next to it in
`.editorconfig`. The rest of this page is for things a tool can't check.

Read [ARCHITECTURE.md](ARCHITECTURE.md) for what lives where and what may depend on what.

## Language and layout

- C# `latest`, nullable reference types on everywhere, implicit usings on, **file-scoped namespaces** (IDE0161).
- One public type per file, named after the file. A big class is split into **partial files named `Class.Topic.cs`**
  (`EmulatorHost.Movie.cs`, `Apu.Debug.cs`, `MainForm.Tas.cs`). Each partial covers one feature, its fields at the top of that
  file, not in the main file. The main file holds the constructor, the lifetime (start/stop/dispose) and what every feature uses.
- Leave out `private` and `internal` when they are the default (IDE0040), and keep modifier order as in IDE0036.
- Usings: `System.*` first, then the rest; remove unused ones (IDE0005 is a warning).

## Naming

| What | Style | Example |
|---|---|---|
| Types, methods, properties, events, constants | PascalCase | `RunFrame`, `MaxRollbackLimit` |
| Public / internal fields (chip registers, settings models) | PascalCase | `Nes.Pads`, `Settings.Volume` |
| Private and protected instance fields | `_camelCase` | `_frameCount` |
| Private static mutable fields | `_camelCase` | `_custom` |
| Private `static readonly` tables | either (lookup tables read like constants) | `DutyTable`, `_cache` |
| Locals, parameters | camelCase | `cyclesLeft` |

Enforced by IDE1006. Two places are exempt on purpose: the rcheevos port (`src/NesCore/Achievements/Rcheevos`,
`tools/NesTest/RaTest`) keeps the C names so it can be diffed against upstream, and the Win32/COM interop
structs keep the names from the Windows headers.

Names say what a thing **is** in the hardware or the domain: `Ppu.Scanline`, `Apu.FrameCounter`, `Mapper.PrgBank`. Hardware
registers can keep their datasheet names (`PPUCTRL`, `$4015`) in comments.

## Comments

- Comments explain **why** (the hardware behaviour, the test ROM that proves it, the bug a line avoids), not what the next
  line does. `// $2002 read clears the latch one dot late: ppu_vbl_nmi/05` is useful; `// read status` is not.
- Every public type and member has a `<summary>`. The documentation file is generated, so a broken `<paramref>` or bad XML is a
  warning. Missing docs (CS1591) are not enforced.
- A workaround names what it works around and when it can go.
- Don't commit commented-out code. Git has it.

## Save states

States are written by reflection over the live object graph (`SaveState.cs`), with the field layout stored next to the data
(`StateFormat.cs`) so that states from older builds still load. This makes some fields special:

- **Every instance field of a `NesCore` class reachable from `Nes` is saved** unless marked `[NonState]`. Mark caches, buffers
  rebuilt on load, UI and host hooks, statistics and anything that is not emulated console state `[NonState]`. If you're not
  sure, ask whether two consoles in the same state would need this field to be equal to run the same afterwards.
- **Renaming a saved field or class needs `[FormerName("OldName")]`**; full type name for classes
  (`[FormerName("NesCore.Mappers.OldName")]`). Without it, states made before the rename silently lose that value.
- **Changing a field's meaning (units, scale, enum order) needs a new name**, not the old name with new meaning. The layout
  table can see a changed name or type, but not a changed meaning.
- Field types: primitives, enums, arrays of those, `NesCore` structs and classes. `List<>`, `Dictionary<>` and other BCL types
  throw on purpose (`NotSupportedException` in tests). Use arrays, or mark the field `[NonState]` and make it a cache that is
  rebuilt from saved fields when it's needed (`Nes.AfterStateLoad` is the place for whole-console fix-ups).
- Load is validated **before** the running game is touched, and nothing loaded from a state is used as an unchecked index:
  states come from files and netplay peers, so treat them as untrusted input (see "Untrusted input" below).
- A state may not **empty** a class or array field the console has (the next frame would fail on it), nor an **item** of an
  array field: the walker refuses it. A field that is really null in normal use (an optional chip, a disc that can be ejected)
  is marked `[StateNullable]`. On an array of arrays, `[StateNullable]` lets its **items** be empty too: a drive channel with no file
  open, a closed channel's buffer. An array of objects never has an empty item: a state that empties one is refused, whatever the attribute says. An emptied array item is kept for the undo of a load, so a refused state puts it back. A
  console's post-load check (`StateIsConsistent`) is passed to the load, so a refused state is undone by the same transaction.
- The NES, Super NES, PC Engine, PlayStation and Commodore cores write states in the named format (`StateFormat.cs`): values
  are applied by field name, so a new field needs nothing (older states load it at its power-on value), and a renamed or
  moved field loads at its power-on value from older states. An array field gets this build's length when the layouts differ,
  except one marked `[StateSized]`, whose length is part of the state (a buffer that grows at run time, a record of written
  sectors): it keeps the state's length. A core whose earlier layouts load (`src/<core>/Resources/state-layouts.txt.gz`) has
  its table remade by `scripts/state-layouts.sh` only when the version 1 states of more builds must load.
- `NesTest statetest`, `statecompat` (states of earlier builds) and `rewindtest` must pass after any change to emulated state.

## Threads and locks

| Thread | Runs | May touch |
|---|---|---|
| Emulation thread (`EmulatorHost.Loop`) | frames, Lua, movies, rewind, run-ahead, achievements per frame | the `Nes` while holding `EmuLock` |
| UI thread (WinForms / Android main) | menus, dialogs, viewers | the `Nes` only inside `lock (EmuLock)`; the last picture only inside `lock (FrontLock)` |
| Netplay service thread | datagrams, rollback bookkeeping | session state under its own `_lk`; the `Nes` under `EmuLock` |
| Achievement queue task, box-art and library workers | network and disk I/O | never the `Nes`; results go back through `BeginInvoke` / `RunOnUiThread` |
| Audio callback (WASAPI / AudioTrack) | sample ring only | nothing else |

Rules:

- **`EmuLock` guards the console.** Anything that reads or writes `Nes`, its chips or its mapper from outside the emulation
  thread takes it. Keep the time inside short (no file or network I/O, no UI calls, no `Invoke`), since the emulation thread
  waits on it every frame. A debug viewer's refresh (`ViewerForm.SafeRefresh`) also runs under the lock: it copies only what it shows, so a
  refresh stays well under a millisecond, and it may set control properties (text, checked state, sizes, `Invalidate`). Handlers
  those setters raise run under the lock too and follow the same rule: they never paint, never `Invoke` and never do I/O.
- **`FrontLock` guards the finished picture** (`Front`, overlays). Copy in or out with `Buffer.BlockCopy` and let go.
- Lock order: `EmuLock` before `FrontLock`, never the other way round. Never wait for the UI thread (`Invoke`) while holding
  either lock: `BeginInvoke` only.
- Events raised on the emulation thread say so in their `<summary>`. Handlers that touch controls must marshal.
- Fields shared without a lock are `volatile` or go through `Interlocked`, with a comment saying who writes them.

## Hot paths

The CPU, PPU, APU, mappers and the bus run millions of times a second. Code that runs per cycle, per dot, per scanline or per
sample must not:

- allocate (no `new` of classes or arrays, no closures, no boxing, no string building, no `params` calls);
- use LINQ, `foreach` over interfaces, or `async`;
- throw or catch in the normal path;
- call virtual methods that can be avoided (mappers are the exception, by design), or take locks.

Per-frame code (presenting, input, OSD, Lua frame hooks) should reuse buffers too: allocate once, grow when needed. Hash
and dictionary lookups are fine per frame, not per dot. `NesTest frames <rom> <n>` and `runaheadtest` give the speed. Run them
before and after a change on this path.

Results must stay **cycle-exact**. A refactor of the core is done when `testsuite`, `accuracycoin`, `mappertest`, the
`testroms` baseline and the 300-game library baseline are unchanged.

## Errors and user files

Everything that comes from outside is untrusted: ROMs and zips, patches, save states, movies, cheat files, HD packs and their
PNG/OGG, palettes, Lua scripts, `settings.json`, netplay datagrams and RetroAchievements answers.

- Parsers **validate sizes and offsets before using them**, compute them in `long` (or `checked`) when they come from the
  file, and cap what they inflate or allocate (`ZipLimits`, the PNG decoder's bound). Never trust a length to index an array.
- A parser refuses bad input with `InvalidDataException` (or `FormatException` for text), with a message a user can act on.
  The front end shows it; it never crashes and never half-applies the input.
- Catch the exceptions you expect, not `Exception`. A `catch { }` needs a comment saying why ignoring is right (best-effort
  cleanup, optional cosmetic call). Never swallow errors that lose user data. `settings.json` that fails to parse is kept as
  `settings.json.bad` and the user is told.
- Files the user cares about (battery saves, settings, states) are written atomically (`SaveSync.WriteAtomic`: write a
  temporary file, then replace).
- No `unsafe`, `Unsafe.*` or `MemoryMarshal` writes whose index comes from data (states, files, packets). Bounds checks are
  cheap; heap corruption from a hostile save state is not.
- Every `IDisposable` you create is disposed or handed to an owner who disposes it (`using`, a field disposed in `Dispose`, a
  control in a `Controls` collection). Fonts, bitmaps, timers and tooltips made per call are a leak: make them once.

## Desktop and Android

`src/NesEmu` (WinForms) and `src/NesAndroid` have parallel `EmulatorHost.<Feature>.cs` files. Logic that isn't about the
platform (file naming, parsing, what happens after a state load, the per-frame bookkeeping) belongs in `NesCore` so that both
hosts run the same code. If you change one host's copy of something, change the other or move it to `NesCore`. See the
drift list in ARCHITECTURE.md.

## Descriptions, tooltips and callouts

- **Where.** A menu item's description is its `ToolTipText`. `MenuHints` shows it in the status line, and beside the menu when
  it is too wide for the line; it is never a tooltip over the menu. A dialog gets one `ToolTip`, made with the form and disposed
  with it, and every control in it that needs a tip gets one. On Android a setting's help goes in the `help` argument of
  Toggle, Choice, Dropdown or Stepper (a long-press tooltip where the system has one, and the spoken description). Anything a
  first-time user must know goes in a visible caption under the row.
- **What.** Say what the control does, then its limit. Don't repeat the label. No "This option...", "Allows you to...", "Lets
  you...". Present tense, plain words, the user's words: "game", not "ROM", except in file actions such as Open ROM.
- **Length.** A menu description is one sentence of at most 90 characters, with no line break (the selftest checks this). A
  dialog tip is at most two sentences and 150 characters. A callout is one line of at most 120 characters. Detail goes in the
  manual, not the tip.
- **Form.** Sentences start with a capital and end with a full stop, short ones too. A key goes in brackets at the end, before
  the full stop: "Step over a call (F10)." Use the bound key when it can be rebound. Menu paths use " > " and the item's label
  without "&" or "...": "Input > Controllers, buttons & hotkeys > Hotkeys".
- **Limits, in these words at the end:** "Off in hardcore mode.", "Off in netplay.", "Off while a movie plays or records.",
  joined as "Off in hardcore mode and netplay." "Changing it restarts a running game." "Applies at the next start of the game."
  "Needs the original BIOS." Ranges go in brackets: "(5-95%)", "(0.3-20 m)".
- **Disabled because.** A disabled control always says why, because the desktop shows no tooltip on a disabled control. In a
  menu, the reason goes in the label after a spaced hyphen, in lower case: "Overclock CPU (reduce slowdown) - off in hardcore
  mode", "Host game... - open a game first", "Vs. System DIP switches... - Vs. System games only". In a dialog, the reason goes
  in a callout beside the control. On Android it goes in a `Caption` under the row. Don't leave a control enabled only to refuse
  it after a click.
- **One name.** A thing has one label everywhere: menus, dialogs, Android, messages and the manual. Write "fast-forward",
  "hardcore mode", "keyboard profile 1", "Open a game first.", "restarts". When you rename, search the manual (`docs/site`),
  the selftest strings and the other app.
- **Shared text.** A description both apps show (the hardcore rules, the enhancement limits) lives once in NesCore, and both
  apps read it.

## Tests

- **Every feature has a `NesTest` command** (`tools/NesTest/Program.cs` lists them) that checks it headless, with a nonzero
  exit code on failure. A bug fix adds a check to the command that covers it.
- Tests are deterministic: fixed seeds, virtual clocks (`SimNet` in rollbacktest), no wall-clock sleeps for correctness.
- Fixtures live in `tools/NesTest/fixtures`. Test ROMs live in `testroms/` (gitignored) and are read in place, never copied
  into the repository. The game library is read-only.
- **Bounded resources**: `Limits.Init()` puts NesTest at below-normal priority in a job object with a memory cap
  (`NES_TEST_MEM_MB`, default 4 GB); parallel loops use `Limits.Jobs(n)` (at most 8 workers, machine-wide slots). One large run
  (library or testroms baseline) at a time.
- Never write a test that drives the real display or polls the screen. The GPU path is covered by the app's `--selftest`
  rendering to textures.
- `NesTest fuzz` runs every parser on seeded mutations of valid inputs; run it after touching a parser. `NesTest leaktest`
  loads, runs, saves and rewinds every ROM of a folder several times and fails if the heap or the handle count keeps growing.

## Before you commit

1. `dotnet build -c Release` for NesEmu, NesTest and NesAndroid: zero warnings, zero errors.
2. The NesTest commands for the area you touched (and `testsuite`, `accuracycoin`, `statetest` for anything in the core;
   `layertest`, about a minute and a half, for anything in a core's video mixing, priorities or windows: it catches a layer
   drawn behind another by mistake, as in the SuperGrafx 1941 bug, see `docs/site/layercheck.md`; and `layerview`, about ten
   minutes, for the same parts and the layer switches: each switch changes the picture only, never the state).
3. Commit messages say what changed for the user and why, in the present tense.
