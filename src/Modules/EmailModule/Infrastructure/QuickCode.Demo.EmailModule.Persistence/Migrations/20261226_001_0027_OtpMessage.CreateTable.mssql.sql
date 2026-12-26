IF OBJECT_ID(N'dbo.OTP_MESSAGES', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[OTP_MESSAGES] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [DELIVERY_KEY] nvarchar(250) NOT NULL UNIQUE,
        [TRANSACTION_REF] nvarchar(250) NOT NULL,
        [MASKED_RECIPIENT] nvarchar(250) NOT NULL,
        [TEMPLATE_NAME] nvarchar(250) NOT NULL,
        [LANGUAGE] nvarchar(250) NOT NULL DEFAULT 'en',
        [STATUS] nvarchar(50) NOT NULL,
        [CREATED_DATE] datetime2(7) NOT NULL,
        [EXPIRES_DATE] datetime2(7) NOT NULL,
        [ATTEMPT_COUNT] int NOT NULL DEFAULT 0,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_OTP_MESSAGES] PRIMARY KEY ([ID])
    );
END;