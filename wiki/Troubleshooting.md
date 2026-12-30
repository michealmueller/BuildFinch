# Troubleshooting

## Expo connects but a project is missing

Confirm which account owns the project and check the project selector. Verify your Expo membership and token permissions. After a role change, refresh to reload permissions. If a saved token is invalid, replace it on the connection screen.

## The app asks for a token after restart

Check for a temporary-token notice. On Linux, confirm that libsecret is installed and an unlocked Secret Service provider is running. See [credential storage](Privacy-and-Security.md).

## Download is disabled or fails

Clear filters and refresh. Confirm the build finished, has an available artifact and has not expired. Check free space and write access to the destination. Select the original project before using [Retry](Downloads.md).

## A service looks down

Check your network and VPN, then run **Check** on the affected service. Review its status, timeout and URL. Confirm it accepts a GET request without credentials. Pausing a service stops its checks.

## The installer or updater stops

Check [package signing and checksums](https://michealmueller.github.io/BuildFinch/signing/) and **Updates → Update security**. Stop on a failed signature or checksum. On a managed device, ask your administrator about publisher requirements.

Open **Settings → Logs & Diagnostics** and search for **Windows Setup** or **Updates**. Select **Refresh logs** after setup finishes. Starting with 3.10.7, the standalone Windows updater requests verbose logs for upgrades and rollbacks it launches. Older updaters and manually launched installers may have no trace here. Share the filtered events only. Raw MSI traces can contain private details.

## Report a problem

Open **Settings → Run diagnostics**, then choose **Copy report**. Review it before sharing. Include the app version, operating system, steps and expected outcome in a [GitHub issue](https://github.com/michealmueller/BuildFinch/issues). Issues are public. Remove credentials, private URLs, project details and personal information.
