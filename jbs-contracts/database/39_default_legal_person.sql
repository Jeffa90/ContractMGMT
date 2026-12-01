-- D-143: a default Legal person (Jeff, 1 Dec). When an owner sends a contract or Variation to Legal and nobody in Legal has it yet,
-- the Send to Legal box suggests this person; the owner can pick another Legal person or Anyone in Legal. Only the person chosen
-- is emailed (no copies), with the new LegalSentToYou wording. Empty to begin with: Anyone in Legal, as before.
-- Run once by Invoke-SqlMigrations.ps1. Never edit after it has been applied; add a new numbered script instead.

IF NOT EXISTS (SELECT 1 FROM contracts.AppSetting WHERE Name = N'DefaultLegalPerson')
    INSERT INTO contracts.AppSetting (Name, Value) VALUES (N'DefaultLegalPerson', N'');
GO
ALTER TABLE contracts.EmailTemplate DROP CONSTRAINT CK_EmailTemplate_Kind;
GO
ALTER TABLE contracts.EmailTemplate ADD CONSTRAINT CK_EmailTemplate_Kind CHECK (Kind IN (
    N'Notice', N'Escalation', N'End', N'Review',
    N'AccessGranted', N'LegalNew', N'LegalReturned', N'LegalAssigned', N'BackFromLegal', N'LegalCleared', N'LegalSentToYou',
    N'ApprovalWaiting', N'Approved', N'ApprovalSentBack', N'ApprovalUndone',
    N'HandedOver', N'VariationCleared', N'VariationWaiting', N'VariationApproved', N'VariationSentBack',
    N'SupplierExpiry', N'SupplierReview', N'ReviewAction', N'FeedbackNew'));
GO
DECLARE @p NVARCHAR(2) = CHAR(10) + CHAR(10);
INSERT INTO contracts.EmailTemplate (Kind, Subject, Body) VALUES
    (N'LegalSentToYou', N'{Reference} {Contract title} is with you in Legal',
     N'Hi {First name},' + @p +
     N'{Sent by} has sent {Reference} {Contract title} to you for the Legal review. It''s Legal''s turn.' + @p +
     N'{Sent by} wrote: "{Note}"');
GO
