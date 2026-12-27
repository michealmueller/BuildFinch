# SignPath Foundation application and Windows signing

**Status on December 27, 2026** — Windows signing through SignPath Foundation is planned and subject to approval. The project has no confirmed approval or verified SignPath-signed release. This document records public application information. Keep correspondence, identity documents, account details, tokens and signing credentials outside the repository.

## Application details

| Field | Public information |
| --- | --- |
| Project | QuantumOps |
| Description | QuantumOps is a free, open-source desktop app for managing Expo builds, monitoring services and converting Unix timestamps on Windows, macOS and Linux. |
| Source | [michealmueller/qops](https://github.com/michealmueller/qops) |
| License | [MIT starting with 3.3.2](../LICENSE) |
| Project homepage | [QuantumOps](https://michealmueller.github.io/qops/) |
| Download URL | [QuantumOps downloads](https://michealmueller.github.io/qops/downloads/) |
| Policies | [Code signing policy](https://michealmueller.github.io/qops/signing/) and [privacy policy](https://michealmueller.github.io/qops/privacy/) |
| Release process | [GitHub releases](https://github.com/michealmueller/qops/releases), [installer workflow](../.github/workflows/installers.yml) and [packaging guide](../packaging/README.md) |
| Requested scope | Windows Authenticode signing of QuantumOps.exe, QuantumOps.dll and the standalone x64 MSI |

[PR #24](https://github.com/michealmueller/qops/pull/24) added the download page. It returned HTTP 200 and included the planned SignPath Foundation disclosure on December 27. The [application](https://signpath.org/apply) asks about provider use. Confirm acceptable wording with SignPath if necessary. An application or approval alone does not establish that a package has been signed.

## Public evidence snapshot

On December 27, 2026, the [repository metadata](https://api.github.com/repos/michealmueller/qops) showed a creation date of December 25, 2026, zero stars and zero forks. The [release API](https://api.github.com/repos/michealmueller/qops/releases?per_page=100) listed 17 public stable releases from 3.3.0 through 3.6.6.

The four standalone files per release recorded **183 downloads across 68 assets**. For [3.6.6](https://github.com/michealmueller/qops/releases/tag/3.6.6), GitHub recorded two MSI downloads and one each for Apple silicon, Intel and Linux. These counters can include CI verification, repeat downloads and the maintainers’ own checks. They cannot establish user counts, installations or independent adoption.

To refresh, page through all public releases, exclude drafts and prereleases, and sum the download counts for the Windows MSI, both macOS PKGs and Linux tar.gz only. Exclude the Store MSIX, checksums, manifest and signature. Record the observation date. Add independent reviews or community contributions only when verifiable.

## Before activating signing

1. Review the [Foundation terms](https://signpath.org/terms) for project reputation, repository control, licensing and user privacy. Verify bundled dependencies, [uninstall instructions](../wiki/Installation.md), data transfers and any required installer choices.
2. Confirm the approved project, artifact scope, release policy, MFA and roles. Document the actual committers, reviewers and signing approvers. Require manual approval for every signing request.
3. Adapt the local-certificate path in [production signing](../packaging/README.md#production-signing) to verified builds from reviewed source. Pin actions, restrict credentials to the protected release environment and keep secrets out of PR builds. Restrict signing to project-owned binaries with matching product and version metadata.
4. Verify timestamps, trust and matching publishers on the executable, DLL and MSI. Test a clean Windows install and upgrade. Generate checksums and update metadata from the final packages before signing the update manifest. Preserve the separate Store MSIX, update verification key and macOS Developer ID process.
5. Review the homepage, downloads, signing policy, Wiki, README, [draft generator](../packaging/new-draft.ps1) and [site tests](../tests/site.test.mjs). The Foundation currently requests the attribution “Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)”. Use it when applicable and link the privacy policy. Identify the first verified signed version and retain accurate historical status.
6. Run the website, packaging and updater checks. Verify release signatures and obtain release approval before publication.
