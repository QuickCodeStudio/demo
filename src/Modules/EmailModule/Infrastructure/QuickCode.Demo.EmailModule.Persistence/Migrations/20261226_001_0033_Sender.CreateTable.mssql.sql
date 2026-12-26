IF OBJECT_ID(N'dbo.SENDERS', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[SENDERS] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [NAME] nvarchar(250) NOT NULL,
        [EMAIL_ADDRESS] nvarchar(250) NOT NULL,
        [PROVIDER_TYPE] nvarchar(50) NOT NULL,
        [CREDENTIAL_PROFILE] nvarchar(250) NOT NULL,
        [IS_ACTIVE] bit NOT NULL DEFAULT 1,
        [PRIORITY] int NOT NULL DEFAULT 1,
        [DAILY_LIMIT] int NOT NULL DEFAULT 1000,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_SENDERS] PRIMARY KEY ([ID])
    );
END;