using System.Globalization;
using System.Text.Json;
using Dapper;
using JbsContracts.Api.Infrastructure;
using Microsoft.Data.SqlClient;
using static JbsContracts.Api.Features.LegalEndpoints;

namespace JbsContracts.Api.Features;

public sealed record SaveMonthToMonthSetting(bool On);

public sealed record RenewalAction(string? RowVersion, string? Decision = null, string? Note = null, DateOnly? Date = null);

/// <summary>
/// Renewal decisions, renewing as a new linked contract, ending (on the end date, or early), review done, archiving, and the
/// Renewals page (product-spec section 8; D-12, D-14, D-67 to D-72). Every rule is checked on the server and every change audited.
/// </summary>
public static class RenewalEndpoints
{
    public static readonly Dictionary<string, string> DecisionNames = new()
    {
        ["Renew"] = "Renew", ["LetItEnd"] = "Let it end", ["Renegotiate"] = "Renegotiate", ["MonthToMonth"] = "Month to month",
    };

    /// <summary>
    /// D-140: "Go month to month" is for a fixed-term contract (an end date, not evergreen, not renewing automatically): after its end
    /// date it carries on month to month under the same terms until the owner renews it or lets it end.
    /// </summary>
    public static bool CanGoMonthToMonth(ContractRow c) => !c.IsEvergreen && !c.AutoRenews && c.EndDate is not null;

    /// <summary>D-141: whether an admin has switched the Go month to month decision on (off to begin with).</summary>
    public static async Task<bool> MonthToMonthOnAsync(SqlConnection c, SqlTransaction? tx = null) =>
        await c.ExecuteScalarAsync<string?>("SELECT Value FROM contracts.AppSetting WHERE Name = N'MonthToMonth'", transaction: tx) == "On";

    private static string Day(DateTime d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    private static string Day(DateOnly d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    private static DateOnly? D(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    public static List<string> Actions(Person me, ContractRow c, bool monthToMonthOn = false)
    {
        var actions = new List<string>();
        if (c.Stage == "Effective" && me.IsContractOwner)
        {
            actions.Add("recordDecision");
            if (monthToMonthOn && CanGoMonthToMonth(c)) actions.Add("monthToMonth");
            if (c.PlannedEndDate is null) actions.Add("endEarly");
            actions.Add("reviewDone");
        }
        if (c.Stage == "Ended" && me.IsAdmin) actions.Add("archive");
        return actions;
    }

    public static object View(ContractRow r) => new
    {
        Decision = r.RenewalDecision, DecisionName = r.RenewalDecision is { } d ? DecisionNames[d] : null, DecidedByName = r.RenewalDecisionByName,
        DecidedUtc = ContractEndpoints.Utc(r.RenewalDecisionUtc), Note = r.RenewalDecisionNote, PlannedEndDate = D(r.PlannedEndDate),
    };

    public static async Task<IEnumerable<object>> RemindersAsync(SqlConnection c, int id) =>
        (await c.QueryAsync("SELECT Kind, DueDate, DaysBefore, SentUtc, Recipients FROM contracts.Reminder WHERE ContractId = @id ORDER BY SentUtc DESC, Id DESC", new { id }))
        .Select(r => (object)new
        {
            Kind = (string)r.Kind, DueDate = DateOnly.FromDateTime((DateTime)r.DueDate), DaysBefore = (int)r.DaysBefore,
            SentUtc = DateTime.SpecifyKind((DateTime)r.SentUtc, DateTimeKind.Utc), Recipients = (string)r.Recipients,
        });

    public static void MapRenewalEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/contracts/{id:int}");

        // Admin, Contract fields: offer Go month to month as a renewal decision, or not (D-141). Audited.
        app.MapPut("/api/settings/month-to-month", async (SaveMonthToMonthSetting body, CurrentUser current, Db db, AuditLog audit) =>
        {
            var (me, refusal) = await ListsEndpoints.RequireAdminAsync(current, db);
            if (refusal is not null) return refusal;
            await using var c = await db.OpenAsync();
            await using var tx = await Db.BeginWriteAsync(c);
            var before = await MonthToMonthOnAsync(c, tx);
            if (before == body.On) return Results.Ok(new { on = before });
            await c.ExecuteAsync("""
                MERGE contracts.AppSetting AS t USING (SELECT N'MonthToMonth' AS Name) AS s ON t.Name = s.Name
                WHEN MATCHED THEN UPDATE SET Value = @value, UpdatedUtc = SYSUTCDATETIME(), UpdatedById = @me
                WHEN NOT MATCHED THEN INSERT (Name, Value, UpdatedById) VALUES (N'MonthToMonth', @value, @me);
                """, new { value = body.On ? "On" : "Off", me = me!.Id }, tx);
            await audit.WriteAsync(c, tx, me.AsActor(), "settings.month-to-month", "AppSetting", null,
                body.On
                    ? $"{me.Name} switched on Go month to month as a renewal decision for fixed-term contracts."
                    : $"{me.Name} switched off Go month to month as a renewal decision (decisions already recorded stay).",
                new { before, after = body.On });
            await tx.CommitAsync();
            return Results.Ok(new { on = body.On });
        });

        // Owner: Renew, Let it end or Renegotiate. Stops the notice, escalation and end-date reminders. Renew also starts the renewal draft.
        group.MapPost("/renewal-decision", (int id, RenewalAction body, CurrentUser current, Db db, AuditLog audit, TimeProvider clock) =>
            ActAsync(id, body.RowVersion, current, db, async x =>
            {
                var c = x.Contract;
                if (EffectiveOwner(x) is { } refusal) return refusal;
                if (body.Decision is not { } decision || !DecisionNames.ContainsKey(decision))
                    return ApiResults.Invalid("Choose a decision.", new() { ["decision"] = "Choose Renew, Let it end or Renegotiate." });
                if (decision == "MonthToMonth" && c.RenewalDecision != "MonthToMonth" && !await MonthToMonthOnAsync(x.C, x.Tx))
                    return ApiResults.Invalid("Going month to month isn't switched on.", new() { ["decision"] = "Going month to month isn't switched on. An admin can switch it on under Contract fields." });
                if (decision == "MonthToMonth" && !CanGoMonthToMonth(c))
                    return ApiResults.Invalid("Only a contract with a fixed end date can go month to month.", new() { ["decision"] = "Only a contract with a fixed end date (not evergreen, not renewing automatically) can go month to month." });
                var note = Clean(body.Note);
                if (note is { Length: > 1000 }) return TooLong("note", 1000);
                var today = DateOnly.FromDateTime(HomeEndpoints.Today(clock));
                DateOnly? plannedEnd = null;
                if (decision == "LetItEnd" && (c.IsEvergreen || c.EndDate is null || c.ContinuesUntilReplaced || DateOnly.FromDateTime(c.EndDate.Value) < today))
                {
                    // Evergreen, no end date, continuing until replaced (its end date has or will come and go), or already past its end
                    // date (month to month, D-140, or still current after it): the owner says when it will end once notice is given (D-68, D-121).
                    if (body.Date is not { } end) return ApiResults.Invalid("Enter the date it will end.", new() { ["date"] = "Enter the date it will end, once notice is given." });
                    if (end < today) return ApiResults.Invalid("That date has passed.", new() { ["date"] = "Choose today or a later date. To end it now, use End early." });
                    plannedEnd = end;
                }
                var p = new DynamicParameters(new { decision, note, me = x.Me.Id, id });
                p.Add("plannedEnd", plannedEnd?.ToDateTime(TimeOnly.MinValue), System.Data.DbType.Date);
                await x.C.ExecuteAsync("""
                    UPDATE contracts.Contract SET RenewalDecision = @decision, RenewalDecisionNote = @note, RenewalDecisionUtc = SYSUTCDATETIME(), RenewalDecisionById = @me,
                        PlannedEndDate = @plannedEnd, EndedReason = NULL, EndedById = NULL, UpdatedUtc = SYSUTCDATETIME(), UpdatedById = @me
                    WHERE Id = @id
                    """, p, x.Tx);
                var what = decision switch
                {
                    "Renew" => "renew it",
                    "Renegotiate" => "renegotiate it",
                    "MonthToMonth" => $"let it go month to month after its end date ({Day(c.EndDate!.Value)})",
                    _ => plannedEnd is { } e ? $"let it end on {Day(e)}" : c.EndDate is { } ed ? $"let it end on its end date ({Day(ed)})" : "let it end",
                };
                var changed = c.RenewalDecision is { } before && before != decision ? $" (was {DecisionNames[before]})" : "";
                await x.Audit("contract.renewal-decision", $"{x.Me.Name} decided to {what} for {c.Reference}{changed}" + Quote(note) + Stop(note), new { decision, note, plannedEnd });

                // Renew: a new draft, linked to this one (unless a renewal is already under way).
                if (decision == "Renew")
                {
                    var existing = await x.C.ExecuteScalarAsync<int?>("SELECT TOP (1) Id FROM contracts.Contract WHERE RenewsContractId = @id AND Stage <> N'Withdrawn'", new { id }, x.Tx);
                    x.Result = new { renewalId = existing ?? await StartRenewalAsync(x, today) };
                }
                return null;
            }, audit));

        // Owner: end an Effective contract with a reason, today/earlier (it ends now) or on a later date (it ends then; reminders stop).
        group.MapPost("/end", (int id, RenewalAction body, CurrentUser current, Db db, AuditLog audit, TimeProvider clock) =>
            ActAsync(id, body.RowVersion, current, db, async x =>
            {
                var c = x.Contract;
                if (EffectiveOwner(x) is { } refusal) return refusal;
                var reason = Clean(body.Note);
                var problems = new Dictionary<string, string>();
                if (reason is null) problems["note"] = "Say why it's ending, for example \"Supplier went into administration\".";
                else if (reason.Length > 1000) problems["note"] = "Keep it under 1,000 characters.";
                var today = DateOnly.FromDateTime(HomeEndpoints.Today(clock));
                // Carrying on past its end date (continuing until replaced, D-121, or imported still current): it really ends later.
                var pastEnd = c.ContinuesUntilReplaced || c.RenewalDecision == "MonthToMonth" || (c.EndDate is { } was && DateOnly.FromDateTime(was) < today);
                if (body.Date is not { } date) problems["date"] = "Enter the date it ends.";
                else if (c.EffectiveDate is { } eff && date < DateOnly.FromDateTime(eff)) problems["date"] = $"It can't end before it took effect ({Day(eff)}).";
                else if (c.EndDate is { } end && !c.IsEvergreen && !pastEnd && date > DateOnly.FromDateTime(end)) problems["date"] = $"That's after its end date ({Day(end)}). Choose an earlier date.";
                if (problems.Count > 0) return ApiResults.Invalid(problems.Values.First(), problems);
                var p = new DynamicParameters(new { reason, me = x.Me.Id, id });
                p.Add("date", body.Date!.Value.ToDateTime(TimeOnly.MinValue), System.Data.DbType.Date);
                if (body.Date <= today)
                {
                    await x.C.ExecuteAsync("""
                        UPDATE contracts.Contract SET Stage = N'Ended', StageSinceUtc = SYSUTCDATETIME(), EndedOn = @date, EndedReason = @reason, EndedById = @me,
                            PlannedEndDate = NULL, UpdatedUtc = SYSUTCDATETIME(), UpdatedById = @me
                        WHERE Id = @id
                        """, p, x.Tx);
                    await x.Audit("contract.ended", $"{x.Me.Name} ended {c.Reference} early, on {Day(body.Date.Value)}" + Quote(reason) + Stop(reason), new { reason, date = body.Date });
                }
                else
                {
                    await x.C.ExecuteAsync("""
                        UPDATE contracts.Contract SET PlannedEndDate = @date, EndedReason = @reason, EndedById = @me, RenewalDecision = N'LetItEnd',
                            RenewalDecisionNote = @reason, RenewalDecisionUtc = SYSUTCDATETIME(), RenewalDecisionById = @me, UpdatedUtc = SYSUTCDATETIME(), UpdatedById = @me
                        WHERE Id = @id
                        """, p, x.Tx);
                    await x.Audit("contract.end-planned", $"{x.Me.Name} set {c.Reference} to end early, on {Day(body.Date.Value)}" + Quote(reason) + Stop(reason), new { reason, date = body.Date });
                }
                return null;
            }, audit));

        // Owner: the review is done; optionally the next review date. Allowed on a locked contract (D-69).
        group.MapPost("/review-done", (int id, RenewalAction body, CurrentUser current, Db db, AuditLog audit, TimeProvider clock) =>
            ActAsync(id, body.RowVersion, current, db, async x =>
            {
                var c = x.Contract;
                if (EffectiveOwner(x) is { } refusal) return refusal;
                var today = DateOnly.FromDateTime(HomeEndpoints.Today(clock));
                if (body.Date is { } next && next <= today) return ApiResults.Invalid("Choose a later date.", new() { ["date"] = "The next review date must be after today." });
                var p = new DynamicParameters(new { me = x.Me.Id, id });
                p.Add("today", today.ToDateTime(TimeOnly.MinValue), System.Data.DbType.Date);
                p.Add("next", body.Date?.ToDateTime(TimeOnly.MinValue), System.Data.DbType.Date);
                await x.C.ExecuteAsync("""
                    UPDATE contracts.Contract SET LastReviewedOn = @today, LastReviewedById = @me,
                        -- A review set as a period before the end date keeps it (the next one comes with the next end date), unless a date is given.
                        ReviewDate = CASE WHEN @next IS NULL AND ReviewMonthsBeforeEnd IS NOT NULL THEN ReviewDate ELSE @next END,
                        ReviewMonthsBeforeEnd = CASE WHEN @next IS NULL THEN ReviewMonthsBeforeEnd END,
                        UpdatedUtc = SYSUTCDATETIME(), UpdatedById = @me
                    WHERE Id = @id
                    """, p, x.Tx);
                await x.Audit("contract.review-done", $"{x.Me.Name} marked the review of {c.Reference} done" + (body.Date is { } n ? $"; next review {Day(n)}."
                    : c.ReviewMonthsBeforeEnd is { } rm ? $"; the next review is {ContractEndpoints.Months(rm)} before its next end date." : "; no next review date."),
                    new { reviewDate = new { before = D(c.ReviewDate), after = body.Date } });
                return null;
            }, audit));

        // Admin: archive an Ended contract (read only from then on; nothing is deleted, D-14).
        group.MapPost("/archive", (int id, RenewalAction body, CurrentUser current, Db db, AuditLog audit) =>
            ActAsync(id, body.RowVersion, current, db, async x =>
            {
                if (!x.Me.IsAdmin) return ApiResults.NotAllowed("Only admins can archive contracts.");
                if (x.Contract.Stage != "Ended") return ApiResults.NotAllowed("Only Ended contracts can be archived.");
                await x.C.ExecuteAsync("UPDATE contracts.Contract SET Stage = N'Archived', StageSinceUtc = SYSUTCDATETIME(), UpdatedUtc = SYSUTCDATETIME(), UpdatedById = @me WHERE Id = @id",
                    new { me = x.Me.Id, id }, x.Tx);
                await x.Audit("contract.archived", $"{x.Me.Name} archived {x.Contract.Reference}.", null);
                return null;
            }, audit));

        // The Renewals page: Effective contracts whose notice deadline (or end date) is within the window, or has passed while they still run.
        app.MapGet("/api/renewals", async (int? days, bool? mine, CurrentUser current, Db db, TimeProvider clock) =>
        {
            var (me, refusal) = await ApiResults.RequirePersonAsync(current, db);
            if (refusal is not null) return refusal;
            var window = days is 30 or 60 or 90 or 180 ? days.Value : 90;
            var today = DateOnly.FromDateTime(HomeEndpoints.Today(clock));
            await using var c = await db.OpenAsync();
            var rows = await c.QueryAsync<RenewalRow>($"""
                SELECT k.Id, k.Reference, k.Title, s.Name AS SupplierName, o.Name AS OwnerName, k.OwnerId, k.BackupOwnerId, k.EndDate, k.IsEvergreen, k.ReviewDate,
                       k.NoticePeriodDays, k.RenewalDecision, k.PlannedEndDate, k.Value, k.CurrencyCode, k.IsConfidential, k.ContinuesUntilReplaced, k.AutoRenews, k.RenewalTermMonths
                FROM contracts.Contract k LEFT JOIN contracts.Supplier s ON s.Id = k.SupplierId JOIN contracts.Person o ON o.Id = k.OwnerId
                WHERE k.Stage = N'Effective' AND {ContractAccess.VisibleSql("k")} {(mine == true ? "AND (k.OwnerId = @meId OR k.BackupOwnerId = @meId)" : "")}
                """, ContractAccess.Params(me!));
            var items = rows.Select(r => (Row: r, Key: KeyDate(r, today))).Where(x => x.Key.Date is { } d && d <= today.AddDays(window)
                && (d >= today || x.Row.RenewalDecision is null || x.Row.PlannedEndDate is not null))
                .OrderBy(x => x.Key.Date)
                .Select(x => new
                {
                    x.Row.Id, x.Row.Reference, x.Row.Title, x.Row.SupplierName, x.Row.OwnerName, x.Row.IsConfidential, x.Row.Value, x.Row.CurrencyCode,
                    KeyKind = x.Key.Kind, KeyDate = x.Key.Date, Days = x.Key.Date!.Value.DayNumber - today.DayNumber,
                    EndDate = D(x.Row.EndDate), x.Row.IsEvergreen, Decision = x.Row.RenewalDecision,
                    DecisionName = x.Row.RenewalDecision is { } dn ? DecisionNames[dn] : null, PlannedEndDate = D(x.Row.PlannedEndDate),
                    Mine = x.Row.OwnerId == me!.Id || x.Row.BackupOwnerId == me.Id,
                });
            return Results.Ok(new { days = window, today, items });
        });
    }

    public sealed class RenewalRow
    {
        public int Id { get; set; }
        public string Reference { get; set; } = "";
        public string Title { get; set; } = "";
        public string? SupplierName { get; set; }
        public string OwnerName { get; set; } = "";
        public int OwnerId { get; set; }
        public int? BackupOwnerId { get; set; }
        public DateTime? EndDate { get; set; }
        public bool IsEvergreen { get; set; }
        public DateTime? ReviewDate { get; set; }
        public int? NoticePeriodDays { get; set; }
        public string? RenewalDecision { get; set; }
        public DateTime? PlannedEndDate { get; set; }
        public decimal? Value { get; set; }
        public string CurrencyCode { get; set; } = "AUD";
        public bool IsConfidential { get; set; }
        public bool ContinuesUntilReplaced { get; set; }
        public bool AutoRenews { get; set; }
        public int? RenewalTermMonths { get; set; }
    }

    /// <summary>
    /// D-136: a contract that renews automatically for a term no longer than its notice period (for example monthly, with 90 days'
    /// notice) rolls on: notice can never be given before the next end date, so it has no notice deadline, is never overdue and
    /// gets no notice or end-date reminders. It reads "Renews monthly" (or "every N months"). D-140: renewing a month at a time
    /// always rolls on, whatever the notice period (Medius's "Auto Extension - Monthly").
    /// </summary>
    public static bool RollsOn(bool autoRenews, int? termMonths, int? noticeDays) =>
        autoRenews && termMonths is { } t && (t == 1 || noticeDays is { } n && n >= t * 28);

    /// <summary>The SQL form of RollsOn, for contract alias k. Renewing a month at a time always rolls on, whatever the notice (D-140).</summary>
    public const string RollsOnSql = "(k.AutoRenews = 1 AND k.RenewalTermMonths IS NOT NULL AND (k.RenewalTermMonths = 1 OR k.NoticePeriodDays >= k.RenewalTermMonths * 28))";

    /// <summary>
    /// Past its end date with no decision (D-149): still Effective, nobody recorded a renewal decision, not evergreen, not continuing
    /// until replaced (D-121) and not rolling on (D-136). It hasn't ended by itself; the owner still has to decide. For contract alias
    /// k and a @today parameter. The Contracts list's "Past end date" view, Home's Urgent and the Team page use this one rule.
    /// </summary>
    public const string PastEndSql = "(k.Stage = N'Effective' AND k.RenewalDecision IS NULL AND k.IsEvergreen = 0 AND k.EndDate < @today AND k.ContinuesUntilReplaced = 0 AND NOT "
        + RollsOnSql + ")";

    /// <summary>
    /// The date that matters for renewing: a planned end date, else the end date once it has passed ("Ended", D-149), else the notice
    /// deadline, else the end date. A contract that continues until replaced and is past its end date gives "Continuing" and its end
    /// date (D-121): it isn't overdue.
    /// </summary>
    internal static (string Kind, DateOnly? Date) KeyDate(RenewalRow r, DateOnly today)
    {
        if (r.PlannedEndDate is { } planned) return ("Ends", DateOnly.FromDateTime(planned));
        if (r.ContinuesUntilReplaced && !r.IsEvergreen && r.EndDate is { } ended && DateOnly.FromDateTime(ended) < today) return ("Continuing", DateOnly.FromDateTime(ended));
        if (RollsOn(r.AutoRenews, r.RenewalTermMonths, r.NoticePeriodDays)) return ("Rolls", null); // nothing to act on (D-136)
        // Past its end date: say so, rather than a notice deadline long gone (D-149).
        if (!r.IsEvergreen && r.EndDate is { } end && DateOnly.FromDateTime(end) < today) return ("Ended", DateOnly.FromDateTime(end));
        var anchor = r.IsEvergreen ? r.ReviewDate : r.EndDate;
        if (r.NoticePeriodDays is { } n && anchor is { } a) return ("Notice", DateOnly.FromDateTime(a.AddDays(-n)));
        return r.IsEvergreen || r.EndDate is null ? ("End", null) : ("End", DateOnly.FromDateTime(r.EndDate.Value));
    }

    private static IResult? EffectiveOwner(Ctx x) =>
        !x.Me.IsContractOwner ? ApiResults.NotAllowed("Only contract owners can do that.")
        : x.Contract.Stage != "Effective" ? ApiResults.NotAllowed($"It isn't Effective (it's {ContractEndpoints.StageNames[x.Contract.Stage]}).")
        : null;

    /// <summary>
    /// Copies the contract into a new Draft that renews it (D-12): same supplier, owner and details; it starts the day after the old one
    /// ends. When that day has already gone (continuing until replaced, D-121), the start is left for the owner to fill in.
    /// </summary>
    private static async Task<int> StartRenewalAsync(Ctx x, DateOnly today)
    {
        var c = x.Contract;
        var reference = await ContractNumbers.NextAsync(x.C, x.Tx);
        var title = c.Title.Length > 190 ? c.Title[..190] : c.Title;
        var p = new DynamicParameters(new { reference, title = $"{title} (renewal)", id = c.Id, me = x.Me.Id });
        p.Add("start", c.EndDate is { } end && !c.IsEvergreen && DateOnly.FromDateTime(end) >= today ? end.AddDays(1) : (DateTime?)null, System.Data.DbType.Date);
        var newId = await x.C.ExecuteScalarAsync<int>("""
            INSERT INTO contracts.Contract (Reference, Title, Description, SupplierId, CategoryId, AgreementTypeId, OwnerId, BackupOwnerId,
                IsConfidential, Value, CurrencyCode, SapOutlineAgreement, StartDate, IsEvergreen, AutoRenews, RenewalTermMonths, ContinuesUntilReplaced, NoticePeriodDays, ReviewMonthsBeforeEnd, NeedsLegalReview, RenewsContractId,
                CreatedById, UpdatedById, IsDemo)
            OUTPUT INSERTED.Id
            SELECT @reference, @title, Description, SupplierId, CategoryId, AgreementTypeId, OwnerId, BackupOwnerId,
                IsConfidential, Value, CurrencyCode, SapOutlineAgreement, @start, IsEvergreen, AutoRenews, RenewalTermMonths, ContinuesUntilReplaced, NoticePeriodDays, ReviewMonthsBeforeEnd, 1, Id,
                @me, @me, IsDemo
            FROM contracts.Contract WHERE Id = @id
            """, p, x.Tx);
        // Business units, sites, entities and functions (D-114), other categories (D-115) and added fields come across too.
        await x.C.ExecuteAsync("INSERT INTO contracts.ContractListValue (ContractId, ListItemId) SELECT @newId, ListItemId FROM contracts.ContractListValue WHERE ContractId = @id",
            new { newId, id = c.Id }, x.Tx);
        await x.C.ExecuteAsync("INSERT INTO contracts.ContractCategory (ContractId, CategoryId) SELECT @newId, CategoryId FROM contracts.ContractCategory WHERE ContractId = @id",
            new { newId, id = c.Id }, x.Tx);
        await x.C.ExecuteAsync("""
            INSERT INTO contracts.ContractFieldValue (ContractId, FieldId, TextValue, NumberValue, DateValue, BoolValue, PersonId, SupplierId)
            SELECT @newId, FieldId, TextValue, NumberValue, DateValue, BoolValue, PersonId, SupplierId FROM contracts.ContractFieldValue WHERE ContractId = @id
            """, new { newId, id = c.Id }, x.Tx);
        await x.AuditFor(newId, "contract.created", $"{x.Me.Name} started {reference}, the renewal of {c.Reference} {c.Title}.", new { renews = c.Id });
        return newId;
    }
}
