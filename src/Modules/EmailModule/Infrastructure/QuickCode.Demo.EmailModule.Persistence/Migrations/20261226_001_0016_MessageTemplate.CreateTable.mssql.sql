IF OBJECT_ID(N'dbo.MESSAGE_TEMPLATES', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MESSAGE_TEMPLATES] (
        [NAME] nvarchar(250) NOT NULL,
        [SUBJECT] nvarchar(250) NOT NULL,
        [CONTENT] nvarchar(max) NOT NULL,
        [TYPE] nvarchar(50) NOT NULL,
        [DEFAULT_LANGUAGE] nvarchar(250) NOT NULL DEFAULT 'en',
        [PARAMETERS] nvarchar(250) NULL,
        CONSTRAINT [PK_MESSAGE_TEMPLATES] PRIMARY KEY ([NAME])
    );
END;