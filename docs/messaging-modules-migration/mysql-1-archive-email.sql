-- Step 1 of 2. Run in the email module database while the module is stopped. Take a backup first.
-- Moves the old tables aside. Nothing is deleted. To go back, move them to their old place again.
-- MySQL has no schemas inside a database, so the tables move to a database named legacy_messaging_email.
CREATE DATABASE legacy_messaging_email;
RENAME TABLE
  `AUDIT_LOGS` TO legacy_messaging_email.`AUDIT_LOGS`,
  `BLACK_LISTS` TO legacy_messaging_email.`BLACK_LISTS`,
  `CAMPAIGNS` TO legacy_messaging_email.`CAMPAIGNS`,
  `MESSAGES` TO legacy_messaging_email.`MESSAGES`,
  `MESSAGE_LOGS` TO legacy_messaging_email.`MESSAGE_LOGS`,
  `MESSAGE_QUEUES` TO legacy_messaging_email.`MESSAGE_QUEUES`,
  `MESSAGE_TEMPLATES` TO legacy_messaging_email.`MESSAGE_TEMPLATES`,
  `OTP_MESSAGES` TO legacy_messaging_email.`OTP_MESSAGES`,
  `OTP_MESSAGE_LOGS` TO legacy_messaging_email.`OTP_MESSAGE_LOGS`,
  `OTP_MESSAGE_QUEUES` TO legacy_messaging_email.`OTP_MESSAGE_QUEUES`,
  `SENDERS` TO legacy_messaging_email.`SENDERS`,
  `__QuickCodeSeedHistory` TO legacy_messaging_email.`__QuickCodeSeedHistory`,
  `__QuickCodeSqlMigrations` TO legacy_messaging_email.`__QuickCodeSqlMigrations`;
