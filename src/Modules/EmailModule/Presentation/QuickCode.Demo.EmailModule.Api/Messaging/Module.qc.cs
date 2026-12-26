#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuickCode.Messaging;
using QuickCode.Demo.Infrastructure.Data;
using QuickCode.Demo.Infrastructure.Data.Helpers;
using QuickCode.Demo.Infrastructure.Web.Controllers;

namespace QuickCode.Demo.EmailModule.Api
{
    public static class MessagingRegistration
    {
        public static IServiceCollection AddMessaging(this IServiceCollection services)
        {
            LoadLocalSettings();
            using var stream = typeof(MessagingRegistration).Assembly.GetManifestResourceStream("messaging.secrets.json")!;
            var manifest = MessagingManifest.Parse(new StreamReader(stream).ReadToEnd());
            services.AddSingleton<ISecretSource, ConfigurationSecretSource>();
            services.AddSingleton(p => new MessagingSettings(manifest, p.GetRequiredService<ISecretSource>()));
            services.AddSingleton(p =>
            {
                var scopes = p.GetRequiredService<IServiceScopeFactory>();
                var databaseType = SqlDialect.FromConfiguration(p.GetRequiredService<IConfiguration>());
                return new MessagingStore(manifest.Channel, databaseType, async ct =>
                {
                    using var scope = scopes.CreateScope();
                    return await scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>().CreateWriteConnectionAsync(ct);
                });
            });
            services.AddSingleton(p => new DeliveryService(p.GetRequiredService<MessagingSettings>(), p.GetRequiredService<MessagingStore>(),
                MessageProviders.For(manifest.Channel, ProviderCalls.CreateClient())));
            services.AddHostedService<MessageQueueWorker>();
            return services;
        }

        /// <summary>For dotnet run: reads .env.email-module from this folder or a parent. Existing variables win.</summary>
        private static void LoadLocalSettings()
        {
            for (var folder = new DirectoryInfo(Directory.GetCurrentDirectory()); folder != null; folder = folder.Parent)
            {
                var file = Path.Combine(folder.FullName, ".env.email-module");
                if (!File.Exists(file)) continue;
                DotNetEnv.Env.NoClobber().Load(file);
                return;
            }
        }
    }

    /// <summary>
    /// Runs only when EMAIL_QUEUE_WORKER is true. Cloud Run stops CPU between requests, so there the queue endpoint is called on a schedule.
    /// </summary>
    public sealed class MessageQueueWorker(MessagingSettings settings, DeliveryService delivery, ILogger<MessageQueueWorker> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!settings.QueueWorker) return;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { await delivery.RunQueue(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { logger.LogError("Message queue run failed: {Error}", e.GetType().Name); }
            }
        }
    }
}

namespace QuickCode.Demo.EmailModule.Api.Controllers
{
    /// <summary>
    /// Results are JsonResult on purpose: the API log filter writes arguments of ObjectResult actions to the log.
    /// </summary>
    public partial class DeliveryController(DeliveryService delivery, MessagingSettings settings) : QuickCodeBaseApiController
    {
        /// <summary>Set by the Gateway approval code only. Other callers cannot obtain a token with this claim.</summary>
        public const string ApprovalClaim = "approval_delivery";

        [HttpPost("otp")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(DeliveryResult))]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> OtpAsync([FromBody] OtpDeliveryRequest request, CancellationToken cancellationToken) =>
            User.HasClaim(ApprovalClaim, "EMAIL") ? Json(await delivery.SendOtp(request, cancellationToken)) : new StatusCodeResult(StatusCodes.Status403Forbidden);

        [HttpPost("messages")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(DeliveryResult))]
        public async Task<IActionResult> MessagesAsync([FromBody] MessageRequest request, CancellationToken cancellationToken) =>
            Json(await delivery.Send(request, cancellationToken));

        [HttpPost("test")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(DeliveryResult))]
        public async Task<IActionResult> TestAsync([FromBody] TestMessageRequest request, CancellationToken cancellationToken) =>
            Json(await delivery.SendTest(request, "Demo", cancellationToken));

        [HttpGet("status")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(ChannelStatus))]
        public async Task<IActionResult> StatusAsync(CancellationToken cancellationToken) => Json(await delivery.Status(cancellationToken));

        [HttpPost("queue/run")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(QueueRunResult))]
        public async Task<IActionResult> RunQueueAsync(CancellationToken cancellationToken) => Json(await delivery.RunQueue(cancellationToken));

        /// <summary>For a scheduler. Needs EMAIL_QUEUE_TRIGGER_KEY in the X-Queue-Trigger-Key header.</summary>
        [AllowAnonymous]
        [HttpPost("queue/trigger")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(QueueRunResult))]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> TriggerQueueAsync(CancellationToken cancellationToken)
        {
            var expected = settings.QueueTriggerKey;
            var given = Request.Headers["X-Queue-Trigger-Key"].ToString();
            if (string.IsNullOrEmpty(expected) || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(expected)), SHA256.HashData(Encoding.UTF8.GetBytes(given))))
                return new StatusCodeResult(StatusCodes.Status401Unauthorized);
            return Json(await delivery.RunQueue(cancellationToken));
        }

        private static JsonResult Json(object value) => new(value);
    }
}
