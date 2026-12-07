# Working on JBS Contracts with Claude

A handover for any Claude session that picks up this app (written 1 Dec 2026, when the work moved to Jeff's work account). Read it with
`jbs-contracts/CLAUDE.md`, `jbs-contracts/docs/decisions.md` (newest decisions last) and `jbs-contracts/docs/product-spec.md`. Nothing here is secret: server
names, accounts and addresses are on the GitHub environments and in Jeff's private notes, never in this public repository (D-139).

## How Jeff likes to work

- **Plain Australian English, short and clear.** Lead with the answer or the recommendation, then the detail. No jargon, no long
  surveys of options: give one recommendation and say why.
- **Ask, don't assume, when it's Jeff's decision** (what to keep, what a rule should be, who sees what). Use a multiple-choice question
  with the recommended option first and marked "(Recommended)". If he answers in a message instead, follow the message.
- **Agree the design, then build it all the way**: server rules, screens, help, tests, decision record, push, QA. Don't stop half way.
- **Keep it simple.** If in doubt, leave it out and ask. Never show unbuilt or "coming soon" things to users.
- **"Stop" means stop**: don't commit or push what's in progress; set it aside (git stash) and ask what he meant.
- **Say what to try on QA** at the end of each change, in a few lines.
- **Production only when Jeff asks** ("deploy to prod"). Never on your own initiative, and never claim production approval.
- He often sends screenshots from QA or Production, and feedback from JBS users. Treat a screenshot as the starting point: find the
  cause in the code before proposing a fix.
- He sometimes uses Claude in the browser for clicks in GitHub settings; give him a ready-to-paste prompt when that helps.

## How changes flow

1. Work on `main` (D-134; the old `redesign` branch is retired). Commit with a plain message: a one-line summary, then a short
   paragraph of what changed and why, the test counts, and the session's attribution lines.
2. Before pushing, all of these must be green:
   - `cd jbs-contracts && dotnet test --solution JbsContracts.sln -c Release` (needs `JBS_TEST_SQL`, see below)
   - `cd jbs-contracts/web && npx tsc -b && npm run lint && npx vitest run && npm run build`
   - the browser tests (below)
   - `python3 -I tools/check-repo.py .` from the repository root
3. Push to `main`. GitHub Actions runs CI, then deploys to **QA** by itself (about 8 to 10 minutes). Check the run, and tell Jeff when
   it's on QA. A scheduled check-in (about 10 minutes) works well; GitHub is reached with `gh api` only (REST), for example
   `gh api "repos/Jeffa90/ContractMGMT/actions/runs?branch=main&per_page=4" --jq '.workflow_runs[] | [.name,.head_sha[0:7],.status,.conclusion] | @tsv'`.
4. **Production, when Jeff asks:** wait until the QA deploy of the same commit has finished (a second Deploy run while one is going
   cancels itself), then start it:
   `gh api -X POST repos/Jeffa90/ContractMGMT/actions/workflows/deploy.yml/dispatches -f ref=main -f 'inputs[promote-to-production]=true'`.
   It redeploys QA, then Production. Remind Jeff to have a database backup taken first. Report each job's result; if one fails,
   read its log (`gh api repos/Jeffa90/ContractMGMT/actions/jobs/<id>/logs`) and explain the cause plainly.

Every change also needs, as the definition of done in `jbs-contracts/CLAUDE.md` says:
- **A decision row** in `jbs-contracts/docs/decisions.md` (D-number, what was decided, by Jeff and when) and a row in `jbs-contracts/docs/product-spec.md` (slice 9 table).
- **Help kept true**: the screen's "?" text in `jbs-contracts/web/src/help.tsx` and any guide in `jbs-contracts/web/src/helpcentre/guides.json`. A unit test checks
  that each guide's video captions match its steps word for word, so a changed step means re-recording that video (below).
- **Tests for allowed and refused cases** (API), and the browser tests still passing on phone and desktop, light and dark, with axe.

## Setting up a machine (Linux or a cloud container)

Tools: .NET 10 SDK (`global.json`), Node 22, Playwright's Chromium, ffmpeg (help videos), SQL Server 2025 and `mssql-tools18`.

SQL Server was installed from Microsoft's apt packages (Ubuntu 24.04), roughly as below. Not verified from scratch in a new container:
check each step works. Where Docker is available, CI's approach (`mcr.microsoft.com/mssql/server:2025-latest`) also works.

```bash
curl -fsSL https://packages.microsoft.com/keys/microsoft.asc | sudo gpg --dearmor -o /usr/share/keyrings/microsoft-prod.gpg
curl -fsSL https://packages.microsoft.com/config/ubuntu/24.04/mssql-server-2025.list | sudo tee /etc/apt/sources.list.d/mssql-server-2025.list
curl -fsSL https://packages.microsoft.com/config/ubuntu/24.04/prod.list | sudo tee /etc/apt/sources.list.d/mssql-release.list
sudo apt-get update && sudo ACCEPT_EULA=Y apt-get install -y mssql-server mssql-tools18 unixodbc-dev
sudo MSSQL_SA_PASSWORD="<a strong local password>" MSSQL_PID=Developer /opt/mssql/bin/mssql-conf -n setup accept-eula
```

Then keep that local password out of the repository: `export JBS_SA_PASSWORD=...` (or put it in `~/.jbs-sa`). The scripts in
`jbs-contracts/tools/dev` use it:

| Script | What it does |
|---|---|
| `sql-start.sh` | Starts SQL Server if it isn't running (it sometimes stops in a cloud container; run it again) |
| `e2e-app.sh` | A fresh copy of the app for the browser tests on http://localhost:5091 (database E2E, emptied each start) |
| `help-baseline.sh` | Once: the help videos' starting point, a HelpVideos database with only the fictional demo data, backed up |
| `help-app.sh` | Restores that starting point and runs the app on http://localhost:5090 for recording videos |

Test commands:

```bash
export JBS_TEST_SQL="Server=localhost,1433;User Id=sa;Password=$JBS_SA_PASSWORD;TrustServerCertificate=True"
cd jbs-contracts && dotnet test --solution JbsContracts.sln -c Release
```

```bash
cd jbs-contracts/web && npm run build && E2E_BASE_URL=http://localhost:5091 npx playwright test --trace off
```

(start `tools/dev/e2e-app.sh` first, in another shell or in the background; build the front end first, as the app serves `api/wwwroot`)

```bash
cd jbs-contracts/web && BASE=http://localhost:5090 node help-videos/record.cjs <guide id>
```

(run `tools/dev/help-app.sh` first, fresh for each recording; the files land in `web/public/help-videos`)

## Things that bite

- **An old copy of the app still running** on 5090 or 5091 answers instead of the new one (the new one can't bind the port). Stop them
  first: `pkill -f "dotnet run -c Release"; pkill -f JbsContracts.Api`.
- **Restore the help database before starting the app**, never under a running one, or the newest database scripts are lost.
- **Help videos that depend on each other**: `legal-review` expects the contract that `send-to-legal` sends, so record them together
  (`record.cjs send-to-legal legal-review`) from one restore. `register` starts on `/reports?tab=register`.
- **The browser tests run four screen sizes at once against one database.** A test that changes data must pick its own contracts (create
  them, or choose by number, never by list order) so the others aren't disturbed.
- **API tests that change an app-wide setting** (titles, welcome emails, default Legal person, month to month) live in their own
  `[CollectionDefinition(..., DisableParallelization = true)]` and set the setting back in `finally`.
- **Lint rules in the front end:** no `new Date()` or other impure calls while rendering (put them in a helper in `lib/`), and a file
  that exports a component exports only components (shared hooks go in their own file).
- **Shell heredocs**: quote the delimiter (`<<'EOF'`) when the text has backticks or `$`, or the shell eats them.
- **Locked contracts**: Effective contracts change only through a Variation or an audited emergency unlock (admins), including the
  bulk one in the contracts Excel import (D-145). Never add a quiet back door.
- **Settings copied between QA and Production by hand**: database settings (People, Contract fields, Emails and reminders) are not
  deployed; Jeff sets them on each.

## Where things stand (1 Dec 2026)

Live on QA and Production. Recent decisions worth knowing: monthly rolling contracts (D-136), the import switch (D-137), strict
append-only Legal record in Production (D-138), internal names out of the repository (D-139), Go month to month (D-140, switched off
by default, D-141), held-back welcome emails (D-142), a default Legal person (D-143), 50 MB files (D-144), bulk corrections of locked
contracts from Excel (D-145), the Contracts export following the screen (D-146), and Reports, Overview for the Group Head (D-147). Since then: contracts past their end date with no decision as their own list (D-149).

Open, for Jeff to decide or for IT:
- **GitHub:** the Production environment has no required reviewer, so a Production deploy doesn't wait for approval. Suggest adding one.
- **IT:** IIS Application Initialization on the Production server, HSTS, the JBS font files in `Data\fonts`, and backups of the
  database and the Data folder on one schedule (see `go-live.md`).
- **Data:** about 23 Production contracts carry Medius's "no end date" (31/12/9999); the bulk correction (set Evergreen) can fix them.
  Many imported contracts past their end date should be set to Continues until replaced (D-145); owners decide which.
- **Waiting on JBS IT:** signing with DocuSign, two envelopes chained by the app (D-148, `jbs-contracts/docs/features/docusign.md`).
- **Offered, not built:** Ended contracts showing "Ended <date>" in the Contracts key-date column; the Medius import treating
  year-9999 end dates as Evergreen; a Documents column on the register; cycle times (days in Legal, Signing, Approval) on the Overview.
- **QA tidy-up, optional:** the QA site address and email relay still sit in `jbs-contracts/api/appsettings.QA.json` (Jeff chose to leave them), and
  the QA environment still has some of the old app's unused variables.
