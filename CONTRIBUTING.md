# Contributing to QuantumOps

QuantumOps is licensed under the [MIT License](LICENSE). Keep the copyright
and permission notices with copies and substantial portions of the software.
Contributions must be compatible with MIT. This repository remains private.

1. Start from the current main branch. Create a short-lived branch for your change.
2. Use fictional accounts, projects and build records in tests. Keep real credentials,
   private identifiers, customer files, local profiles and installers out of Git.
3. Run `dotnet test QuantumOps.slnx`, `dotnet run --project tests/Transfer` and
   `pwsh ./packaging/test-readiness.ps1`. On Windows, run `dotnet run --project tests/TraySmoke`
   after tray changes. See the [test guide](docs/TESTING.md) for SDK requirements.
4. Run `gitleaks git --redact=100 --log-opts=--all .` locally. The Secret scan workflow
   checks pushes and pull requests. Never paste secrets into a pull request, test or log.
5. Open a private pull request describing the change, tests and upgrade implications.
   Include only material you are authorized to contribute. Wait for maintainer review.

Report a suspected leak directly to the maintainers in private. Revoke any
exposed credentials at the provider and coordinate cleanup before pushing fixes.
