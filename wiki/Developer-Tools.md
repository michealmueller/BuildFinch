# Developer tools

## Convert a Unix timestamp

Choose **Home → Timestamp converter**. This tool runs locally and works offline.

![Timestamp converter with a unit selector and UTC and local results](images/Timestamp.png)

1. Select **Seconds** and enter `1704067200`. The UTC result is January 1, 2024 at midnight.
2. Switch to **Milliseconds** and enter `1704067200000`. You should see the same instant.
3. Compare UTC with Local to interpret a log entry in your computer’s time zone. Choose **Use current time** to replace the input with the current time.

If a recent event appears near 1970, check the units. A modern Unix timestamp usually has ten digits in seconds and thirteen in milliseconds.

Use [Service Monitor](Service-Monitor.md) for recurring HTTP checks. Unlike timestamp conversion, monitoring sends requests over the network.
