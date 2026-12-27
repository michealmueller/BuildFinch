# Analytics and costs

## Investigate a failed release

Open **Analytics** and select a date range. Filter by platform and environment. Check the number of builds behind the success rate before comparing periods. One failure out of three builds changes the rate by about 33 percentage points.

![Analytics with build outcomes, profile comparisons and a failed build](images/Analytics.png)

Check the profile breakdown and choose **View failure** for the affected build. Compare it with a successful build in [Builds](Expo-Build-Manager.md).

## Review estimated costs

Open **Costs & budgets** and confirm the scope before reading totals. Project spending estimates use gross build costs before account credits. Account usage and overage can update at different times. Use Expo receipts for billed amounts.

![Costs and budgets with estimates and breakdowns for a fictional project](images/Costs.png)

Check pricing coverage first. A dash means data is unavailable. **Export CSV** includes project names and build IDs, so keep exports private.

## Set a monthly budget

Choose **Set budget**, enter a USD amount and select alert thresholds. For a $100 budget, 80% and 100% give you an early warning at $80 and another at $100. Tracking follows the UTC calendar month. Budgets alert you without stopping builds or changing the Expo plan. Enable desktop alerts in [Notifications](Settings.md).
