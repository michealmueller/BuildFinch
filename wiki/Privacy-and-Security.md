# Privacy and security

[Domain Health](Domain-Health.md) sends DNS and HTTPS requests on demand. SPF and DMARC lookups can query additional DNS names. Expanded SPF inputs can disclose sender details in DNS queries. BIMI, TLS-RPT and MTA-STS checks use the configured DNS servers. Optional DNSSEC checks send the domain to Google Public DNS over HTTPS. Optional registration checks download the public IANA directory and send the exact domain to the registry RDAP service. The optional MTA-STS policy request contacts the domain’s mta-sts host over HTTPS. Optional comparisons contact Cloudflare and Google. Checking reputation discloses the selected IP via DNS to PSBL and DroneBL. Redacted clipboard reports and JSON files can outlive the view.

## Before signing in

Create a personal token with only the Expo access you need. Paste it into the masked connection field. Never include it in a screenshot, support request or service URL.

BuildFinch tries to save a verified token in Windows Credential Manager, macOS Keychain or Linux Secret Service. A temporary token lasts until you quit. Other preferences and activity can still be written to disk.

## What stays on the device

Saved notes, QA checklists and build identifiers from earlier versions remain in your local profile. The current version does not display or modify these reviews. Privacy Center keeps these files when clearing histories and cache. Automatic downloads store a project rule and folder path when enabled. Session-only mode disables automatic downloads.

Favorites, settings, project selections, budgets, optional cached builds and activity can persist. Download history contains paths. Service Monitor stores endpoint names, URLs and up to 60 readings and 720 hourly summaries per service. Privacy Center clears both types of readings. Notifications and shared Expo links can expose project details.

## Review local storage

Open **Settings → Privacy Center** to see approximate on-disk sizes for app files by category.

![Privacy Center showing storage categories](images/Privacy.png)

Use **Clear** for an individual category or **Clear histories and cache** for all four. Review the scope and select **Confirm cleanup**. This removes offline catalogs, notification history, download records and checksums, or service readings and incidents across projects. Clearing records cannot be undone. New activity and subsequent refreshes can save new data. Open views can retain data until you quit.

Cleanup keeps credentials, service definitions, preferences, favorites, projects, budgets, update files, downloads and exports. Some categories retain a settings file even after history is cleared. Storage totals exclude system credential storage and files outside the app profile.

## Disconnect or revoke access

1. Finish transfers and choose **Settings → Forget token**. This closes the app and removes the local credential, recent and default projects and offline catalogs. Favorites, history and files can remain.
2. To invalidate the token itself, [revoke it in Expo](https://expo.dev/settings/access-tokens).
3. Clear unwanted download history, remove saved services and manage exported or downloaded files separately. Review the [privacy policy](https://michealmueller.github.io/BuildFinch/privacy/) for remaining storage locations.

For installer verification see [Updates](Updates.md).

## Session mode and retention

Open Settings → Privacy Center → Session mode and service retention. Select session-only mode, quit completely (including the tray) and reopen. Check for the Session only notice in Tools before entering data. The saved profile stays separate. To return, clear the checkbox and quit and reopen. Session credentials, projects, preferences, favorites, searches, budgets, monitors and histories stay in memory. Updates, the mode choice, downloaded files and explicit exports persist. Clipboard and notification history can persist outside the app. Session cleanup and Forget token leave the saved profile untouched.

Choose a service retention period and confirm to remove older readings, hourly totals, resolved incidents and maintenance history immediately. Further cleanup runs at startup, on writes and hourly while running. Count limits keep the existing caps. Open incidents stay until resolved. Domain watch limits are separate.
