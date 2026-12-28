# Service Monitor

Use **Home → Service Monitor** to check a service you manage. Checks run directly from this computer. A failed check can reflect a local network problem.

![Service Monitor with a sample outage and a response time chart](images/Monitor.png)

## Add a check

1. Enter a short name and a read-only HTTP or HTTPS health URL. Choose an endpoint that accepts GET requests. Leave credentials, query strings and fragments out of the URL.
2. Expand **Group and check settings** to set a group, slow-response threshold, timeout and failure count.
3. Select **Add service**. The first check runs immediately. Choose a recurring interval of 1, 5 or 15 minutes.

## Interpret the results

**Uptime** is the share of successful HTTP 2xx checks among the most recent 60 samples, including manual checks. This percentage does not measure elapsed time. **Avg** includes only checks that returned an HTTP status. The countdown shows the next scheduled check. A manual check leaves the schedule unchanged.

**Check** refreshes one service. **Check now** includes every active service, even rows hidden by a filter. A slow response and a failed request have different meanings. Review the HTTP status and latency before changing thresholds.

With **Desktop alerts** enabled, the failure count controls when an alert appears. A service can show Down before reaching that count. Recovery alerts follow an announced outage. Certificate warnings begin within 14 days of expiry.

## Investigate an incident

Choose **History** to see response times in order, with the newest check on the right. Short red marks can indicate missing HTTP responses. Down services show elapsed time since the first observed failure and the last known success, when available. Time away from the app can be included.

**Check failed services** rechecks all down services, including those hidden by filters. Paused services are skipped. If multiple hosts have connection failures during one sweep, QuantumOps can group the alerts. Check [Network Diagnostics](Network-Diagnostics.md) before treating this as a confirmed outage. Each check still counts toward sampled uptime.

With desktop alerts enabled, choose **Mute for 1 hour** during maintenance. Checks continue. Alerts resume when you choose **Unmute**, the hour ends or the app restarts.

## Stop checking

Use **Pause** to retain the history or **Remove** to delete that service and its local history. Closing to the tray can leave monitoring active. Quit the app to stop all checks.
