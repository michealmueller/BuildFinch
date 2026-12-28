# Domain Health

Open **Home → Domain Health** or use Quick search. No Expo sign-in or API key is required.

![Domain Health with separate DNS and reputation checks](images/Domain.png)

## Check a domain

1. Enter a bare domain such as `example.org` or an IP address. Leave out the scheme, port, path and credentials. For DKIM, enter the selector from the message signature’s `s=` field and use its signing domain.
2. Choose **Run checks**. QuantumOps queries the device’s configured DNS servers and requests the host’s HTTPS root without following redirects. For an IP it requests reverse DNS (PTR). **Cancel** or leave the view to stop.
3. Review the HTTP status, certificate expiry, mail findings and DNS values. TTL is the remaining cache lifetime in seconds. A missing record is different from a lookup failure.
4. To compare answers, enable **Compare DNS with Cloudflare and Google** before running. This sends the DNS names to both public resolvers. Avoid this option for internal names. Caching and regional routing can produce different answers.

## Read the mail checks

Lower MX preferences take priority. A null MX explicitly declines mail. SPF shows a static count of top-level lookup terms. Nested policies and macros require further review. DMARC shows the policy published at the selected domain. DKIM checks for a key tag. These checks cannot establish authentication or delivery for a message.

## Check a sending IP

Enter a public sending IPv4 address or choose a resolved address after confirming it sends your mail. A website address or inbound mail server may be unrelated. Choose **Check reputation** to disclose the address through the selected DNS resolver to [PSBL](https://psbl.org/) for spam activity and [DroneBL](https://www.dronebl.org/classes) for network abuse. Providers and resolvers may log requests.

The default **Device** resolver may filter blocklist responses. QuantumOps verifies each list with test records first. If you see **Unavailable**, you can choose **Cloudflare** or **Google** and retry if your network permits it. QuantumOps never switches to a public resolver automatically.

**Not listed** applies only to that address and provider. **Restricted** means access was refused. **Unavailable** includes failed test lookups, timeouts and unrecognized replies. Check resolver access before retrying. A listing is a reason to investigate.

## Share a report

Expand **Preview redacted JSON**. **Copy report** and **Export JSON** use only check names and statuses. The view keeps no persistent history. Clipboard history and saved files can remain after you leave.
