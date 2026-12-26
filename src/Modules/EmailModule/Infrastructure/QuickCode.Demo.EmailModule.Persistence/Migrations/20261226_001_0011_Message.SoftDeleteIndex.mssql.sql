IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.MESSAGES', N'U') AND name = N'IX_MESSAGES_IsDeleted')
BEGIN
    CREATE INDEX [IX_MESSAGES_IsDeleted] ON [dbo].[MESSAGES] ([IsDeleted]);
END