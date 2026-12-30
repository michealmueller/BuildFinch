# Domain monitoring privacy review

Scheduled domain monitoring is off by default. Starting it stores the domain, optional DKIM selector, preferences, timestamps, expiration dates, statuses and record fingerprints locally for comparison. The app queries configured DNS and HTTPS while running, including in the tray. Registry requests and desktop alerts are separate choices. Alerts can display domain names. History expires after 1, 7 or 30 days while running or on next start. Clear service readings to erase samples or remove a watch to erase its configuration.

## Boundaries and residual risk

- One-off scans never opt users into recurring requests. Watch settings are independent of the one-off panel. Public resolver comparisons, sender inputs, blocklists and policy downloads are excluded. An enabled registration check uses IANA and the registry.
- Local files inherit OS profile permissions. Fingerprints can reveal whether a guessed public record matches. Treat them as sensitive. No raw records, contacts, credentials or HTTP bodies are included. Diagnostic sharing is on by default in builds configured for Better Stack and can be turned off in Settings. It includes fixed events for opening the tool and completing or failing checks. No target, findings or fingerprint is sent in these events.
- DNS, HTTPS and registry operators may log requests. Deleting a local watch cannot remove those logs or old OS notifications. Paused watches keep configuration and age out samples. Privacy cleanup refuses to run during a check.
- Tests exercise opt-in, suppression of repeat checks, retention, record comparison, alerts, restart and deletion. Use fictional records for tests.
