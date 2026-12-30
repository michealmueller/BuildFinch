# Contributing to BuildFinch

BuildFinch is licensed under the [MIT License](LICENSE). Keep the copyright
and permission notices with copies and substantial portions of the software.
Contributions must be compatible with MIT. The [repository](https://github.com/michealmueller/BuildFinch) and its releases are public.

1. Start from the current main branch. Create a short-lived branch for your change.
2. Use fictional accounts, projects and build records in tests. Keep real credentials,
   private identifiers, customer files, local profiles and installers out of Git.
3. Run the [focused checks](docs/TESTING.md#focused-local-checks) for your changes
   and `pwsh ./packaging/test-readiness.ps1` on the staged tree. For a version
   bump, run `./packaging/test-version.ps1`. GitHub Actions runs the full
   desktop, transfer and packaging suites on main before signing.
4. Run `gitleaks git --redact=100 --log-opts=--all .` locally. The Secret scan workflow
   checks pushes and pull requests. Never paste secrets into a pull request, test or log.
5. Open a pull request against protected `main` describing the change, tests and upgrade implications.
   Include only material you are authorized to contribute. Wait for review by @michealmueller. New commits dismiss stale approvals. Never run unreviewed code on the release signing account.

Report a suspected leak directly to the maintainers in private. Revoke any
exposed credentials at the provider and coordinate cleanup before pushing fixes.

## Website

The [Pages workflow](.github/workflows/pages.yml) publishes `pages/` from
`main`. Keep project documentation in `docs/`. Treat every file in
`pages/` as public. Keep links relative to support the `/BuildFinch/` base
path and preserve `privacy/` as a stable URL for the Store listing. The
homepage gets package links from the latest complete stable GitHub release.
Review the signing notice and privacy policy when app behavior changes.

Run `node --test tests/site.test.mjs` with Node 22.7+ and preview locally with
`python -m http.server 8000 --bind 127.0.0.1 --directory pages`. Check the
mobile menu, preview tabs, download targets and privacy link in a browser.
No build step is needed. Inter is served locally under the
[SIL Open Font License](pages/assets/inter-license.txt).
