# PR workflow

Team standard for how pull requests to TOR_Core are written.

## Files in this folder

- **[`CLAUDE.md`](./CLAUDE.md)** — the standard, aimed at Claude agents
  but equally useful as the human-facing rulebook. Start here.
- **[`pr-body-template.md`](./pr-body-template.md)** — the half-page PR
  body template. Copy, fill in, hand the body to the human who opens the
  PR.
- **[`test-plan-template.md`](./test-plan-template.md)** — the matching
  test-plan template. Lives at `docs/testplans/<topic>.md`; the PR body
  links to it.

## When to use the superpowers variants instead

For PRs under the module-lifecycle program (epic branches like
`feature/Framework[Module]`, `feature/Strings[Module]`), use the richer
templates under [`../superpowers/templates/`](../superpowers/templates/)
— they carry extra epic/ledger context those PRs need.

For every other PR, the templates in this folder are the standard.
