namespace BuildFinch;

sealed partial class ExpoClient
{
    const string CostFields = "id platform status buildProfile createdAt workerStartedAt resourceClassDisplayName parentBuild{id}";
    const string CostAccess = """
        query CostAccess($appId:String!,$date:DateTime!){
          app{byId(appId:$appId){id slug ownerAccount{id name
            viewerUserPermission2{effectivePermissions}
            billingPeriod(date:$date){start end}
          }}}
        }
        """;
    const string MetricFields = """
        billingPeriodStart billingPeriodEnd updatedAt limits{buildCreditCents}
        metrics{metricKey quantity costCents isPriced}
        """;
    const string BillingQuery = "query BuildUsage($id:String!,$date:DateTime!){account{byId(accountId:$id){id " +
        "billingPeriodUsage(date:$date){" + MetricFields + "}}}}";
    const string OverageQuery = """
        query BuildOverage($id:String!,$date:DateTime!){account{byId(accountId:$id){id
          usageMetrics{byBillingPeriod(date:$date,service:BUILDS){
            totalCost billingPeriod{start end} unavailableServiceUsageMetrics{service}
          }}
        }}}
        """;
    const string AccountHistory = "query CostHistory($id:String!,$after:String){account{byId(accountId:$id){id " +
        "appsPaginated(first:10,after:$after){edges{node{id slug builds(limit:50,offset:0){" +
        CostFields + "}}} pageInfo{endCursor hasNextPage}}}}}";
    const string ProjectHistory = "query MoreCosts($appId:String!,$offset:Int!){app{byId(appId:$appId){id slug " +
        "ownerAccount{id} builds(limit:50,offset:$offset){" + CostFields + "}}}}";

    const string PaymentQuery = """
        query PaymentHistory($id:String!){account{byId(accountId:$id){
          id viewerUserPermission2{effectivePermissions}
          billing{charges{id paid wasRefunded createdAt}}
        }}}
        """;
    internal record Payment(string Id, bool Paid, bool WasRefunded, DateTimeOffset CreatedAt)
    {
        public string Status => WasRefunded ? "Refunded" : Paid ? "Paid" : "Unpaid";
    }
    record Billing(Payment?[]? Charges);
    record CostData(Expo.Lookup<CostApp>? App, Expo.Lookup<CostOwner>? Account);
    record CostApp(string Id, string Slug, CostOwner? OwnerAccount, CostBuild[]? Builds);
    record Cycle(DateTimeOffset Start, DateTimeOffset End);
    record Overage(decimal? TotalCost, Cycle BillingPeriod, object[] UnavailableServiceUsageMetrics);
    record UsageTotals(Overage? ByBillingPeriod);
    record ProjectEdges(Edge[] Edges, Expo.PageInfo PageInfo);
    record Edge(CostApp Node);
    record CostOwner(string Id, string Name, Expo.ViewerAccess? ViewerUserPermission2, Cycle? BillingPeriod,
        BillingUsage? BillingPeriodUsage, UsageTotals? UsageMetrics, ProjectEdges? AppsPaginated, Billing? Billing);

    static bool PaymentAccess(CostOwner owner) =>
        AccountAccess.From(owner.Id, owner.ViewerUserPermission2?.EffectivePermissions)?.CanReadPayments == true;

    internal async Task<Payment[]> Payments(CostReport report, CancellationToken ct)
    {
        if (token == null || ActiveId != report.ActiveId || !report.CanViewPayments)
            throw new UnauthorizedAccessException();
        var result = await QueryData<CostData>(token, PaymentQuery, new { id = report.AccountId }, ct);
        var owner = result.Account?.ById;
        if (owner?.Id != report.AccountId || !PaymentAccess(owner)) throw new UnauthorizedAccessException();
        if (owner.Billing?.Charges == null) throw new InvalidDataException();
        return owner.Billing.Charges.OfType<Payment>()
            .Where(c => !string.IsNullOrWhiteSpace(c.Id) && c.CreatedAt != default)
            .DistinctBy(c => c.Id).OrderByDescending(c => c.CreatedAt).ToArray();
    }

    internal async Task<CostReport> ReadCosts(string project, DateTimeOffset now, CancellationToken ct,
        string? expectedAccount = null)
    {
        var auth = token ?? throw new UnauthorizedAccessException();
        var appId = ProjectFor(project);
        var access = await QueryData<CostData>(auth, CostAccess, new { appId, date = now }, ct);
        var app = access.App?.ById;
        if (app?.Id != appId || app.OwnerAccount is not { Id.Length: > 0, Name.Length: > 0 } owner ||
            expectedAccount != null && owner.Id != expectedAccount ||
            AccountAccess.From(owner.Id, owner.ViewerUserPermission2?.EffectivePermissions)?.CanReadUsage != true)
            throw new UnauthorizedAccessException();
        if (owner.BillingPeriod is not { } cycle || cycle.Start > now || cycle.End <= now || cycle.Start == default)
            throw new InvalidDataException();

        async Task<CostOwner?> Optional(string query, object variables)
        {
            try
            {
                var result = (await QueryData<CostData>(auth, query, variables, ct)).Account?.ById;
                if (result?.Id != owner.Id) throw new UnauthorizedAccessException();
                return result;
            }
            catch (InvalidDataException) { return null; } // unavailable field or plan
        }

        // A calendar month may span two Expo cycles. Include the preceding month for comparisons.
        var earliest = new DateTimeOffset(now.UtcDateTime.Year, now.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(-1);
        var usage = new List<BillingUsage>();
        var date = now;
        for (var i = 0; i < 4 && date >= earliest; i++)
        {
            var period = (await Optional(BillingQuery, new { id = owner.Id, date }))?.BillingPeriodUsage;
            if (period?.Metrics == null || !period.Contains(date) || period.UpdatedAt == default ||
                period.BillingPeriodStart == default || period.Metrics.Any(m => string.IsNullOrEmpty(m?.MetricKey))) break;
            if (i == 0 && (period.BillingPeriodStart != cycle.Start || period.BillingPeriodEnd != cycle.End)) break;
            usage.Add(period);
            date = period.BillingPeriodStart.AddSeconds(-1);
        }
        var service = (await Optional(OverageQuery, new { id = owner.Id, date = now }))?.UsageMetrics?.ByBillingPeriod;
        decimal? overage = service is { TotalCost: >= 0, UnavailableServiceUsageMetrics.Length: 0 } &&
            service.BillingPeriod == cycle ? service.TotalCost / 100m : null;
        if (usage.Count == 0 && overage == null) throw new InvalidDataException();

        var apps = new Dictionary<string,CostApp>();
        string? after = null;
        var all = false;
        for (var page = 0; page < 5; page++)
        {
            var directory = (await Optional(AccountHistory, new { id = owner.Id, after }))?.AppsPaginated;
            if (directory?.Edges == null || directory.PageInfo == null) break;
            foreach (var edge in directory.Edges)
            {
                if (edge?.Node is not { Slug.Length: > 0 } node || !Guid.TryParseExact(node.Id, "D", out _) ||
                    !apps.TryAdd(node.Id, node)) throw new InvalidDataException();
            }
            if (!directory.PageInfo.HasNextPage) { all = apps.ContainsKey(appId); break; }
            if (string.IsNullOrEmpty(directory.PageInfo.EndCursor) || after == directory.PageInfo.EndCursor) break;
            after = directory.PageInfo.EndCursor;
        }
        apps.TryAdd(appId, app);
        var result = new List<CostProject>();
        var remaining = 16;
        foreach (var item in apps.Values.OrderByDescending(p => p.Id == appId))
        {
            var rows = new List<CostBuild>();
            var page = item.Builds;
            var complete = false;
            while (true)
            {
                if (page != null)
                {
                    if (page.Any(b => b is not { CreatedAt: var created, Status.Length: > 0, Platform.Length: > 0 }
                        || created == default)) throw new InvalidDataException();
                    if (page.Length > 0 && page.All(b => rows.Any(r => r.Id == b.Id))) break;
                    rows.AddRange(page);
                    if (page.Length < 50 || page.Any(b => b.CreatedAt < earliest))
                    {
                        complete = true;
                        break;
                    }
                }
                if (remaining-- <= 0) break;
                var next = (await QueryData<CostData>(auth, ProjectHistory, new { appId = item.Id, offset = rows.Count }, ct)).App?.ById;
                if (next?.Id != item.Id || next.OwnerAccount?.Id != owner.Id) throw new UnauthorizedAccessException();
                page = next.Builds;
                if (page == null) break;
            }
            result.Add(new(item.Id, item.Slug, rows.ToArray(), complete));
        }
        ct.ThrowIfCancellationRequested();
        return new(owner.Id, owner.Name, appId, now, cycle.Start, cycle.End, usage.ToArray(), overage, result.ToArray(), all, PaymentAccess(owner));
    }
}
