using System.Globalization;
using Dapper;
using JbsContracts.Api.Infrastructure;

namespace JbsContracts.Api.Features;

/// <summary>
/// Reports, Overview (D-147): one page for the Group Head and executives. The portfolio, renewal risk with the value at stake, the
/// pipeline, the top suppliers, a table by owner, data quality and control. Only contracts the viewer may see are counted (Confidential
/// as everywhere else). Values are summed in AUD; contracts in other currencies are counted, and their total listed by currency.
/// Renewal risk uses the Renewals page's own key date, so the numbers match it.
/// </summary>
public static class OverviewEndpoints
{
    private sealed class Row
    {
        public int Id { get; set; }
        public string Reference { get; set; } = "";
        public string Title { get; set; } = "";
        public string Stage { get; set; } = "";
        public DateTime StageSinceUtc { get; set; }
        public int OwnerId { get; set; }
        public int? BackupOwnerId { get; set; }
        public string OwnerName { get; set; } = "";
        public bool OwnerActive { get; set; }
        public string? SupplierName { get; set; }
        public int? SupplierId { get; set; }
        public decimal? Value { get; set; }
        public string CurrencyCode { get; set; } = "AUD";
        public DateTime? EndDate { get; set; }
        public bool IsEvergreen { get; set; }
        public bool AutoRenews { get; set; }
        public int? RenewalTermMonths { get; set; }
        public bool ContinuesUntilReplaced { get; set; }
        public int? NoticePeriodDays { get; set; }
        public DateTime? ReviewDate { get; set; }
        public string? RenewalDecision { get; set; }
        public DateTime? PlannedEndDate { get; set; }
        public string? SapOutlineAgreement { get; set; }
        public string? Family { get; set; }
        public int Documents { get; set; }
        public bool IsConfidential { get; set; }
    }

    private static readonly string[] InProgress = ["Draft", "LegalReview", "Signing", "Approval"];

    public static void MapOverviewEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/reports/overview", async (CurrentUser current, Db db, TimeProvider clock) =>
        {
            var (me, refusal) = await ReportEndpoints.RequireAsync(current, db);
            if (refusal is not null) return refusal;
            var today = DateOnly.FromDateTime(HomeEndpoints.Today(clock));
            var nowUtc = clock.GetUtcNow().UtcDateTime;
            await using var c = await db.OpenAsync();
            var p = ContractAccess.Params(me!);
            var rows = (await c.QueryAsync<Row>($"""
                SELECT k.Id, k.Reference, k.Title, k.Stage, k.StageSinceUtc, k.OwnerId, k.BackupOwnerId, o.Name AS OwnerName, CAST(CASE WHEN o.IsActive = 1 AND o.IsContractOwner = 1 THEN 1 ELSE 0 END AS BIT) AS OwnerActive,
                       k.SupplierId, s.Name AS SupplierName, k.Value, k.CurrencyCode, k.EndDate, k.IsEvergreen, k.AutoRenews, k.RenewalTermMonths, k.ContinuesUntilReplaced,
                       k.NoticePeriodDays, k.ReviewDate, k.RenewalDecision, k.PlannedEndDate, k.SapOutlineAgreement, k.IsConfidential,
                       COALESCE(fam.Name, par.Name, cat.Name) AS Family,
                       (SELECT COUNT(*) FROM contracts.Document d WHERE d.ContractId = k.Id AND d.IsRemoved = 0) AS Documents
                FROM contracts.Contract k JOIN contracts.Person o ON o.Id = k.OwnerId LEFT JOIN contracts.Supplier s ON s.Id = k.SupplierId
                LEFT JOIN contracts.Category cat ON cat.Id = k.CategoryId LEFT JOIN contracts.Category par ON par.Id = cat.ParentId
                LEFT JOIN contracts.Category fam ON fam.Id = par.ParentId
                WHERE k.Stage IN (N'Draft', N'LegalReview', N'Signing', N'Approval', N'Effective') AND {ContractAccess.VisibleSql("k")}
                """, p)).ToList();
            var effective = rows.Where(r => r.Stage == "Effective").ToList();

            static decimal Aud(IEnumerable<Row> rs) => rs.Where(r => r.CurrencyCode == "AUD").Sum(r => r.Value ?? 0);
            static object Measure(IEnumerable<Row> rs) { var l = rs.ToList(); return new { count = l.Count, value = Aud(l), withValue = l.Count(r => r.Value is not null) }; }

            // Renewal risk, by the Renewals page's key date (D-136, D-121, D-140): rolling and continuing contracts aren't at risk.
            (string Kind, DateOnly? Date) Key(Row r) => RenewalEndpoints.KeyDate(new RenewalEndpoints.RenewalRow
            {
                EndDate = r.EndDate, IsEvergreen = r.IsEvergreen, ReviewDate = r.ReviewDate, NoticePeriodDays = r.NoticePeriodDays, RenewalDecision = r.RenewalDecision,
                PlannedEndDate = r.PlannedEndDate, ContinuesUntilReplaced = r.ContinuesUntilReplaced, AutoRenews = r.AutoRenews, RenewalTermMonths = r.RenewalTermMonths,
            }, today);
            var keyed = effective.Select(r => (Row: r, Key: Key(r))).Where(x => x.Key.Kind != "Continuing" && x.Key.Date is not null)
                .Select(x => (x.Row, Days: x.Key.Date!.Value.DayNumber - today.DayNumber)).ToList();
            // Overdue: the date has passed and nobody decided (as on Renewals). Coming up: decided or not, the date is ahead.
            var overdue = keyed.Where(x => x.Days < 0 && (x.Row.RenewalDecision is null || x.Row.PlannedEndDate is not null)).Select(x => x.Row).ToList();
            List<Row> Within(int from, int to) => keyed.Where(x => x.Days >= from && x.Days <= to).Select(x => x.Row).ToList();
            var undecided90 = keyed.Where(x => x.Days >= 0 && x.Days <= 90 && x.Row.RenewalDecision is null).Select(x => x.Row).ToList();

            string HowItRenews(Row r) =>
                r.IsEvergreen ? "Evergreen"
                : RenewalEndpoints.RollsOn(r.AutoRenews, r.RenewalTermMonths, r.NoticePeriodDays) ? "Renews monthly"
                : r.AutoRenews ? "Renews automatically"
                : r.ContinuesUntilReplaced || r.RenewalDecision == "MonthToMonth" ? "Continues until replaced"
                : "Fixed term";

            // Top suppliers by AUD value: what share of the total the top ten hold.
            var total = Aud(effective);
            var suppliers = effective.Where(r => r.SupplierId is not null).GroupBy(r => (r.SupplierId, r.SupplierName))
                .Select(g => new { id = g.Key.SupplierId, name = g.Key.SupplierName, count = g.Count(), value = Aud(g) })
                .OrderByDescending(s => s.value).ThenByDescending(s => s.count).ToList();
            var top = suppliers.Take(10).ToList();

            // Pipeline: how many in each stage now, and how long the oldest has waited there.
            var pipeline = InProgress.Select(stage =>
            {
                var inStage = rows.Where(r => r.Stage == stage).ToList();
                var waits = inStage.Select(r => (int)(nowUtc - r.StageSinceUtc).TotalDays).ToList();
                return new { stage, name = ContractEndpoints.StageNames[stage], count = inStage.Count, over14 = waits.Count(w => w > 14), oldestDays = waits.Count == 0 ? 0 : waits.Max() };
            }).ToList();

            // By month, the last 12: new contracts raised here, and contracts that became Effective (imports left out).
            var months = Enumerable.Range(0, 12).Select(i => new DateOnly(today.Year, today.Month, 1).AddMonths(i - 11)).ToList();
            var since = months[0].ToDateTime(TimeOnly.MinValue);
            var raised = (await c.QueryAsync<(int Y, int M, int N)>($"""
                SELECT YEAR(k.CreatedUtc), MONTH(k.CreatedUtc), COUNT(*) FROM contracts.Contract k
                WHERE k.LegacyReference IS NULL AND k.CreatedUtc >= @since AND {ContractAccess.VisibleSql("k")} GROUP BY YEAR(k.CreatedUtc), MONTH(k.CreatedUtc)
                """, ContractAccess.Params(me!, new { since }))).ToDictionary(x => (x.Y, x.M), x => x.N);
            var registered = (await c.QueryAsync<(int Y, int M, int N)>($"""
                SELECT YEAR(k.RegisteredUtc), MONTH(k.RegisteredUtc), COUNT(*) FROM contracts.Contract k
                WHERE k.LegacyReference IS NULL AND k.RegisteredUtc >= @since AND {ContractAccess.VisibleSql("k")} GROUP BY YEAR(k.RegisteredUtc), MONTH(k.RegisteredUtc)
                """, ContractAccess.Params(me!, new { since }))).ToDictionary(x => (x.Y, x.M), x => x.N);

            // Control, the last 30 days.
            var from30 = nowUtc.AddDays(-30);
            var control = new
            {
                unlocks = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.Unlock WHERE StartedUtc >= @from30", new { from30 }),
                variationsApproved = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.Variation WHERE Stage = N'Approved' AND StageSinceUtc >= @from30", new { from30 }),
                approvalsUndone = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM contracts.Approval WHERE Decision = N'Undone' AND AtUtc >= @from30", new { from30 }),
            };

            var otherCurrencies = effective.Where(r => r.CurrencyCode != "AUD" && r.Value is not null).GroupBy(r => r.CurrencyCode)
                .Select(g => new { currency = g.Key, count = g.Count(), value = g.Sum(r => r.Value ?? 0) }).OrderBy(x => x.currency).ToList();

            return Results.Ok(new
            {
                today,
                headline = new
                {
                    effective = Measure(effective),
                    comingUp90 = Measure(Within(0, 90)),
                    undecided90 = Measure(undecided90),
                    overdue = Measure(overdue),
                    inProgress = rows.Count(r => InProgress.Contains(r.Stage)),
                    waitingOver14 = pipeline.Sum(s => s.over14),
                },
                otherCurrencies,
                renewals = new[]
                {
                    new { band = "Overdue", rows = overdue },
                    new { band = "Next 30 days", rows = Within(0, 30) },
                    new { band = "31 to 90 days", rows = Within(31, 90) },
                    new { band = "91 to 180 days", rows = Within(91, 180) },
                }.Select(b => new { b.band, count = b.rows.Count, value = Aud(b.rows) }),
                howTheyRenew = effective.GroupBy(HowItRenews).Select(g => new { kind = g.Key, count = g.Count(), value = Aud(g) }).OrderByDescending(x => x.count),
                decisions = effective.Where(r => r.RenewalDecision is not null).GroupBy(r => r.RenewalDecision!)
                    .Select(g => new { decision = RenewalEndpoints.DecisionNames[g.Key], count = g.Count() }).OrderByDescending(x => x.count),
                families = effective.GroupBy(r => r.Family ?? "No category").Select(g => new { name = g.Key, count = g.Count(), value = Aud(g) })
                    .OrderByDescending(x => x.value).ThenByDescending(x => x.count),
                suppliers = new { top, total, topShare = total == 0 ? 0 : Math.Round(top.Sum(s => s.value) / total * 100, 1), supplierCount = suppliers.Count },
                pipeline,
                months = months.Select(m => new
                {
                    month = m.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    raised = raised.GetValueOrDefault((m.Year, m.Month)),
                    effective = registered.GetValueOrDefault((m.Year, m.Month)),
                }),
                owners = rows.GroupBy(r => (r.OwnerId, r.OwnerName, r.OwnerActive)).Select(g =>
                {
                    var ids = g.Select(r => r.Id).ToHashSet();
                    var eff = g.Where(r => r.Stage == "Effective").ToList();
                    return new
                    {
                        id = g.Key.OwnerId, name = g.Key.OwnerName, active = g.Key.OwnerActive,
                        effective = eff.Count, value = Aud(eff),
                        comingUp90 = Within(0, 90).Count(r => ids.Contains(r.Id)),
                        overdue = overdue.Count(r => ids.Contains(r.Id)),
                        inProgress = g.Count(r => InProgress.Contains(r.Stage)),
                    };
                }).OrderByDescending(o => o.overdue).ThenByDescending(o => o.effective).ThenBy(o => o.name),
                quality = new[]
                {
                    new { key = "no-documents", label = "Effective with no documents", count = effective.Count(r => r.Documents == 0) },
                    new { key = "no-value", label = "Effective with no value", count = effective.Count(r => r.Value is null) },
                    new { key = "no-end", label = "No end date (and not evergreen)", count = effective.Count(r => r.EndDate is null && !r.IsEvergreen) },
                    new { key = "far-end", label = "End date after 2100 (probably no end date)", count = effective.Count(r => r.EndDate is { Year: > 2100 }) },
                    new { key = "no-sap", label = "Effective with no SAP outline agreement number", count = effective.Count(r => string.IsNullOrWhiteSpace(r.SapOutlineAgreement)) },
                    new { key = "owner-inactive", label = "Owner no longer active", count = rows.Count(r => !r.OwnerActive) },
                },
                control,
            });
        });
    }
}
