# JBS Contracts

The contracts app for JBS Australia: raise a contract, work it through Legal, sign it, have the Group Head approve it, and never miss a notice date. One ASP.NET Core (.NET 10) site on IIS with a React front end, SQL Server and Windows sign-in. JBS data stays on JBS servers.

- The app: `jbs-contracts/` (start with `jbs-contracts/CLAUDE.md` and `jbs-contracts/docs/product-spec.md`)
- Decisions: `jbs-contracts/docs/decisions.md`
- Going live and looking after it (IT and DBA): `jbs-contracts/docs/go-live.md`
- QA server facts: `docs/jbs/QA_CONFIGURATION_RECORD.md`
- Pipeline: `.github/workflows/` (CI on every push; QA deploys automatically; Production only by hand)

Everything in this repository is fictional demo or test data. Never commit credentials, contracts, supplier pricing or personal information (`SECURITY-NOTICE.md`).

The old Enterprise Contract Platform that this replaced is in git history under the tag `legacy-ecp-final`.
