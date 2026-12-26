-- Step 1 of 2. Run in the SMS or email module database while the module is stopped. Take a backup first.
-- Moves the old tables aside. Nothing is deleted. To go back, move them to their old place again.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
EXEC('CREATE SCHEMA legacy_messaging');
ALTER SCHEMA legacy_messaging TRANSFER dbo.[AUDIT_LOGS];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[BLACK_LISTS];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[CAMPAIGNS];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[MESSAGES];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[MESSAGE_LOGS];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[MESSAGE_QUEUES];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[MESSAGE_TEMPLATES];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[OTP_MESSAGES];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[OTP_MESSAGE_LOGS];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[OTP_MESSAGE_QUEUES];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[SENDERS];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[__QuickCodeSeedHistory];
ALTER SCHEMA legacy_messaging TRANSFER dbo.[__QuickCodeSqlMigrations];
COMMIT;
