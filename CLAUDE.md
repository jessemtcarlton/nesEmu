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
