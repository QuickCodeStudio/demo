IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_UserPermissionGroups_AspNetUsers_UserId' AND parent_object_id = OBJECT_ID(N'dbo.UserPermissionGroups'))
BEGIN
    ALTER TABLE [dbo].[UserPermissionGroups] ADD CONSTRAINT [FK_UserPermissionGroups_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[AspNetUsers] ([Id]);
END

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_UserPermissionGroups_PermissionGroups_PermissionGroupName' AND parent_object_id = OBJECT_ID(N'dbo.UserPermissionGroups'))
BEGIN
    ALTER TABLE [dbo].[UserPermissionGroups] ADD CONSTRAINT [FK_UserPermissionGroups_PermissionGroups_PermissionGroupName] FOREIGN KEY ([PermissionGroupName]) REFERENCES [dbo].[PermissionGroups] ([Name]);
END