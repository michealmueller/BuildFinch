# Domain Health

Open **Tools → Domain Health** or use Quick search. No Expo sign-in or API key is required.

![Domain Health with separate DNS and reputation checks](images/Domain.png)

## Check a domain

1. Enter a bare domain such as `example.org` or an IP address. Leave out the scheme, port, path and credentials. For DKIM, enter the selector from the message signature’s `s=` field and use its signing domain.
2. Choose **Run checks**. BuildFinch queries the device’s configured DNS servers and requests the host’s HTTPS root without following redirects. For an IP it requests reverse DNS (PTR). **Cancel** or leave the view to stop.
3. Review the HTTP status, certificate expiry, mail findings and DNS values. TTL is the remaining cache lifetime in seconds. A missing record is different from a lookup failure.
4. To compare answers, enable **Compare DNS with Cloudflare and Google** before running. This sends the DNS names to both public resolvers. Avoid this option for internal names. Under DNS propagation, compare the record counts and shortest TTL from each resolver. Agreement covers only these resolvers at this moment. Caching and regional routing can produce different answers.

## Review and compare scans

Expand the groups below **Overview**. An unavailable lookup gives no verdict. Empty optional DNS record types are informational. **Copy value** places the raw DNS value on the clipboard, where it can persist.

Review certificate subjects, issuers, validity dates and fingerprints under **View certificates**. Header findings cover the first HTTPS response, including redirects. They check HSTS, content type protection, referrer policy and basic content security policy directives for HTML. A passing header check cannot establish overall site security.

Choose **Run checks** again without changing inputs to compare the two most recent successful scans. DNS order, remaining TTL and response timing are ignored. Changes stay in this view and are excluded from reports. DNS caches can delay visible changes.

## Read the mail checks

Lower MX preferences take priority. A null MX explicitly declines mail. The DNS checks describe configuration. They cannot prove that a particular message passed authentication or was delivered.

- **SPF** follows includes and redirects, counting repeated terms even when DNS answers are cached. A result over ten signals a possible lookup limit violation. A specific sender can match earlier. Cycles, missing policies and unanswered queries are reported separately.
- **SPF macro inputs** lets you supply an envelope sender, sending IP and HELO hostname. Use fictional values where possible. While expanded, those inputs may appear in derived DNS queries and on screen. Collapse the panel to exclude them. The validated hostname macro checks reverse DNS against forward addresses. This check is separate from blocklist queries.
- **DMARC** shows the policy source. If no direct policy exists, Domain Health queries up to seven parent names. For inherited policies it checks the subdomain policy (sp) or nonexistent domain policy (np) before falling back to p.
- **DKIM** checks the selector record, key encoding, RSA public key structure and size, Ed25519 key length and service and hash restrictions. Verify signatures separately using a signed message.

## Check a sending IP

Enter a public sending IPv4 address or choose a resolved address after confirming it sends your mail. A website address or inbound mail server may be unrelated. Choose **Check reputation** to disclose the address through the selected DNS resolver to [PSBL](https://psbl.org/) for spam activity and [DroneBL](https://www.dronebl.org/classes) for network abuse. Providers and resolvers may log requests.

The default **Device** resolver may filter blocklist responses. BuildFinch verifies each list with test records first. If you see **Unavailable**, you can choose **Cloudflare** or **Google** and retry if your network permits it. BuildFinch never switches to a public resolver automatically.

**Not listed** applies only to that address and provider. **Restricted** means access was refused. **Unavailable** includes failed test lookups, timeouts and unrecognized replies. Check resolver access before retrying. A listing is a reason to investigate.

## Share a report

Expand **Preview redacted JSON**. **Copy report** and **Export JSON** use only check names and statuses. One-off reports stay in memory. Clipboard history and saved files can remain after you leave.

Select **Add to Service Monitor** after a scan to save the HTTPS root locally and start recurring checks. Only the endpoint and its name are copied. Use **Tools → Service Monitor** to edit or pause the service.

## Mail delivery and domain lookups

For a domain, BuildFinch also checks the default BIMI logo location, the MTA-STS policy identifier and TLS-RPT reporting destinations in DNS. These are configuration checks. BuildFinch does not download logos, validate evidence certificates or send test mail. Missing optional policies are informational.

Expand **Optional domain lookups** and select individual services before running. Collapse the section to clear the selections. These lookups skip IP addresses. Avoid using private names.

- **DNSSEC** shows whether Google Public DNS authenticated the A response over DNS over HTTPS. Validation takes place at the resolver. Unconfirmed answers may include unsigned aliases. A failed lookup leaves the result unavailable.
- **Registration** downloads the IANA directory and queries the listed HTTPS RDAP registry for the exact name. Try the registered domain if a subdomain has no match. Expiration dates within 30 days are flagged. Confirm billing and renewal with your registrar.
- **MTA-STS** fetches the published policy from the mta-sts host over HTTPS when there is a valid DNS identifier. Review its mode, cache lifetime and MX coverage. The app does not follow redirects or attempt SMTP delivery.

Successful registration checks share the domain and expiration date with the Tools dashboard until the app exits.

## Scheduled domain monitoring

Enter a domain and optional selector, expand **Scheduled domain monitoring**, select frequency and retention, then select **Start monitoring**. Use **Pause**, **Check now** or **Remove** for a saved domain. Expand **Compare saved checks** and choose two timestamps. Unavailable checks are excluded from value comparisons. Expiry reminders start at 30 days. Checks use device DNS and HTTPS, never reputation lists or SPF sender inputs.

Scheduled domain monitoring is off by default. Starting it stores the domain, optional DKIM selector, preferences, timestamps, expiration dates, statuses and record fingerprints locally for comparison. The app queries configured DNS and HTTPS while running, including in the tray. Registry requests and desktop alerts are separate choices. Alerts can display domain names. History expires after 1, 7 or 30 days while running or on next start. Clear service readings to erase samples or remove a watch to erase its configuration.

Choose **Export PDF** for a printable list of check names and statuses. Like JSON it omits the domain and record values.
