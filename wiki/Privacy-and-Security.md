# Privacy and security

## Before signing in

Create a personal token with only the Expo access you need. Paste it into the masked connection field. Never include it in a screenshot, support request or service URL.

QuantumOps tries to save a verified token in Windows Credential Manager, macOS Keychain or Linux Secret Service. A temporary token lasts until you quit. Other preferences and activity can still be written to disk.

## What stays on the device

Favorites, settings, project selections, budgets, optional cached builds and activity can persist. Download history contains paths. Service Monitor stores endpoint names, URLs and recent results. Notifications and shared Expo links can expose project details.

## Disconnect or revoke access

1. Finish transfers and choose **Settings → Forget token**. This closes the app and removes the local credential and offline catalogs. Favorites, history and files can remain.
2. To invalidate the token itself, [revoke it in Expo](https://expo.dev/settings/access-tokens).
3. Clear unwanted download history, remove saved services and manage exported or downloaded files separately. Review the [privacy policy](https://michealmueller.github.io/qops/privacy/) for remaining storage locations.

For installer verification see [Updates](Updates.md).
