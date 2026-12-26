#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace QuickCode.Messaging;

/// <summary>Sent by the Gateway. The code can be read by the delivery service but never serialized.</summary>
public sealed class OtpDeliveryRequest
{
    private string code = "";

    [Required, StringLength(64, MinimumLength = 16)] public string DeliveryKey { get; set; } = "";
    [Required, StringLength(64)] public string TransactionRef { get; set; } = "";
    [Required, StringLength(250)] public string Recipient { get; set; } = "";
    public string Code { set => code = value ?? ""; }
    [StringLength(20)] public string? Language { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    public string ReadCode() => code;
}

public sealed class MessageRequest
{
    /// <summary>The same key is never sent twice. Leave empty to create a new message each time.</summary>
    [StringLength(64, MinimumLength = 8)] public string? RequestKey { get; set; }
    [Required, StringLength(250)] public string Recipient { get; set; } = "";
    [Required, StringLength(250)] public string TemplateName { get; set; } = "";
    [StringLength(20)] public string? Language { get; set; }
    public Dictionary<string, string>? Parameters { get; set; }
    public int? CampaignId { get; set; }
    /// <summary>1 is sent first.</summary>
    [Range(1, 1000)] public int? Priority { get; set; }
}

public sealed class TestMessageRequest
{
    [Required, StringLength(250)] public string Recipient { get; set; } = "";
    [StringLength(20)] public string? Language { get; set; }
}

/// <param name="Accepted">The provider accepted the message. This does not prove delivery.</param>
public sealed record DeliveryResult(bool Accepted, string Status, string? ErrorCode = null, int? MessageId = null, bool Duplicate = false);

public sealed record QueueRunResult(int Processed, int Accepted, int Abandoned);
public sealed record AccountStatus(string Name, string Provider, string State, IReadOnlyList<string> Problems, int ActiveSenders);
/// <param name="State">NotConfigured, Ready or Error.</param>
public sealed record ChannelStatus(string Channel, string State, IReadOnlyList<AccountStatus> Accounts, IReadOnlyList<string> UnknownAccounts, bool QueueTriggerConfigured, bool QueueWorker);

public static partial class MessageText
{
    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")] private static partial Regex Placeholder();
    [GeneratedRegex(@"^\+[1-9]\d{7,14}$")] private static partial Regex Phone();

    public static string? NormalizeRecipient(string? value, bool sms, string? countryCode)
    {
        value = value?.Trim() ?? "";
        if (!sms)
            return value.Length <= 250 && !value.Any(char.IsControl) && MailAddress.TryCreate(value, out var mail) && mail.Address == value ? value : null;
        var digits = Regex.Replace(value, @"[\s\-().]", "");
        if (digits.StartsWith("00")) digits = "+" + digits[2..];
        else if (!digits.StartsWith('+') && countryCode != null)
            digits = "+" + (digits.StartsWith('0') ? countryCode + digits[1..] : digits.StartsWith(countryCode) && digits.Length > 10 ? digits : countryCode + digits);
        return Phone().IsMatch(digits) ? digits : null;
    }

    public static string Mask(string recipient)
    {
        var at = recipient.LastIndexOf('@');
        return at > 0 ? $"{recipient[0]}***{recipient[at..]}" : recipient.Length < 7 ? "***" : $"{recipient[..3]}***{recipient[^2..]}";
    }

    /// <summary>Fails when a parameter is missing or is not declared by the template.</summary>
    public static bool TryRender(TemplateRow template, IReadOnlyDictionary<string, string> values, out string? subject, out string body)
    {
        var declared = (template.Parameters ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var valid = values.Keys.All(declared.Contains) && values.Values.All(v => v is { Length: <= 1000 });
        string Fill(string text, Func<string, string> encode) => Placeholder().Replace(text, m =>
        {
            if (declared.Contains(m.Groups[1].Value) && values.TryGetValue(m.Groups[1].Value, out var v)) return encode(v ?? "");
            valid = false;
            return "";
        });
        var html = template.Content.TrimStart().StartsWith('<');
        body = Fill(template.Content, v => html ? WebUtility.HtmlEncode(v) : v);
        subject = template.Subject == null ? null : Regex.Replace(Fill(template.Subject, v => v), @"[\r\n]+", " ");
        return valid && body.Trim().Length > 0 && (subject?.Length ?? 0) <= 250;
    }

    public static string Language(string? value) =>
        value is { Length: >= 2 } ? value.Split('-', '_', ',', ';')[0].Trim().ToLowerInvariant() : "";
}

public sealed class DeliveryService(MessagingSettings settings, MessagingStore store, IEnumerable<IMessageProvider> providers, TimeProvider? time = null, Func<TimeSpan, Task>? wait = null)
{
    public const string OtpTemplate = "OTP_VERIFICATION", TestTemplate = "TEST_MESSAGE";
    private static readonly TimeSpan OtpBudget = TimeSpan.FromSeconds(12), LockTime = TimeSpan.FromMinutes(5);
    private static readonly int[] RetryMinutes = [1, 5, 15, 60];
    private static readonly string[] HardBlocks = ["ManualBlock", "InvalidAddress", "Bounced"];
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly Func<TimeSpan, Task> pause = wait ?? Task.Delay;
    private readonly ConcurrentDictionary<string, bool> prepared = new();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private sealed record Attempt(SendOutcome Outcome, SenderRow? Sender)
    {
        public string Status => Outcome.Result switch
        {
            SendResult.Accepted => MessageStatuses.Sent,
            SendResult.Quota => MessageStatuses.Quota,
            SendResult.Rejected => MessageStatuses.Failed,
            SendResult.InvalidRecipient => MessageStatuses.InvalidRecipient,
            SendResult.Unknown => MessageStatuses.Unknown,
            _ => MessageStatuses.Unavailable
        };
    }

    /// <summary>
    /// Sends one code now. The code lives only in this call. After a restart or a failure the Gateway must create a new challenge.
    /// </summary>
    public async Task<DeliveryResult> SendOtp(OtpDeliveryRequest request, CancellationToken ct)
    {
        var now = Now;
        var expires = request.ExpiresAt.UtcDateTime;
        if (expires <= now) return new(false, MessageStatuses.Expired, "EXPIRED");
        if (!Regex.IsMatch(request.ReadCode(), @"^\d{4,10}$")) return new(false, MessageStatuses.Failed, "INVALID_CODE");
        if (MessageText.NormalizeRecipient(request.Recipient, settings.IsSms, settings.CountryCode) is not { } to)
            return new(false, MessageStatuses.InvalidRecipient, "INVALID_RECIPIENT");
        var template = await store.Template(OtpTemplate, MessageText.Language(request.Language), ct);
        if (template is not { Type: "Otp" }) return new(false, MessageStatuses.Failed, "TEMPLATE_NOT_FOUND");
        var values = new Dictionary<string, string> { ["code"] = request.ReadCode(), ["minutes"] = Math.Max(1, (int)Math.Ceiling((expires - now).TotalMinutes)).ToString() };
        if (!MessageText.TryRender(template, values, out var subject, out var body) || !body.Contains(request.ReadCode()))
            return new(false, MessageStatuses.Failed, "TEMPLATE_INVALID");

        var masked = MessageText.Mask(to);
        var (row, created) = await store.StartOtp(request.DeliveryKey, request.TransactionRef, masked, template, now, expires, now + LockTime, ct);
        if (!created) return new(row.Status == MessageStatuses.Sent, row.Status, "DUPLICATE", row.Id, true);

        // From here the row must be closed even when the caller goes away.
        var deadline = now + OtpBudget < expires ? now + OtpBudget : expires;
        var message = new OutboundMessage(request.DeliveryKey, MessageKind.Otp, "", to, subject, body);
        Attempt last;
        var attempts = 0;
        if ((await store.BlacklistReasons(to, CancellationToken.None)).Any(HardBlocks.Contains))
            last = new(new(SendResult.InvalidRecipient, ErrorCode: "BLACKLISTED"), null);
        else
            while (true)
            {
                using var limit = new CancellationTokenSource(deadline - Now > TimeSpan.Zero ? deadline - Now : TimeSpan.FromMilliseconds(1), clock);
                last = await TrySenders(message, limit.Token, (a, n) => store.Log(new(row.Id, null, a.Sender?.Id, request.TransactionRef, masked, template.Name,
                    a.Status, n, a.Outcome.ProviderMessageId, a.Outcome.ErrorCode, Now), CancellationToken.None), () => ++attempts);
                var delay = TimeSpan.FromSeconds(Math.Min(attempts, 4));
                if (last.Outcome.Result != SendResult.Transient || attempts >= settings.MaxAttempts || Now + delay >= deadline) break;
                await pause(delay);
            }
        await store.FinishOtp(row.Id, last.Status, attempts, last.Sender?.Id, Now, CancellationToken.None);
        return new(last.Outcome.Result == SendResult.Accepted, last.Status, last.Outcome.ErrorCode, row.Id);
    }

    /// <summary>Stores a normal message and makes the first attempt in the same call. The queue handles later attempts.</summary>
    public async Task<DeliveryResult> Send(MessageRequest request, CancellationToken ct)
    {
        if (MessageText.NormalizeRecipient(request.Recipient, settings.IsSms, settings.CountryCode) is not { } to)
            return new(false, MessageStatuses.InvalidRecipient, "INVALID_RECIPIENT");
        var template = await store.Template(request.TemplateName, MessageText.Language(request.Language), ct);
        if (template == null) return new(false, MessageStatuses.Failed, "TEMPLATE_NOT_FOUND");
        // A code must never reach the stored body or the general log.
        if (template.Type == "Otp") return new(false, MessageStatuses.Failed, "OTP_TEMPLATE_NOT_ALLOWED");
        if (template.Type == "Campaign" && request.CampaignId == null) return new(false, MessageStatuses.Failed, "CAMPAIGN_REQUIRED");
        int? campaignPriority = null;
        if (request.CampaignId is { } campaign && (campaignPriority = await store.CampaignPriority(campaign, Now, ct)) == null)
            return new(false, MessageStatuses.Failed, "CAMPAIGN_NOT_ACTIVE");
        if (!MessageText.TryRender(template, request.Parameters ?? [], out var subject, out var body))
            return new(false, MessageStatuses.Failed, "TEMPLATE_PARAMETERS");
        var (row, created) = await store.Enqueue(request.RequestKey ?? Guid.NewGuid().ToString("N"), request.CampaignId, to, subject, body, template,
            request.Priority ?? campaignPriority ?? 1, Now, ct);
        if (!created) return new(row.Status == MessageStatuses.Sent, row.Status, "DUPLICATE", row.Id, true);
        string? error = null;
        foreach (var id in await store.DueQueueIds(Now, 1, row.Id, CancellationToken.None)) error = (await Process(id))?.Outcome.ErrorCode;
        var status = await store.MessageStatus(row.Id, CancellationToken.None) ?? MessageStatuses.Pending;
        return new(status == MessageStatuses.Sent, status, error, row.Id);
    }

    public Task<DeliveryResult> SendTest(TestMessageRequest request, string project, CancellationToken ct) => Send(new MessageRequest
    {
        Recipient = request.Recipient, Language = request.Language, TemplateName = TestTemplate, Parameters = new() { ["project"] = project }
    }, ct);

    public async Task<QueueRunResult> RunQueue(CancellationToken ct, int batch = 20)
    {
        var abandoned = await store.CloseAbandoned(Now, ct);
        int processed = 0, accepted = 0;
        foreach (var id in await store.DueQueueIds(Now, batch, null, ct))
        {
            if (ct.IsCancellationRequested) break;
            if (await Process(id) is not { } attempt) continue;
            processed++;
            if (attempt.Outcome.Result == SendResult.Accepted) accepted++;
        }
        return new(processed, accepted, abandoned);
    }

    private async Task<Attempt?> Process(int queueId)
    {
        var none = CancellationToken.None;
        var lockId = Guid.NewGuid().ToString("N");
        if (await store.Claim(queueId, lockId, Now + LockTime, none) is not { } m) return null;
        var masked = MessageText.Mask(m.Recipient);
        var kind = m.CampaignId != null || m.TemplateType == "Campaign" ? MessageKind.Campaign : MessageKind.Info;
        var attempts = m.AttemptCount + 1;
        Attempt last;
        var reasons = await store.BlacklistReasons(m.Recipient, none);
        // Unsubscribing stops campaigns. It does not stop messages about the customer's own transactions.
        if (kind == MessageKind.Campaign ? reasons.Count > 0 : reasons.Any(HardBlocks.Contains))
            last = new(new(SendResult.InvalidRecipient, ErrorCode: "BLACKLISTED"), null);
        else if (m.CampaignId is { } campaign && await store.CampaignPriority(campaign, Now, none) == null)
            last = new(new(SendResult.Rejected, ErrorCode: "CAMPAIGN_NOT_ACTIVE"), null);
        else
        {
            using var limit = new CancellationTokenSource(LockTime - TimeSpan.FromMinutes(1), clock);
            last = await TrySenders(new(m.RequestKey, kind, "", m.Recipient, m.Subject, m.Body), limit.Token,
                (a, _) => store.Log(new(m.MessageId, m.CampaignId, a.Sender?.Id, null, masked, m.TemplateName, a.Status, attempts, a.Outcome.ProviderMessageId, a.Outcome.ErrorCode, Now), none));
        }
        var retry = last.Outcome.Result is SendResult.Transient or SendResult.Quota or SendResult.NotConfigured
            && attempts < settings.MaxAttempts;
        await store.Finish(m, lockId, retry ? MessageStatuses.Pending : last.Status, attempts, last.Sender?.Id, Now,
            retry ? Now.AddMinutes(RetryMinutes[Math.Min(attempts, RetryMinutes.Length) - 1]) : null, none);
        return last;
    }

    /// <summary>One pass over the active senders in priority order. Stops as soon as a message may have been sent.</summary>
    private async Task<Attempt> TrySenders(OutboundMessage message, CancellationToken ct, Func<Attempt, int, Task> log, Func<int>? count = null)
    {
        await PrepareSenders();
        var last = new Attempt(new(SendResult.NotConfigured, ErrorCode: "NO_ACTIVE_SENDER"), null);
        var pass = count?.Invoke() ?? 1;
        var called = false;
        foreach (var sender in await store.ActiveSenders(CancellationToken.None))
        {
            if (ct.IsCancellationRequested) break;
            var account = settings.Find(sender.Profile, sender.ProviderType);
            var provider = account == null ? null : providers.FirstOrDefault(p => p.ProviderType == account.ProviderType);
            if (provider == null || account!.Problems().Count > 0) { if (!called) last = new(new(SendResult.NotConfigured, ErrorCode: "NOT_CONFIGURED"), sender); continue; }
            var day = Now;
            if (!await store.Reserve(sender, day, CancellationToken.None)) { if (!called) last = new(new(SendResult.Quota, ErrorCode: "DAILY_LIMIT"), sender); continue; }
            called = true;
            last = new(await provider.SendAsync(account, message with { From = sender.Address }, ct), sender);
            if (last.Outcome.Result is not (SendResult.Accepted or SendResult.Unknown)) await store.Release(sender, day, CancellationToken.None);
            await log(last, pass);
            if (last.Outcome.Result is SendResult.Accepted or SendResult.Unknown or SendResult.InvalidRecipient || !settings.Failover) return last;
        }
        if (!called) await log(last, pass);
        return last;
    }

    private async Task PrepareSenders()
    {
        foreach (var account in settings.Accounts.Where(a => !prepared.ContainsKey(a.Name) && a.Problems().Count == 0))
        {
            await store.AddFirstSender(account.Name, account.Label, account.ProviderType, account.Require("FROM"), CancellationToken.None);
            prepared[account.Name] = true;
        }
    }

    public async Task<ChannelStatus> Status(CancellationToken ct)
    {
        await PrepareSenders();
        var senders = await store.ActiveSenders(ct);
        var accounts = settings.Accounts.Select(a =>
        {
            var problems = a.Problems();
            var active = senders.Count(s => settings.Find(s.Profile, s.ProviderType) == a);
            return new AccountStatus(a.Name, a.Label, problems.Count > 0 ? "Error" : active == 0 ? "NoActiveSender" : "Ready", problems, active);
        }).ToArray();
        var state = settings.Accounts.Count == 0 && settings.UnknownAccounts.Count == 0 ? "NotConfigured"
            : settings.UnknownAccounts.Count > 0 || accounts.Any(a => a.State != "Ready") ? "Error" : "Ready";
        return new(settings.Manifest.Channel, state, accounts, settings.UnknownAccounts, settings.QueueTriggerKey != null, settings.QueueWorker);
    }
}
