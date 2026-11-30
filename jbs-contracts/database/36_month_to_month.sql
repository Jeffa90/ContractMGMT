-- D-140: a fourth renewal decision, "Go month to month" (Jeff, 30 Nov). For a fixed-term contract: after its end date it carries on
-- month to month under the same terms until the owner renews it or lets it end. Recording it stops the notice and end-date
-- reminders like any decision; the morning job doesn't end it on its end date, and it's never shown as overdue.
-- Run once by Invoke-SqlMigrations.ps1. Never edit after it has been applied; add a new numbered script instead.

ALTER TABLE contracts.Contract DROP CONSTRAINT CK_Contract_RenewalDecision;
GO
ALTER TABLE contracts.Contract ADD CONSTRAINT CK_Contract_RenewalDecision
    CHECK (RenewalDecision IN (N'Renew', N'LetItEnd', N'Renegotiate', N'MonthToMonth'));
GO
