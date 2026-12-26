-- Step 1 of 2. Run in the SMS or email module database while the module is stopped. Take a backup first.
-- Moves the old tables aside. Nothing is deleted. To go back, move them to their old place again.
BEGIN;
CREATE SCHEMA legacy_messaging;
ALTER TABLE public."AUDIT_LOGS" SET SCHEMA legacy_messaging;
ALTER TABLE public."BLACK_LISTS" SET SCHEMA legacy_messaging;
ALTER TABLE public."CAMPAIGNS" SET SCHEMA legacy_messaging;
ALTER TABLE public."MESSAGES" SET SCHEMA legacy_messaging;
ALTER TABLE public."MESSAGE_LOGS" SET SCHEMA legacy_messaging;
ALTER TABLE public."MESSAGE_QUEUES" SET SCHEMA legacy_messaging;
ALTER TABLE public."MESSAGE_TEMPLATES" SET SCHEMA legacy_messaging;
ALTER TABLE public."OTP_MESSAGES" SET SCHEMA legacy_messaging;
ALTER TABLE public."OTP_MESSAGE_LOGS" SET SCHEMA legacy_messaging;
ALTER TABLE public."OTP_MESSAGE_QUEUES" SET SCHEMA legacy_messaging;
ALTER TABLE public."SENDERS" SET SCHEMA legacy_messaging;
ALTER TABLE public."__QuickCodeSeedHistory" SET SCHEMA legacy_messaging;
ALTER TABLE public."__QuickCodeSqlMigrations" SET SCHEMA legacy_messaging;
COMMIT;
