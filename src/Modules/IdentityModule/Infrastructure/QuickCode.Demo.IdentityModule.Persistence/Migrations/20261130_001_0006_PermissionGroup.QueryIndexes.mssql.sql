IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.PermissionGroups', N'U') AND name = N'IX_PermissionGroups_Kind')
BEGIN
    CREATE INDEX [IX_PermissionGroups_Kind] ON [dbo].[PermissionGroups] ([Kind]);
END