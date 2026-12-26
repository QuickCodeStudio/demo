IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.BLACK_LISTS', N'U') AND name = N'IX_BLACK_LISTS_IsDeleted')
BEGIN
    CREATE INDEX [IX_BLACK_LISTS_IsDeleted] ON [dbo].[BLACK_LISTS] ([IsDeleted]);
END