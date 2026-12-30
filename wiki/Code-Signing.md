# Code signing

The Windows MSI in version 3.10.11 has no publisher signature. Its macOS packages lack Developer ID signing and Apple notarization.

## Check the release you have

1. Find the matching version in [GitHub Releases](https://github.com/michealmueller/BuildFinch/releases). Read its signing status and download the matching checksum file.
2. Follow the [code signing policy](https://michealmueller.github.io/BuildFinch/signing/) to verify `SHA256SUMS.txt.sig` with the trusted BuildFinch public key for releases from 3.10.11 onward. Then compare the full checksum for your filename. Do not install a file that fails verification.
3. For in-app downloads, open **Updates → Update security**. The signed manifest protects the update information. Your operating system checks the installer publisher separately.

If your organization requires a trusted publisher, wait for a release that meets that requirement. See [Updates](Updates.md) for publisher settings.
