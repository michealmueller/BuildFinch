# Network Diagnostics

Choose **Tools → Network Diagnostics** to check a connection without signing in to Expo.

![Network Diagnostics before running a check](images/Network.png)

1. Enter a hostname such as `github.com` or a read-only HTTPS URL on port 443. Leave out credentials, secrets, query strings and fragments.
2. Choose **Run checks**. The check runs from this device. Use **Cancel** or leave the tool to stop it.
3. Review the results. **Copy report** copies the status, timings and guidance without the hostname, IP addresses, proxy address or URL.

## Read the results

- **Network** indicates whether the system reports an available interface. A Wi-Fi connection alone cannot confirm internet access.
- **DNS** shows whether the host resolved locally. A proxy can sometimes resolve a name even if the local lookup failed.
- **Proxy** describes the system route for this site. Browsers can use different settings.
- **HTTPS** shows the result of a GET request and the time to receive its headers. A redirect or error status means the site responded. BuildFinch does not follow redirects.

If one site fails, try another known site. For recurring checks of services you manage, use [Service Monitor](Service-Monitor.md).

BuildFinch keeps these results in the current view. The site, DNS resolver or proxy may log requests. Copied reports can remain in clipboard history.
