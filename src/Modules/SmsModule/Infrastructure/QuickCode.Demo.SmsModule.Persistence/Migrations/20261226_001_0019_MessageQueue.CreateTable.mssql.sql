IF OBJECT_ID(N'dbo.MESSAGE_QUEUES', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MESSAGE_QUEUES] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [MESSAGE_ID] int NOT NULL,
        [CAMPAIGN_ID] int NULL,
        [SENDER_ID] int NULL,
        [RECIPIENT] nvarchar(250) NOT NULL,
        [PRIORITY] int NOT NULL DEFAULT 1,
        [STATUS] nvarchar(50) NOT NULL,
        [ATTEMPT_COUNT] int NOT NULL DEFAULT 0,
        [NEXT_ATTEMPT_DATE] datetime2(7) NULL,
        [LOCK_ID] nvarchar(250) NULL,
        [LOCKED_UNTIL_DATE] datetime2(7) NULL,
        [PROCESS_DATE] datetime2(7) NULL,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_MESSAGE_QUEUES] PRIMARY KEY ([ID])
    );
END;