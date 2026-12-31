# Developer tools

## Inspect a mobile package

Open **Tools → Artifact inspector**. Choose one APK, Android App Bundle (AAB) or iOS application archive (IPA), or drop it on the file area. The inspector reads local metadata and calculates SHA-256. It never runs the package or extracts its files to disk.

![Artifact inspector showing a sample APK’s hash, application ID, SDK versions and permissions](images/Inspector.png)

Choose **Compare package** for a second file. The first column shows your original selection and the second shows the new file. Inspect size, hash equality and changed fields. Select **Choose package** to replace the original.

In the example below, build 84 adds a camera permission and increases the target SDK from 34 to 35.

![Package comparison showing changes to file size, version, target SDK and camera permission between two APKs](images/Comparison.png)

Android results use the base manifest and native library paths. Labels stored as resource references may show an ID. iOS results use the main app’s Info.plist and executable header. Privacy usage keys explain requested access and do not establish granted permissions. Missing fields may be unavailable. The inspector does not authenticate the developer or validate an installer signature.

## Verify a file

Open **Tools → File verification** and choose or drop one file. Select **Copy SHA-256** to copy its digest. To compare a known hash, paste the 64 hexadecimal characters and choose **Verify**. BuildFinch reads the file again before verification.

A matching checksum confirms the file matches the hash you supplied. Check the signature separately if you need to establish who published the checksum.

![File verification showing a matching SHA-256 checksum for a sample APK without a signature check](images/Verification.png)

For a standalone BuildFinch download from 3.10.11 onward, keep the original package filename. Choose **Checksum list** and select `SHA256SUMS.txt`, then choose **Signature** and select `SHA256SUMS.txt.sig` from the same release. Leave **Public key** empty to use the embedded BuildFinch key. Choose **Verify**. Stop on any warning or mismatch. The list covers the MSI, both macOS packages, Linux archive, AppImage, Flatpak and CycloneDX SBOM. From 3.10.12 it also includes the AppImage `.zsync` file. It excludes the Store MSIX.

For other downloads, use a trusted PEM public key and a detached ECDSA/SHA-256 signature in DER format. When a list is selected, the signature covers the list. Without a list it covers the selected file. Compare the displayed key fingerprint with a trusted source. A matching hash alone does not authenticate the publisher. For checksum lists, use one SHA-256 digest, two spaces and the exact filename on each line.

## Convert a Unix timestamp

Choose **Tools → Timestamp converter**. This tool runs locally and works offline.

![Timestamp converter with a unit selector and UTC and local results](images/Timestamp.png)

1. Select **Seconds** and enter `1704067200`. The UTC result is January 1, 2024 at midnight.
2. Switch to **Milliseconds** and enter `1704067200000`. You should see the same instant.
3. Compare UTC with Local to interpret a log entry in your computer’s time zone. Choose **Use current time** to replace the input with the current time.

**Auto** treats up to ten digits as seconds and longer values as milliseconds. For dates near 1970 or far in the future, choose the unit explicitly.

## Convert a date to Unix time

Choose **Auto** or **Date & time** and paste `2024-01-01T01:00:00+01:00`. The result is `1704067200` seconds. A date without a time zone uses UTC. Use the copy buttons to copy a single result without its label.

Use [Service Monitor](Service-Monitor.md) for recurring HTTP checks. Unlike timestamp conversion, monitoring sends requests over the network.
