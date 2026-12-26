# SMS and email modules

`SmsModule` and `EmailModule` are optional and independent. Each one has its own API, database, provider settings and admin pages. They deliver messages. One-time codes are created and checked only by the Gateway.

## Before the first deploy

1. Generate the project so that its GitHub repository exists.
2. Open the provider settings in QuickCode Studio, select a provider and fill in the required fields. Studio writes them to GitHub Actions. Secret values cannot be read back.
3. Deploy the module. After any later change, run the module's workflow again. A running service keeps the old values until it is redeployed.
4. In the admin portal open **SMS > Delivery** or **Email > Delivery**. The status must be Ready. Send a test message to your own phone or address. It is a real message and the provider may charge for it.

A status of Ready means that the settings are complete. "Accepted" means that the provider took the message. Neither proves delivery, so check the recipient.

## Settings

Names start with `SMS_` or `EMAIL_`, then the account, then the field. The full list with formats is in `secrets.json` of each module. Only names in that file are ever read.

| Provider | Secret | Normal setting |
| --- | --- | --- |
| AWS End User Messaging SMS, Amazon SES (`AWS`) | `ACCESS_KEY_ID`, `SECRET_ACCESS_KEY`, optional `SESSION_TOKEN` | `REGION`, `FROM`, optional `AUTH_MODE`, `ROLE_ARN`, `CONFIGURATION_SET` |
| Twilio (`TWILIO`) | `AUTH_TOKEN` | `ACCOUNT_SID`, `FROM`, optional `MESSAGING_SERVICE_SID` |
| Netgsm (`NETGSM`) | `PASSWORD` | `USERNAME`, `FROM`, optional `OTP_ENTERPRISE`, `ENCODING`, `IYS_FILTER` |
| SMTP (`SMTP`) | `PASSWORD` | `HOST`, `PORT`, `USERNAME`, `FROM`, optional `SECURITY`, `AUTH_MODE` |
| SendGrid (`SENDGRID`) | `API_KEY` | `FROM`, optional `DATA_REGION` |
| Custom HTTP API (`CUSTOM`) | `TOKEN` | `URL`, `ALLOWED_HOSTS`, `FROM`, optional `AUTH_TYPE`, `USERNAME`, `HEADER_NAME`, `FIELD_MAP`, `ID_PATH` |

Example: `SMS_TWILIO_AUTH_TOKEN` is a secret and `SMS_TWILIO_ACCOUNT_SID` is a repository variable. `SMS_PROFILES` lists the active accounts, for example `TWILIO,NETGSM`. A second account of the same provider uses a number: `TWILIO_2` reads `SMS_TWILIO_2_AUTH_TOKEN`.

- `FROM` creates the first sender row. Priority, daily limit and activation are then edited in the admin portal under Senders.
- `FAILOVER_ENABLED` allows the next sender on the same channel after a definite failure. The default is `true`.
- `MAX_ATTEMPTS` is 1 to 10. The default is 3.
- `SMS_DEFAULT_COUNTRY_CODE` completes local numbers. Without it, numbers need the `+` form.
- For AWS, `AUTH_MODE=role` uses the role of the machine or a web identity. Cloud Run has no AWS role, so it needs keys unless you configure a web identity yourself. `ROLE_ARN` is assumed on top of either mode.
- New AWS and Twilio accounts can be limited to verified recipients. Sender names, domains and message headers must be approved at the provider.

A blank field in Studio keeps the stored value. To remove an optional value, delete it in the repository settings on GitHub and redeploy.

## SMTP

`SECURITY` is `starttls` (default, usually port 587), `ssl` (usually port 465) or `none`. `none` works only with localhost. `AUTH_MODE=none` skips the login. `QUICKCODE_EMAIL_API_KEY` belongs to Identity emails and is not used here.

## Custom HTTP API

The service sends one POST with JSON:

```http
POST /send HTTP/1.1
Host: messages.example.com
Authorization: Bearer <TOKEN>
Idempotency-Key: 5f0c...-sms
Content-Type: application/json

{
  "deliveryKey": "5f0c...-sms",
  "channel": "SMS",
  "type": "OTP",
  "from": "SHOP",
  "to": "+905551112233",
  "body": "..."
}
```

Email requests also have `subject`. `type` is `OTP`, `INFO` or `CAMPAIGN`.

| Setting | Effect |
| --- | --- |
| `ALLOWED_HOSTS` | Comma separated host names. The host of `URL` must be in the list. Redirects are not followed. |
| `AUTH_TYPE` | `bearer`, `basic` (`USERNAME` and `TOKEN`), `header` (`HEADER_NAME: TOKEN`) or `none` |
| `FIELD_MAP` | Renames request fields, for example `to=recipient;body=text` |
| `ID_PATH` | Path of the message id in the JSON answer, for example `data.id`. The default is `messageId`. |

| Answer | Result |
| --- | --- |
| 2xx | Accepted |
| 429 | Limit reached, the next sender or a later attempt is used |
| 503 | Temporary, can be repeated |
| Other 5xx or a timeout after sending | Unknown. It is not sent again, because it may have been delivered. |
| Other 4xx | Refused |

Treat `Idempotency-Key` as unique on your side.

## Messages from your own code

Call `POST /api/sms-module/delivery/messages` or `POST /api/email-module/delivery/messages` through the Gateway with a permitted user or API key:

```json
{ "requestKey": "order-1042-shipped", "recipient": "+905551112233", "templateName": "ORDER_SHIPPED", "language": "tr", "parameters": { "order": "1042" } }
```

- Create the template in the admin portal first. Placeholders look like `{{order}}` and must be listed in the template's Parameters field. Translations are rows of Message Template Translations.
- The same `requestKey` is sent once.
- A campaign message needs `campaignId`. OTP templates are refused here.
- An unsubscribed recipient gets no campaigns but still gets messages about their own transactions. Manual block, invalid address and bounced stop everything, including codes.

## Queue

The first attempt happens in the request. A temporary failure waits 1, 5, 15 and then 60 minutes. One-time codes are never put in the queue.

Cloud Run stops the CPU between requests, so something has to start the queue:

- **GitHub Actions (generated):** `.github/workflows/message-queue.yml` runs every 15 minutes and uses the minutes of your GitHub plan. GitHub can delay scheduled runs and pauses them in inactive public repositories.
- **Cloud Scheduler:** send a POST to `https://<module address>/api/sms-module/delivery/queue/trigger` with the header `X-Queue-Trigger-Key`. The value is `SMS_QUEUE_TRIGGER_KEY`. GitHub does not show it again, so set your own value there first. Disable the workflow afterwards.
- **A server that is always on:** set `SMS_QUEUE_WORKER=true`. The service checks the queue every 30 seconds.

Parallel runs do not send the same row twice.

## Local and self-hosted

Copy `src/.env.sms-module.example` to `src/.env.sms-module`, or the email file, and fill in one provider. Docker Compose and `dotnet run` read it. Git and Docker images ignore it. GitHub and Google are not needed. Environment variables with the same names win over the file.

To use another secret store, register your own `ISecretSource` in `SiteServiceRegistration.cs`. All settings are read through it.

## Upgrading a project with the old modules

The old modules stored provider passwords and one-time codes in the database. The new service does not start on the old tables. It stops without changing them. Nothing is migrated automatically.

The scripts are in `messaging-modules-migration`. They were written for unchanged QuickCode SMS and email modules. If you added tables or columns to the module, review them first.

1. Back up the module database and stop the module.
2. Generate the project again. If the module's `Migrations` folder contains a file with `SchemaDelta` in its name, delete the folder's contents and generate again, so that it holds the full new schema.
3. Run the `1-archive` script of your database. It moves the old tables to `legacy_messaging` and deletes nothing.
4. Enter the provider settings again. Old passwords are not carried over. Create new ones at the provider, because the old ones were readable in the database.
5. Deploy or start the module. It creates the new tables.
6. Run the `2-copy` script of the channel. It copies the blacklist, info and campaign templates and campaigns.
7. Check the templates. Placeholders must have the `{{name}}` form and be listed in Parameters. Copied email templates use their name as the subject.
8. Set priority and daily limit of the senders again. Old waiting messages are not sent.
9. When everything works, drop the `legacy_messaging` tables and old backups yourself, following your retention rules. They still contain passwords, codes and recipients.

To go back before step 6, stop the module, drop the new tables, move the old tables back to their place and run the previous version.
