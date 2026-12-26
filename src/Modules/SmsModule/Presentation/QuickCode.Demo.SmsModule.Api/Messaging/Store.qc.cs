#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dapper;

namespace QuickCode.Messaging;

public static class MessageStatuses
{
    public const string Pending = "Pending", Processing = "Processing", Sent = "Sent", Failed = "Failed", Expired = "Expired",
        InvalidRecipient = "InvalidRecipient", Unavailable = "ServiceUnavailable", Quota = "QuotaExceeded", Unknown = "Unknown";
}

public sealed record SenderRow(int Id, string Name, string Address, string ProviderType, string Profile, int DailyLimit);
public sealed record TemplateRow(string Name, string Type, string DefaultLanguage, string? Parameters, string Language, string? Subject, string Content);
public sealed record StoredMessage(int Id, string Status, int AttemptCount);
public sealed record QueuedMessage(int QueueId, int MessageId, int? CampaignId, string RequestKey, string Recipient, string? Subject,
    string Body, string TemplateName, string TemplateType, int AttemptCount);
public sealed record LogEntry(int MessageId, int? CampaignId, int? SenderId, string? TransactionRef, string MaskedRecipient, string TemplateName,
    string Status, int Attempt, string? ProviderMessageId, string? ErrorCode, DateTime At);

/// <summary>SQL for the module's own tables. Works with SQL Server, PostgreSQL and MySQL.</summary>
public sealed class MessagingStore(string channel, string databaseType, Func<CancellationToken, Task<DbConnection>> open)
{
    private readonly bool mssql = databaseType == "mssql", mysql = databaseType == "mysql", email = channel == "EMAIL";

    // Names in {braces} are quoted for the database in use. All values are parameters.
    private string Sql(string text) => Regex.Replace(text, @"\{(\w+)\}", m => mssql ? $"[{m.Groups[1].Value}]" : mysql ? $"`{m.Groups[1].Value}`" : $"\"{m.Groups[1].Value}\"");

    private async Task<T> Run<T>(Func<DbConnection, Task<T>> work, CancellationToken ct)
    {
        await using var connection = await open(ct);
        return await work(connection);
    }

    private Task<int> Execute(string sql, object args, CancellationToken ct) =>
        Run(c => c.ExecuteAsync(new CommandDefinition(Sql(sql), args, cancellationToken: ct)), ct);

    private Task<int> Insert(DbConnection c, string table, Dictionary<string, object?> values, DbTransaction? tx, CancellationToken ct)
    {
        values["IsDeleted"] = false;
        var columns = string.Join(", ", values.Keys.Select(k => $"{{{k}}}"));
        var parameters = string.Join(", ", values.Keys.Select(k => "@" + k));
        var sql = $"INSERT INTO {{{table}}} ({columns}) {(mssql ? "OUTPUT INSERTED.{ID} " : "")}VALUES ({parameters})"
            + (mssql ? "" : mysql ? "; SELECT LAST_INSERT_ID()" : " RETURNING {ID}");
        return c.ExecuteScalarAsync<int>(new CommandDefinition(Sql(sql), new DynamicParameters(values), tx, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<SenderRow>> ActiveSenders(CancellationToken ct) =>
        (await Run(c => c.QueryAsync(new CommandDefinition(Sql(
            $"SELECT {{ID}} AS id, {{NAME}} AS name, {{{(email ? "EMAIL_ADDRESS" : "PHONE_NUMBER")}}} AS address, {{PROVIDER_TYPE}} AS provider, {{CREDENTIAL_PROFILE}} AS account, {{DAILY_LIMIT}} AS dailylimit " +
            "FROM {SENDERS} WHERE {IS_ACTIVE} = @yes AND {IsDeleted} = @no ORDER BY {PRIORITY}, {ID}"), new { yes = true, no = false }, cancellationToken: ct)), ct))
        .Select(r => new SenderRow((int)r.id, (string)r.name, (string)r.address, (string)r.provider, (string)r.account, (int)r.dailylimit)).ToArray();

    /// <summary>Adds the first sender of a new account. A sender an administrator deleted stays deleted.</summary>
    public Task<bool> AddFirstSender(string account, string label, string providerType, string address, CancellationToken ct) => Run(async c =>
    {
        if (await c.ExecuteScalarAsync<int>(new CommandDefinition(Sql("SELECT COUNT(*) FROM {SENDERS} WHERE {CREDENTIAL_PROFILE} = @account"), new { account }, cancellationToken: ct)) > 0)
            return false;
        await Insert(c, "SENDERS", new()
        {
            ["NAME"] = label, [email ? "EMAIL_ADDRESS" : "PHONE_NUMBER"] = address, ["PROVIDER_TYPE"] = providerType,
            ["CREDENTIAL_PROFILE"] = account, ["IS_ACTIVE"] = true, ["PRIORITY"] = 1, ["DAILY_LIMIT"] = 1000
        }, null, ct);
        return true;
    }, ct);

    /// <summary>Takes one unit of the sender's daily limit in a single conditional update, so parallel workers cannot exceed it.</summary>
    public Task<bool> Reserve(SenderRow sender, DateTime day, CancellationToken ct) => Run(async c =>
    {
        if (sender.DailyLimit <= 0) return false;
        var args = new { key = UsageKey(sender.Id, day), limit = sender.DailyLimit };
        Task<int> Take() => c.ExecuteAsync(new CommandDefinition(Sql(
            "UPDATE {SENDER_USAGES} SET {SENT_COUNT} = {SENT_COUNT} + 1 WHERE {USAGE_KEY} = @key AND {SENT_COUNT} < @limit"), args, cancellationToken: ct));
        if (await Take() == 1) return true;
        try
        {
            await Insert(c, "SENDER_USAGES", new() { ["USAGE_KEY"] = args.key, ["SENDER_ID"] = sender.Id, ["USAGE_DATE"] = day.Date, ["SENT_COUNT"] = 1 }, null, ct);
            return true;
        }
        catch (DbException) { return await Take() == 1; } // The row exists: the limit is reached or another worker created it.
    }, ct);

    public Task Release(SenderRow sender, DateTime day, CancellationToken ct) => Execute(
        "UPDATE {SENDER_USAGES} SET {SENT_COUNT} = {SENT_COUNT} - 1 WHERE {USAGE_KEY} = @key AND {SENT_COUNT} > 0", new { key = UsageKey(sender.Id, day) }, ct);

    private static string UsageKey(int sender, DateTime day) => $"{sender}:{day:yyyyMMdd}";

    /// <summary>Requested language, then the template's default language, then the text on the template.</summary>
    public Task<TemplateRow?> Template(string name, string language, CancellationToken ct) => Run(async c =>
    {
        var subject = email ? ", {SUBJECT} AS subject" : ", NULL AS subject";
        var t = await c.QueryFirstOrDefaultAsync(new CommandDefinition(Sql(
            $"SELECT {{NAME}} AS name, {{TYPE}} AS type, {{DEFAULT_LANGUAGE}} AS language, {{PARAMETERS}} AS parameters, {{CONTENT}} AS content{subject} FROM {{MESSAGE_TEMPLATES}} WHERE {{NAME}} = @name"), // This table has no soft delete.
            new { name }, cancellationToken: ct));
        if (t == null) return null;
        var fallback = (string)t.language;
        var rows = (await c.QueryAsync(new CommandDefinition(Sql(
            $"SELECT {{LANGUAGE}} AS language, {{CONTENT}} AS content{subject} FROM {{MESSAGE_TEMPLATE_TRANSLATIONS}} WHERE {{TEMPLATE_NAME}} = @name AND {{IsDeleted}} = @no AND {{LANGUAGE}} IN (@language, @fallback)"),
            new { name, no = false, language, fallback }, cancellationToken: ct))).ToArray();
        var text = rows.FirstOrDefault(r => string.Equals((string)r.language, language, StringComparison.OrdinalIgnoreCase)) ?? rows.FirstOrDefault();
        return new TemplateRow((string)t.name, (string)t.type, fallback, (string?)t.parameters,
            text == null ? fallback : (string)text.language, (string?)(text ?? t).subject, (string)(text ?? t).content);
    }, ct);

    public async Task<IReadOnlyList<string>> BlacklistReasons(string recipient, CancellationToken ct)
    {
        var values = new[] { recipient.ToLowerInvariant(), recipient.TrimStart('+').ToLowerInvariant() };
        return (await Run(c => c.QueryAsync<string>(new CommandDefinition(Sql(
            "SELECT {REASON_TYPE} FROM {BLACK_LISTS} WHERE {IsDeleted} = @no AND (LOWER({RECIPIENT}) = @a OR LOWER({RECIPIENT}) = @b)"),
            new { no = false, a = values[0], b = values[1] }, cancellationToken: ct)), ct)).ToArray();
    }

    /// <summary>Priority of a running campaign, or null when it cannot send now.</summary>
    public Task<int?> CampaignPriority(int id, DateTime now, CancellationToken ct) => Run(c => c.QueryFirstOrDefaultAsync<int?>(new CommandDefinition(Sql(
        "SELECT {PRIORITY} FROM {CAMPAIGNS} WHERE {ID} = @id AND {IS_ACTIVE} = @yes AND {IsDeleted} = @no AND {START_DATE} <= @now AND {END_DATE} >= @now"),
        new { id, yes = true, no = false, now }, cancellationToken: ct)), ct);

    /// <summary>Stores the attempt before anything is sent. A repeated delivery key returns the first row.</summary>
    public async Task<(StoredMessage Row, bool Created)> StartOtp(string deliveryKey, string transactionRef, string masked, TemplateRow template,
        DateTime now, DateTime expires, DateTime lockedUntil, CancellationToken ct)
    {
        if (await Find("OTP_MESSAGES", "DELIVERY_KEY", deliveryKey, ct) is { } known) return (known, false);
        try
        {
            return (new(await Run(async c =>
            {
                await using var tx = await c.BeginTransactionAsync(ct);
                var id = await Insert(c, "OTP_MESSAGES", new()
                {
                    ["DELIVERY_KEY"] = deliveryKey, ["TRANSACTION_REF"] = transactionRef, ["MASKED_RECIPIENT"] = masked, ["TEMPLATE_NAME"] = template.Name,
                    ["LANGUAGE"] = template.Language, ["STATUS"] = MessageStatuses.Processing, ["CREATED_DATE"] = now, ["EXPIRES_DATE"] = expires, ["ATTEMPT_COUNT"] = 0
                }, tx, ct);
                await Insert(c, "OTP_MESSAGE_QUEUES", new()
                {
                    ["OTP_MESSAGE_ID"] = id, ["PRIORITY"] = 1, ["STATUS"] = MessageStatuses.Processing, ["ATTEMPT_COUNT"] = 0,
                    ["EXPIRES_DATE"] = expires, ["LOCK_ID"] = deliveryKey, ["LOCKED_UNTIL_DATE"] = lockedUntil
                }, tx, ct);
                await tx.CommitAsync(ct);
                return id;
            }, ct), MessageStatuses.Processing, 0), true);
        }
        catch (DbException)
        {
            // Another request may have stored the same key first.
            if (await Find("OTP_MESSAGES", "DELIVERY_KEY", deliveryKey, ct) is { } first) return (first, false);
            throw;
        }
    }

    public async Task FinishOtp(int id, string status, int attempts, int? senderId, DateTime now, CancellationToken ct)
    {
        await Execute("UPDATE {OTP_MESSAGES} SET {STATUS} = @status, {ATTEMPT_COUNT} = @attempts WHERE {ID} = @id", new { id, status, attempts }, ct);
        await Execute("UPDATE {OTP_MESSAGE_QUEUES} SET {STATUS} = @status, {ATTEMPT_COUNT} = @attempts, {SENDER_ID} = @senderId, {PROCESS_DATE} = @now, {LOCK_ID} = NULL, {LOCKED_UNTIL_DATE} = NULL WHERE {OTP_MESSAGE_ID} = @id",
            new { id, status, attempts, senderId, now }, ct);
    }

    public async Task<(StoredMessage Row, bool Created)> Enqueue(string requestKey, int? campaignId, string recipient, string? subject, string body,
        TemplateRow template, int priority, DateTime now, CancellationToken ct)
    {
        if (await Find("MESSAGES", "REQUEST_KEY", requestKey, ct) is { } known) return (known, false);
        try
        {
            return (new(await Run(async c =>
            {
                await using var tx = await c.BeginTransactionAsync(ct);
                var id = await Insert(c, "MESSAGES", new()
                {
                    ["REQUEST_KEY"] = requestKey, ["CAMPAIGN_ID"] = campaignId, ["RECIPIENT"] = recipient, ["SUBJECT"] = subject, ["BODY"] = body,
                    ["TEMPLATE_NAME"] = template.Name, ["LANGUAGE"] = template.Language, ["STATUS"] = MessageStatuses.Pending, ["ATTEMPT_COUNT"] = 0, ["CREATED_DATE"] = now
                }, tx, ct);
                await Insert(c, "MESSAGE_QUEUES", new()
                {
                    ["MESSAGE_ID"] = id, ["CAMPAIGN_ID"] = campaignId, ["RECIPIENT"] = recipient, ["PRIORITY"] = priority,
                    ["STATUS"] = MessageStatuses.Pending, ["ATTEMPT_COUNT"] = 0, ["NEXT_ATTEMPT_DATE"] = now
                }, tx, ct);
                await tx.CommitAsync(ct);
                return id;
            }, ct), MessageStatuses.Pending, 0), true);
        }
        catch (DbException)
        {
            // Another request may have stored the same key first.
            if (await Find("MESSAGES", "REQUEST_KEY", requestKey, ct) is { } first) return (first, false);
            throw;
        }
    }

    private Task<StoredMessage?> Find(string table, string column, string key, CancellationToken ct) => Run(async c =>
    {
        var row = await c.QueryFirstOrDefaultAsync(new CommandDefinition(Sql($"SELECT {{ID}} AS id, {{STATUS}} AS status, {{ATTEMPT_COUNT}} AS attempts FROM {{{table}}} WHERE {{{column}}} = @key"), new { key }, cancellationToken: ct));
        return row == null ? null : new StoredMessage((int)row.id, (string)row.status, (int)row.attempts);
    }, ct);

    public async Task<string?> MessageStatus(int id, CancellationToken ct) => await Run(c => c.ExecuteScalarAsync<string?>(
        new CommandDefinition(Sql("SELECT {STATUS} FROM {MESSAGES} WHERE {ID} = @id"), new { id }, cancellationToken: ct)), ct);

    public Task<IReadOnlyList<int>> DueQueueIds(DateTime now, int count, int? messageId, CancellationToken ct) => Run<IReadOnlyList<int>>(async c =>
        (await c.QueryAsync<int>(new CommandDefinition(Sql(
            $"SELECT {(mssql ? "TOP (@count) " : "")}{{ID}} FROM {{MESSAGE_QUEUES}} WHERE {{STATUS}} = 'Pending' AND {{IsDeleted}} = @no AND ({{NEXT_ATTEMPT_DATE}} IS NULL OR {{NEXT_ATTEMPT_DATE}} <= @now)" +
            (messageId == null ? "" : " AND {MESSAGE_ID} = @messageId") + $" ORDER BY {{PRIORITY}}, {{ID}}{(mssql ? "" : " LIMIT @count")}"),
            new { no = false, now, count, messageId }, cancellationToken: ct))).ToArray(), ct);

    /// <summary>Only one worker can move a row from Pending to Processing.</summary>
    public async Task<QueuedMessage?> Claim(int queueId, string lockId, DateTime lockedUntil, CancellationToken ct)
    {
        if (await Execute("UPDATE {MESSAGE_QUEUES} SET {STATUS} = 'Processing', {LOCK_ID} = @lockId, {LOCKED_UNTIL_DATE} = @lockedUntil WHERE {ID} = @queueId AND {STATUS} = 'Pending'",
                new { queueId, lockId, lockedUntil }, ct) != 1) return null;
        return await Run(async c =>
        {
            var r = await c.QueryFirstAsync(new CommandDefinition(Sql(
                "SELECT q.{ID} AS queueid, m.{ID} AS messageid, m.{CAMPAIGN_ID} AS campaignid, m.{REQUEST_KEY} AS requestkey, m.{RECIPIENT} AS recipient, m.{SUBJECT} AS subject, m.{BODY} AS body, m.{TEMPLATE_NAME} AS template, t.{TYPE} AS type, q.{ATTEMPT_COUNT} AS attempts " +
                "FROM {MESSAGE_QUEUES} q JOIN {MESSAGES} m ON m.{ID} = q.{MESSAGE_ID} JOIN {MESSAGE_TEMPLATES} t ON t.{NAME} = m.{TEMPLATE_NAME} WHERE q.{ID} = @queueId"), new { queueId }, cancellationToken: ct));
            return new QueuedMessage((int)r.queueid, (int)r.messageid, (int?)r.campaignid, (string)r.requestkey, (string)r.recipient, (string?)r.subject,
                (string)r.body, (string)r.template, (string)r.type, (int)r.attempts);
        }, ct);
    }

    public async Task Finish(QueuedMessage m, string lockId, string status, int attempts, int? senderId, DateTime now, DateTime? next, CancellationToken ct)
    {
        await Execute("UPDATE {MESSAGE_QUEUES} SET {STATUS} = @status, {ATTEMPT_COUNT} = @attempts, {SENDER_ID} = @senderId, {PROCESS_DATE} = @now, {NEXT_ATTEMPT_DATE} = @next, {LOCK_ID} = NULL, {LOCKED_UNTIL_DATE} = NULL WHERE {ID} = @id AND {LOCK_ID} = @lockId",
            new { id = m.QueueId, lockId, status, attempts, senderId, now, next }, ct);
        await Execute("UPDATE {MESSAGES} SET {STATUS} = @status, {ATTEMPT_COUNT} = @attempts, {LAST_ATTEMPT_DATE} = @now, {SENT_DATE} = @sent WHERE {ID} = @id",
            new { id = m.MessageId, status, attempts, now, sent = status == MessageStatuses.Sent ? now : (DateTime?)null }, ct);
    }

    /// <summary>A worker stopped while sending. The provider may have the message, so the row is not queued again.</summary>
    public async Task<int> CloseAbandoned(DateTime now, CancellationToken ct)
    {
        var count = 0;
        foreach (var (queue, key, message) in new[] { ("MESSAGE_QUEUES", "MESSAGE_ID", "MESSAGES"), ("OTP_MESSAGE_QUEUES", "OTP_MESSAGE_ID", "OTP_MESSAGES") })
        {
            var rows = (await Run(c => c.QueryAsync(new CommandDefinition(Sql($"SELECT {{ID}} AS id, {{{key}}} AS message FROM {{{queue}}} WHERE {{STATUS}} = 'Processing' AND {{LOCKED_UNTIL_DATE}} < @now"),
                new { now }, cancellationToken: ct)), ct)).ToArray();
            foreach (var row in rows)
            {
                if (await Execute($"UPDATE {{{queue}}} SET {{STATUS}} = 'Unknown', {{PROCESS_DATE}} = @now, {{LOCK_ID}} = NULL, {{LOCKED_UNTIL_DATE}} = NULL WHERE {{ID}} = @id AND {{STATUS}} = 'Processing' AND {{LOCKED_UNTIL_DATE}} < @now",
                        new { id = (int)row.id, now }, ct) != 1) continue;
                await Execute($"UPDATE {{{message}}} SET {{STATUS}} = 'Unknown' WHERE {{ID}} = @id", new { id = (int)row.message }, ct);
                count++;
            }
        }
        return count;
    }

    private static string? Short(string? value) => value is { Length: > 250 } ? value[..250] : value;

    public Task Log(LogEntry e, CancellationToken ct) => Run(c =>
    {
        var values = new Dictionary<string, object?>
        {
            [e.TransactionRef == null ? "MESSAGE_ID" : "OTP_MESSAGE_ID"] = e.MessageId, ["SENDER_ID"] = e.SenderId, ["ATTEMPT_DATE"] = e.At,
            ["MASKED_RECIPIENT"] = e.MaskedRecipient, ["TEMPLATE_NAME"] = e.TemplateName, ["STATUS"] = e.Status,
            ["PROVIDER_MESSAGE_ID"] = Short(e.ProviderMessageId), ["ERROR_CODE"] = Short(e.ErrorCode)
        };
        if (e.TransactionRef != null) values["TRANSACTION_REF"] = e.TransactionRef;
        else
        {
            values["CAMPAIGN_ID"] = e.CampaignId; values["ATTEMPT_COUNT"] = e.Attempt;
            values["SENT_DATE"] = e.Status == MessageStatuses.Sent ? e.At : null;
        }
        return Insert(c, e.TransactionRef == null ? "MESSAGE_LOGS" : "OTP_MESSAGE_LOGS", values, null, ct);
    }, ct);
}
