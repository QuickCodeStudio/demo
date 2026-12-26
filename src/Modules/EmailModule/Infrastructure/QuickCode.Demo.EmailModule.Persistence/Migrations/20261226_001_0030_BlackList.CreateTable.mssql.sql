IF OBJECT_ID(N'dbo.BLACK_LISTS', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[BLACK_LISTS] (
        [ID] int IDENTITY(1,1) NOT NULL,
        [RECIPIENT] nvarchar(250) NOT NULL,
        [REASON] nvarchar(250) NOT NULL,
        [REASON_TYPE] nvarchar(50) NOT NULL,
        [IsDeleted] bit NOT NULL DEFAULT 0,
        [DeletedOnUtc] datetime2(7) NULL,
        CONSTRAINT [PK_BLACK_LISTS] PRIMARY KEY ([ID])
    );
END;