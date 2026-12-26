-- Step 2 of 2. Run once in the same database, after the regenerated module has started and created its tables.
-- Copies the blacklist, templates (not OTP) and campaigns. Senders, passwords, codes and message history are not copied.
-- Old templates have no subject. The template name is used, so edit it in the portal.
START TRANSACTION;

INSERT INTO `BLACK_LISTS` (`RECIPIENT`, `REASON`, `REASON_TYPE`)
SELECT o.`RECIPIENT`, o.`REASON`, o.`REASON_TYPE` FROM legacy_messaging_email.`BLACK_LISTS` o
WHERE o.`IsDeleted` = 0 AND NOT EXISTS (SELECT 1 FROM `BLACK_LISTS` n WHERE n.`RECIPIENT` = o.`RECIPIENT`);

INSERT INTO `MESSAGE_TEMPLATES` (`NAME`, `SUBJECT`, `CONTENT`, `TYPE`)
SELECT o.`NAME`, o.`NAME`, o.`CONTENT`, o.`TYPE` FROM legacy_messaging_email.`MESSAGE_TEMPLATES` o
WHERE o.`TYPE` IN ('Info', 'Campaign') AND NOT EXISTS (SELECT 1 FROM `MESSAGE_TEMPLATES` n WHERE n.`NAME` = o.`NAME`);

INSERT INTO `CAMPAIGNS` (`NAME`, `DESCRIPTION`, `START_DATE`, `END_DATE`, `IS_ACTIVE`, `PRIORITY`, `TEMPLATE_NAME`)
SELECT o.`NAME`, o.`DESCRIPTION`, o.`START_DATE`, o.`END_DATE`, o.`IS_ACTIVE`, o.`PRIORITY`, o.`TEMPLATE_NAME` FROM legacy_messaging_email.`CAMPAIGNS` o
WHERE o.`IsDeleted` = 0 AND EXISTS (SELECT 1 FROM `MESSAGE_TEMPLATES` t WHERE t.`NAME` = o.`TEMPLATE_NAME`)
  AND NOT EXISTS (SELECT 1 FROM `CAMPAIGNS` n WHERE n.`NAME` = o.`NAME`);

COMMIT;
