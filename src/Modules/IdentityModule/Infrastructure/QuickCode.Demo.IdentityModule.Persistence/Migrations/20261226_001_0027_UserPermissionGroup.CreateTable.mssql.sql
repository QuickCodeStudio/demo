IF OBJECT_ID(N'dbo.UserPermissionGroups', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[UserPermissionGroups] (
        [UserId] nvarchar(450) NOT NULL,
        [PermissionGroupName] nvarchar(450) NOT NULL,
        CONSTRAINT [PK_UserPermissionGroups] PRIMARY KEY ([UserId], [PermissionGroupName])
    );
END;