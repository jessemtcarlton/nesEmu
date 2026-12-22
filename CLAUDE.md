# Notes for contributors and coding agents

House rules for code are in [docs/STYLE.md](docs/STYLE.md); the structure is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Documentation site

The documentation and stats site is `docs/site` ([index](docs/site/index.md), checklist in
[docs/site/CONTRIBUTING.md](docs/site/CONTRIBUTING.md)).

- Every platform change (a new core, variant, chip, mapper, fix of a known gap, status change) updates
  `docs/site/data/platforms/<id>.json`, and the core page `docs/site/cores/<id>.md` when the design changes.
- Every compatibility sweep writes `docs/site/data/compat/<set>.json` (`compat --json <dir>`, `snessweep --json <file>`,
  `gbatest --part library --json <file>`).
- A change to a menu, setting, hotkey, tool or Lua function updates the user manual (`docs/site/manual`), the tool tutorials
  (`docs/site/tools`) or the Lua manual (`docs/site/lua`).
- Run `NesTest docsite` before committing, and commit the regenerated pages with the change. Never edit generated pages
  (`index.md`, `compat/*.md`, `known-issues.md`, `improvements.md`) by hand.
- Platforms being built on a branch, or planned, are listed with status `in progress` or `queued` and their planned scope.
- Every claim matches the code; anything not verified is marked "(unverified)".

## Errata in the public documentation

When games or test programs show that a public hardware document is wrong, or leave open something games depend on, record
it in [docs/site/errata.md](docs/site/errata.md): the document and passage, what it says, what was shown and how (never by
reading another emulator's code), evidence anyone can repeat, proposed correction wording, the BeamRacer code that follows
it, confidence and status. Note it in the core's `docs/cleanroom/` file too. Never send a correction to a wiki, forum or
maintainer without the user's approval; the entry's status records whether and where it was offered.
