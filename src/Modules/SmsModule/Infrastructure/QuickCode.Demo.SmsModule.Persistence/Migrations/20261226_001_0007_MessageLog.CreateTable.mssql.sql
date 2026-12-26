IF OBJECT_ID(N'dbo.MESSAGE_LOGS', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MESSAGE_LOGS] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [MESSAGE_ID] int NOT NULL,
        [CAMPAIGN_ID] int NULL,
        [SENDER_ID] int NULL,
        [ATTEMPT_DATE] datetime2(7) NOT NULL,
        [MASKED_RECIPIENT] nvarchar(250) NOT NULL,
        [TEMPLATE_NAME] nvarchar(250) NOT NULL,
        [STATUS] nvarchar(50) NOT NULL,
        [ATTEMPT_COUNT] int NOT NULL DEFAULT 0,
        [PROVIDER_MESSAGE_ID] nvarchar(250) NULL,
        [ERROR_CODE] nvarchar(250) NULL,
        [SENT_DATE] datetime2(7) NULL,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_MESSAGE_LOGS] PRIMARY KEY ([ID])
    );
END;