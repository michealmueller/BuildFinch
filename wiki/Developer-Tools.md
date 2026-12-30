# Developer tools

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
