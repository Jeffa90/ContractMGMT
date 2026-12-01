# Claude Code Repository Instructions

This repository is **JBS Contracts**, the contracts app for JBS Australia. The whole app is in `jbs-contracts/`; work there follows `jbs-contracts/CLAUDE.md` and its docs (product spec, design system, decisions). The old Enterprise Contract Platform was removed on 29 Nov 2026 (decision D-134); it is in git history under the tag `legacy-ecp-final`.

Picking this up in a new session? Read `jbs-contracts/docs/working-with-claude.md` (handover: how Jeff works, the release flow, machine set-up, what's open).

## Security and working rules (everywhere)
- Never commit or log secrets, credentials or live confidential data. The repository is public: demo and test data are fictional, and JBS's licensed font files are never committed.
- Enforce role, Confidential, stage, whose-turn and lock rules on the server. Effective contracts change only through an approved Variation or an audited emergency unlock.
- Store times in UTC; show Brisbane time. Australian English, plain words.
- Never declare production approval; that is JBS governance. Production deploys only when Jeff starts it by hand.
- Run the build, database scripts and tests and fix failures before saying something is done. Say plainly what is built, hidden, mocked or not verified.
- Record decisions and reversible assumptions in `jbs-contracts/docs/decisions.md` rather than guessing.
- Run `python3 -I tools/check-repo.py .` before pushing.

## Deployment
- `.github/workflows/deploy.yml` builds `jbs-contracts/` and deploys to IIS on QA after CI is green; Production only from a manual run on `main` with promote-to-production and the reviewer's approval. Server facts: `docs/jbs/QA_CONFIGURATION_RECORD.md`; Production: `jbs-contracts/docs/go-live.md`.
- Keep `scripts/ci/*.ps1` ASCII-only (Windows PowerShell 5.1 reads them as ANSI).
