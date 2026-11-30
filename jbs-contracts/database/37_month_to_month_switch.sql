-- D-141: admins switch the "Go month to month" renewal decision (D-140) on or off under Admin, Contract fields. Off to begin with
-- (Jeff, 30 Nov: not sure about it yet). A decision already recorded stays as it is when it's switched off.
IF NOT EXISTS (SELECT 1 FROM contracts.AppSetting WHERE Name = N'MonthToMonth')
    INSERT INTO contracts.AppSetting (Name, Value) VALUES (N'MonthToMonth', N'Off');
