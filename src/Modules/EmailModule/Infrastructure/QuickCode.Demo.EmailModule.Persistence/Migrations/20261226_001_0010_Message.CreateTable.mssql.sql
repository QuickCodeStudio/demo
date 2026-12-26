IF OBJECT_ID(N'dbo.MESSAGES', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MESSAGES] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [REQUEST_KEY] nvarchar(250) NOT NULL UNIQUE,
        [CAMPAIGN_ID] int NULL,
        [RECIPIENT] nvarchar(250) NOT NULL,
        [SUBJECT] nvarchar(250) NOT NULL,
        [BODY] nvarchar(max) NOT NULL,
        [TEMPLATE_NAME] nvarchar(250) NOT NULL,
        [LANGUAGE] nvarchar(250) NOT NULL DEFAULT 'en',
        [STATUS] nvarchar(50) NOT NULL,
        [ATTEMPT_COUNT] int NOT NULL DEFAULT 0,
        [CREATED_DATE] datetime2(7) NOT NULL,
        [LAST_ATTEMPT_DATE] datetime2(7) NULL,
        [SENT_DATE] datetime2(7) NULL,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_MESSAGES] PRIMARY KEY ([ID])
    );
END;