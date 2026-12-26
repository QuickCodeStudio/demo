IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.CAMPAIGNS', N'U') AND name = N'IX_CAMPAIGNS_IsDeleted')
BEGIN
    CREATE INDEX [IX_CAMPAIGNS_IsDeleted] ON [dbo].[CAMPAIGNS] ([IsDeleted]);
END