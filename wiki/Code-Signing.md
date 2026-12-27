# Code signing

QuantumOps plans to use the [SignPath Foundation](https://signpath.org/) for Windows code signing, subject to approval. The Windows MSI in version 3.6.6 has no publisher signature. Its macOS packages lack Developer ID signing and Apple notarization.

## Check the release you have

1. Find the matching version in [GitHub Releases](https://github.com/michealmueller/qops/releases). Read its signing status and download the matching checksum file.
2. Follow the [code signing policy](https://michealmueller.github.io/qops/signing/) to compare the complete checksum for your filename. Do not install a file that fails verification.
3. For in-app downloads, open **Updates → Update security**. The signed manifest protects the update information. Your operating system checks the installer publisher separately.

If your organization requires a trusted publisher, wait for a release that meets that requirement. See [Updates](Updates.md) for publisher settings or review the [SignPath application details](https://github.com/michealmueller/qops/blob/main/docs/SIGNPATH.md) for project status.
