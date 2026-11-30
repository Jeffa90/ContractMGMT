-- Production only (D-138): the Legal conversation and approval decisions are strictly append-only, with no exception. Script 26
-- let QA's "Clear QA data" delete them (only inside its own marked session, and the app only does that on QA); in Production that
-- exception is removed, so nothing can delete them, whatever the session. Run once by the deploy, for Production only
-- (iis-deploy.yml), after the numbered scripts. Never edit after it has been applied; add a new P-numbered script instead.

ALTER TRIGGER contracts.TR_LegalTurn_AppendOnly ON contracts.LegalTurn
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 51000, 'Legal conversation entries cannot be changed or deleted.', 1;
END;
GO
ALTER TRIGGER contracts.TR_LegalTurnDocument_AppendOnly ON contracts.LegalTurnDocument
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 51000, 'Legal conversation entries cannot be changed or deleted.', 1;
END;
GO
ALTER TRIGGER contracts.TR_Approval_AppendOnly ON contracts.Approval
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 51000, 'Approval decisions cannot be changed or deleted.', 1;
END;
GO
