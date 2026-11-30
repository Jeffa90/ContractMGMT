-- D-142: admins can hold back the "You've been given access" email while they load people and old contracts (Jeff, 30 Nov).
-- On to begin with (as before). While it's off, people added get WelcomePending = 1, and an admin sends their welcome emails
-- later from the People page, all at once or one person at a time.
-- Run once by Invoke-SqlMigrations.ps1. Never edit after it has been applied; add a new numbered script instead.

ALTER TABLE contracts.Person ADD WelcomePending BIT NOT NULL CONSTRAINT DF_Person_WelcomePending DEFAULT 0;
GO
IF NOT EXISTS (SELECT 1 FROM contracts.AppSetting WHERE Name = N'WelcomeEmails')
    INSERT INTO contracts.AppSetting (Name, Value) VALUES (N'WelcomeEmails', N'On');
GO
