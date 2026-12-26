IF OBJECT_ID(N'dbo.CAMPAIGNS', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CAMPAIGNS] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [NAME] nvarchar(250) NOT NULL,
        [DESCRIPTION] nvarchar(250) NULL,
        [START_DATE] datetime2(7) NOT NULL,
        [END_DATE] datetime2(7) NOT NULL,
        [IS_ACTIVE] bit NOT NULL DEFAULT 1,
        [PRIORITY] int NOT NULL DEFAULT 1,
        [TEMPLATE_NAME] nvarchar(250) NOT NULL,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_CAMPAIGNS] PRIMARY KEY ([ID])
    );
END;