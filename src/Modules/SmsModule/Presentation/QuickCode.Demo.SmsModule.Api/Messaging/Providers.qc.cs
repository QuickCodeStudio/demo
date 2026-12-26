#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Amazon;
using Amazon.PinpointSMSVoiceV2;
using Amazon.PinpointSMSVoiceV2.Model;
using Amazon.Runtime;
using Amazon.SimpleEmailV2;
using Amazon.SimpleEmailV2.Model;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace QuickCode.Messaging;

/// <summary>What is known after one provider call. Unknown means it may have been sent, so it is never repeated.</summary>
public enum SendResult { Accepted, Transient, Quota, Rejected, InvalidRecipient, NotConfigured, Unknown }

/// <param name="ErrorCode">A short code. Provider text can hold the recipient or the message, so it is not kept.</param>
public sealed record SendOutcome(SendResult Result, string? ProviderMessageId = null, string? ErrorCode = null);

public enum MessageKind { Otp, Info, Campaign }

public sealed record OutboundMessage(string DeliveryKey, MessageKind Kind, string From, string To, string? Subject, string Body)
{
    public bool IsHtml => Body.TrimStart().StartsWith('<');
}

public interface IMessageProvider
{
    string ProviderType { get; }
    Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct);
}

public static class ProviderCalls
{
    /// <summary>JSON with a Content-Length. JsonContent streams in chunks, which some provider gateways do not read.</summary>
    public static HttpContent Json<T>(T value) => new StringContent(JsonSerializer.Serialize(value, JsonSerializerOptions.Web), Encoding.UTF8, "application/json");

    public const int TimeoutSeconds = 10;

    /// <summary>No redirects: credentials must not follow a response to another host.</summary>
    public static HttpClient CreateClient() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = TimeSpan.FromSeconds(TimeoutSeconds) };

    public static async Task<SendOutcome> Guard(Func<Task<SendOutcome>> send, CancellationToken ct)
    {
        try { return await send(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new(SendResult.Unknown, ErrorCode: "CANCELLED"); }
        catch (OperationCanceledException) { return new(SendResult.Unknown, ErrorCode: "TIMEOUT"); }
        catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
        { return new(SendResult.Transient, ErrorCode: "CONNECTION"); }
        catch (HttpRequestException) { return new(SendResult.Unknown, ErrorCode: "CONNECTION_LOST"); }
        catch (InvalidOperationException) { return new(SendResult.NotConfigured, ErrorCode: "NOT_CONFIGURED"); }
    }

    /// <summary>429 and 503 say that nothing was accepted. Other 5xx answers do not.</summary>
    public static SendOutcome FromStatus(HttpStatusCode status) => (int)status switch
    {
        429 => new(SendResult.Quota, ErrorCode: "RATE_LIMIT"),
        503 => new(SendResult.Transient, ErrorCode: "HTTP_503"),
        >= 500 => new(SendResult.Unknown, ErrorCode: $"HTTP_{(int)status}"),
        401 or 403 => new(SendResult.Rejected, ErrorCode: "AUTH"),
        _ => new(SendResult.Rejected, ErrorCode: $"HTTP_{(int)status}")
    };

    public static async Task<JsonElement?> ReadJson(HttpResponseMessage response, CancellationToken ct)
    {
        try { return (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct)).RootElement; }
        catch (JsonException) { return null; }
    }

    public static string? Text(JsonElement? json, string path)
    {
        var node = json;
        foreach (var part in path.Split('.'))
        {
            if (node is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty(part, out var next)) return null;
            node = next;
        }
        return node?.ValueKind switch { JsonValueKind.String => node.Value.GetString(), JsonValueKind.Number => node.Value.GetRawText(), _ => null };
    }

    public static AuthenticationHeaderValue Basic(string user, string password) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}")));
}

public sealed class TwilioProvider(HttpClient http, string endpoint = "https://api.twilio.com") : IMessageProvider
{
    public string ProviderType => "Twilio";

    public Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct) => ProviderCalls.Guard(async () =>
    {
        var sid = account.Require("ACCOUNT_SID");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/2010-04-01/Accounts/{Uri.EscapeDataString(sid)}/Messages.json");
        request.Headers.Authorization = ProviderCalls.Basic(sid, account.Require("AUTH_TOKEN"));
        var form = new Dictionary<string, string> { ["To"] = message.To, ["Body"] = message.Body };
        if (account["MESSAGING_SERVICE_SID"] is { } service) form["MessagingServiceSid"] = service;
        else form["From"] = message.From;
        if (message.Kind == MessageKind.Otp) form["ValidityPeriod"] = "300";
        request.Content = new FormUrlEncodedContent(form);
        using var response = await http.SendAsync(request, ct);
        var json = await ProviderCalls.ReadJson(response, ct);
        if (response.IsSuccessStatusCode)
            return ProviderCalls.Text(json, "sid") is { } id ? new(SendResult.Accepted, id) : new(SendResult.Unknown, ErrorCode: "BAD_RESPONSE");
        return ProviderCalls.Text(json, "code") switch
        {
            "21211" or "21614" or "21610" or "21612" => new(SendResult.InvalidRecipient, ErrorCode: "TWILIO_" + ProviderCalls.Text(json, "code")),
            { } code when response.StatusCode == HttpStatusCode.BadRequest => new(SendResult.Rejected, ErrorCode: "TWILIO_" + code),
            _ => ProviderCalls.FromStatus(response.StatusCode)
        };
    }, ct);
}

/// <summary>Netgsm SMS API v3. The token is kept until shortly before it expires.</summary>
public sealed class NetgsmProvider(HttpClient http, TimeProvider? time = null, string endpoint = "https://ext-api.netgsm.com.tr") : IMessageProvider
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (string Token, string Password, DateTimeOffset Until)> tokens = new();

    public string ProviderType => "Netgsm";

    public Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct) => ProviderCalls.Guard(async () =>
    {
        for (var attempt = 0; ; attempt++)
        {
            var (token, failure) = await GetToken(account, attempt > 0, ct);
            if (token == null) return failure!;
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/sms/v3/send" + (message.Kind == MessageKind.Otp ? "/otp" : ""));
            request.Headers.Authorization = new("Bearer", token);
            if (message.Kind == MessageKind.Otp)
            {
                if (account["OTP_ENTERPRISE"] == "true") request.Headers.Add("x-client", "enterprise");
                request.Content = ProviderCalls.Json(new { sender = message.From, text = message.Body, recipient = message.To });
            }
            else
                request.Content = ProviderCalls.Json(new
                {
                    sender = message.From,
                    messages = new[] { new { text = message.Body, recipient = message.To } },
                    encoding = account["ENCODING"],
                    iysFilter = message.Kind == MessageKind.Campaign ? account["IYS_FILTER"] : "NONE",
                    referenceId = message.DeliveryKey
                });
            using var response = await http.SendAsync(request, ct);
            // An expired token is refused before anything is sent, so one new login is safe.
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) continue;
            var json = await ProviderCalls.ReadJson(response, ct);
            if (response.IsSuccessStatusCode)
                return ProviderCalls.Text(json, "jobId") is { } id ? new(SendResult.Accepted, id) : new(SendResult.Unknown, ErrorCode: "BAD_RESPONSE");
            var code = ProviderCalls.Text(json, "code");
            return code switch
            {
                "INSUFFICIENT_CREDIT" => new(SendResult.Quota, ErrorCode: code),
                "NO_DELIVERABLE_MESSAGES" => new(SendResult.InvalidRecipient, ErrorCode: code),
                "INVALID_REQUEST" when ProviderCalls.Text(json, "message")?.StartsWith("recipient", StringComparison.Ordinal) == true
                    => new(SendResult.InvalidRecipient, ErrorCode: code),
                "INVALID_REQUEST" or "REJECTED_HEADER" or "REJECTED_IYS" or "FORBIDDEN" => new(SendResult.Rejected, ErrorCode: code),
                _ => ProviderCalls.FromStatus(response.StatusCode)
            };
        }
    }, ct);

    private async Task<(string? Token, SendOutcome? Failure)> GetToken(ProviderAccount account, bool renew, CancellationToken ct)
    {
        var password = account.Require("PASSWORD");
        if (!renew && tokens.TryGetValue(account.Name, out var known) && known.Password == password && known.Until > clock.GetUtcNow())
            return (known.Token, null);
        try
        {
            using var login = ProviderCalls.Json(new { username = account.Require("USERNAME"), password, scope = "sms" });
            using var response = await http.PostAsync($"{endpoint}/auth/v3/token", login, ct);
            var json = await ProviderCalls.ReadJson(response, ct);
            if (response.IsSuccessStatusCode && ProviderCalls.Text(json, "access_token") is { } token)
            {
                var seconds = int.TryParse(ProviderCalls.Text(json, "expires_in"), out var s) ? s : 60;
                tokens[account.Name] = (token, password, clock.GetUtcNow().AddSeconds(Math.Max(0, seconds - 30)));
                return (token, null);
            }
            return (null, (int)response.StatusCode is 429 or >= 500 ? new(SendResult.Transient, ErrorCode: "AUTH_UNAVAILABLE") : new(SendResult.Rejected, ErrorCode: "AUTH"));
        }
        // Nothing is sent during login, so a failure here is always safe to repeat.
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        { return (null, new(SendResult.Transient, ErrorCode: "AUTH_UNAVAILABLE")); }
    }
}

public sealed class SendGridProvider(HttpClient http, string? endpoint = null) : IMessageProvider
{
    public string ProviderType => "Sendgrid";

    public Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct) => ProviderCalls.Guard(async () =>
    {
        var host = endpoint ?? (account["DATA_REGION"] == "eu" ? "https://api.eu.sendgrid.com" : "https://api.sendgrid.com");
        using var request = new HttpRequestMessage(HttpMethod.Post, host + "/v3/mail/send");
        request.Headers.Authorization = new("Bearer", account.Require("API_KEY"));
        request.Content = ProviderCalls.Json(new Dictionary<string, object>
        {
            ["personalizations"] = new[] { new { to = new[] { new { email = message.To } } } },
            ["from"] = new { email = message.From },
            ["subject"] = message.Subject ?? "",
            ["content"] = new[] { new { type = message.IsHtml ? "text/html" : "text/plain", value = message.Body } },
            ["custom_args"] = new { deliveryKey = message.DeliveryKey },
            // Tracking would rewrite the message and record who opened a one-time code.
            ["tracking_settings"] = new { click_tracking = new { enable = false }, open_tracking = new { enable = false } }
        });
        using var response = await http.SendAsync(request, ct);
        return response.IsSuccessStatusCode
            ? new(SendResult.Accepted, response.Headers.TryGetValues("X-Message-Id", out var ids) ? ids.FirstOrDefault() : null)
            : ProviderCalls.FromStatus(response.StatusCode);
    }, ct);
}

/// <summary>
/// POSTs one JSON object to the endpoint in the deployment settings. The database cannot change the address.
/// </summary>
public sealed class CustomHttpProvider(HttpClient http, string channel) : IMessageProvider
{
    public string ProviderType => "CustomHttp";

    public Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct) => ProviderCalls.Guard(async () =>
    {
        var url = new Uri(account.Require("URL"), UriKind.Absolute);
        var hosts = account.Require("ALLOWED_HOSTS").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if ((url.Scheme != "https" && !url.IsLoopback) || url.UserInfo.Length > 0 || !hosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase))
            return new(SendResult.NotConfigured, ErrorCode: "HOST_NOT_APPROVED");
        var names = (account["FIELD_MAP"] ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        switch (account["AUTH_TYPE"])
        {
            case "bearer": request.Headers.Authorization = new("Bearer", account.Require("TOKEN")); break;
            case "basic": request.Headers.Authorization = ProviderCalls.Basic(account.Require("USERNAME"), account.Require("TOKEN")); break;
            case "header": request.Headers.TryAddWithoutValidation(account.Require("HEADER_NAME"), account.Require("TOKEN")); break;
        }
        request.Headers.TryAddWithoutValidation("Idempotency-Key", message.DeliveryKey);
        request.Content = ProviderCalls.Json(new Dictionary<string, string?>
        {
            ["deliveryKey"] = message.DeliveryKey, ["channel"] = channel, ["type"] = message.Kind.ToString().ToUpperInvariant(),
            ["from"] = message.From, ["to"] = message.To, ["subject"] = message.Subject, ["body"] = message.Body
        }.Where(p => p.Value != null).ToDictionary(p => names.GetValueOrDefault(p.Key, p.Key), p => p.Value));
        using var response = await http.SendAsync(request, ct);
        return response.IsSuccessStatusCode
            ? new(SendResult.Accepted, ProviderCalls.Text(await ProviderCalls.ReadJson(response, ct), account["ID_PATH"] ?? "messageId"))
            : ProviderCalls.FromStatus(response.StatusCode);
    }, ct);
}

public static class AwsCalls
{
    public static T Configure<T>(T config, ProviderAccount account, string? endpoint) where T : ClientConfig
    {
        config.RegionEndpoint = RegionEndpoint.GetBySystemName(account.Require("REGION"));
        if (endpoint != null) config.ServiceURL = endpoint;
        // The SDK would repeat calls after a timeout and could send twice.
        config.MaxErrorRetry = 0;
        config.Timeout = TimeSpan.FromSeconds(ProviderCalls.TimeoutSeconds);
        return config;
    }

    public static AWSCredentials Credentials(ProviderAccount account)
    {
        AWSCredentials credentials;
        if (account["AUTH_MODE"] == "role") credentials = FallbackCredentialsFactory.GetCredentials();
        else if (account["SESSION_TOKEN"] is { } session)
            credentials = new SessionAWSCredentials(account.Require("ACCESS_KEY_ID"), account.Require("SECRET_ACCESS_KEY"), session);
        else credentials = new BasicAWSCredentials(account.Require("ACCESS_KEY_ID"), account.Require("SECRET_ACCESS_KEY"));
        return account["ROLE_ARN"] is { } role ? new AssumeRoleAWSCredentials(credentials, role, "quickcode-messaging") : credentials;
    }

    public static Task<SendOutcome> Guard(Func<Task<SendOutcome>> send, CancellationToken ct) => ProviderCalls.Guard(async () =>
    {
        try { return await send(); }
        catch (AmazonServiceException e)
        {
            var code = string.IsNullOrEmpty(e.ErrorCode) ? $"HTTP_{(int)e.StatusCode}" : e.ErrorCode;
            if (code.Contains("Throttl") || code.Contains("TooManyRequests") || code.Contains("Quota") || code.Contains("LimitExceeded"))
                return new(SendResult.Quota, ErrorCode: code);
            if ((int)e.StatusCode == 503) return new(SendResult.Transient, ErrorCode: code);
            if ((int)e.StatusCode is 0 or >= 500) return new(SendResult.Unknown, ErrorCode: code);
            return new(SendResult.Rejected, ErrorCode: code);
        }
        catch (AmazonClientException) { return new(SendResult.NotConfigured, ErrorCode: "AWS_CREDENTIALS"); }
    }, ct);
}

public sealed class AwsSmsProvider(string? endpoint = null) : IMessageProvider
{
    public string ProviderType => "Aws";

    public Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct) => AwsCalls.Guard(async () =>
    {
        using var client = new AmazonPinpointSMSVoiceV2Client(AwsCalls.Credentials(account),
            AwsCalls.Configure(new AmazonPinpointSMSVoiceV2Config(), account, endpoint));
        try
        {
            var request = new SendTextMessageRequest
            {
                DestinationPhoneNumber = message.To,
                OriginationIdentity = message.From,
                MessageBody = message.Body,
                MessageType = message.Kind == MessageKind.Campaign ? MessageType.PROMOTIONAL : MessageType.TRANSACTIONAL,
                ConfigurationSetName = account["CONFIGURATION_SET"]
            };
            if (message.Kind == MessageKind.Otp) request.TimeToLive = 300;
            return new(SendResult.Accepted, (await client.SendTextMessageAsync(request, ct)).MessageId);
        }
        catch (Amazon.PinpointSMSVoiceV2.Model.ValidationException e) when (e.Fields?.Any(f => f.Name == "DestinationPhoneNumber") == true)
        { return new(SendResult.InvalidRecipient, ErrorCode: "INVALID_RECIPIENT"); }
    }, ct);
}

public sealed class SesProvider(string? endpoint = null) : IMessageProvider
{
    public string ProviderType => "Ses";

    public Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct) => AwsCalls.Guard(async () =>
    {
        using var client = new AmazonSimpleEmailServiceV2Client(AwsCalls.Credentials(account),
            AwsCalls.Configure(new AmazonSimpleEmailServiceV2Config(), account, endpoint));
        var content = new Content { Data = message.Body, Charset = "UTF-8" };
        var response = await client.SendEmailAsync(new SendEmailRequest
        {
            FromEmailAddress = message.From,
            Destination = new Destination { ToAddresses = [message.To] },
            ConfigurationSetName = account["CONFIGURATION_SET"],
            Content = new EmailContent
            {
                Simple = new Message
                {
                    Subject = new Content { Data = message.Subject ?? "", Charset = "UTF-8" },
                    Body = message.IsHtml ? new Body { Html = content } : new Body { Text = content }
                }
            }
        }, ct);
        return new(SendResult.Accepted, response.MessageId);
    }, ct);
}

public sealed class SmtpProvider : IMessageProvider
{
    public string ProviderType => "Smtp";

    public Task<SendOutcome> SendAsync(ProviderAccount account, OutboundMessage message, CancellationToken ct) => ProviderCalls.Guard(async () =>
    {
        var host = account.Require("HOST");
        var security = account["SECURITY"];
        if (security == "none" && host is not ("localhost" or "127.0.0.1")) return new(SendResult.NotConfigured, ErrorCode: "TLS_REQUIRED");
        using var client = new SmtpClient { Timeout = ProviderCalls.TimeoutSeconds * 1000 };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(ProviderCalls.TimeoutSeconds));
        // Nothing has been handed over until SendAsync starts, so these failures can be repeated.
        try
        {
            await client.ConnectAsync(host, int.Parse(account.Require("PORT")), security switch
            {
                "ssl" => SecureSocketOptions.SslOnConnect,
                "none" => SecureSocketOptions.None,
                _ => SecureSocketOptions.StartTls
            }, limit.Token);
            if (account["AUTH_MODE"] != "none")
                await client.AuthenticateAsync(account.Require("USERNAME"), account.Require("PASSWORD"), limit.Token);
        }
        catch (Exception e) when (e is AuthenticationException or SaslException) { return new(SendResult.Rejected, ErrorCode: "AUTH"); }
        catch (Exception e) when (e is SslHandshakeException or NotSupportedException) { return new(SendResult.Rejected, ErrorCode: "TLS"); }
        catch (Exception e) when (e is IOException or SocketException or SmtpCommandException or SmtpProtocolException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        { return new(SendResult.Transient, ErrorCode: "CONNECTION"); }

        using var mail = new MimeMessage();
        mail.From.Add(MailboxAddress.Parse(message.From));
        mail.To.Add(MailboxAddress.Parse(message.To));
        mail.Subject = message.Subject ?? "";
        mail.MessageId = $"{message.DeliveryKey}@{MailboxAddress.Parse(message.From).Domain}";
        mail.Body = new TextPart(message.IsHtml ? "html" : "plain") { Text = message.Body };
        try { await client.SendAsync(mail, limit.Token); }
        catch (SmtpCommandException e)
        {
            var temporary = (int)e.StatusCode is >= 400 and < 500;
            var code = $"SMTP_{(int)e.StatusCode}";
            if (temporary) return new((int)e.StatusCode == 452 ? SendResult.Quota : SendResult.Transient, ErrorCode: code);
            return new(e.ErrorCode == SmtpErrorCode.RecipientNotAccepted ? SendResult.InvalidRecipient : SendResult.Rejected, ErrorCode: code);
        }
        catch (Exception e) when (e is IOException or SmtpProtocolException) { return new(SendResult.Unknown, ErrorCode: "CONNECTION_LOST"); }
        try { await client.DisconnectAsync(true, limit.Token); } catch (Exception) { /* The message was already accepted. */ }
        return new(SendResult.Accepted, mail.MessageId);
    }, ct);
}

public static class MessageProviders
{
    public static IMessageProvider[] For(string channel, HttpClient http) => channel == "SMS"
        ? [new AwsSmsProvider(), new TwilioProvider(http), new NetgsmProvider(http), new CustomHttpProvider(http, channel)]
        : [new SesProvider(), new SmtpProvider(), new SendGridProvider(http), new CustomHttpProvider(http, channel)];
}
