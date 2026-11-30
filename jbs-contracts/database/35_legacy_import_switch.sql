-- D-137: the import of old contracts (and their files) can be switched off once the move from Medius is done, and back on if
-- needed. On to begin with.
IF NOT EXISTS (SELECT 1 FROM contracts.AppSetting WHERE Name = N'LegacyImport')
    INSERT INTO contracts.AppSetting (Name, Value) VALUES (N'LegacyImport', N'On');
