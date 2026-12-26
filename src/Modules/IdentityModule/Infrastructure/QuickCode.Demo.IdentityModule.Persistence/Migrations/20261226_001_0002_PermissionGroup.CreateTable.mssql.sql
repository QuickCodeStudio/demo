IF OBJECT_ID(N'dbo.PermissionGroups', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PermissionGroups] (
        [Name] nvarchar(450) NOT NULL,
        [Description] nvarchar(1000) NOT NULL,
        [Kind] nvarchar(50) NOT NULL DEFAULT 'Portal',
        [ApplicationName] nvarchar(250) NULL,
        CONSTRAINT [PK_PermissionGroups] PRIMARY KEY ([Name])
    );
END;