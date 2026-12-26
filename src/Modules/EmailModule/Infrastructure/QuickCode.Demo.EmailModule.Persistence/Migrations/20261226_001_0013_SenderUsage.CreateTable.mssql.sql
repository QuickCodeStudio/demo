IF OBJECT_ID(N'dbo.SENDER_USAGES', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[SENDER_USAGES] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [USAGE_KEY] nvarchar(250) NOT NULL UNIQUE,
        [SENDER_ID] int NOT NULL,
        [USAGE_DATE] datetime2(7) NOT NULL,
        [SENT_COUNT] int NOT NULL DEFAULT 0,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_SENDER_USAGES] PRIMARY KEY ([ID])
    );
END;