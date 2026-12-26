using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using QuickCode.Demo.Infrastructure.Integration.Models;
using QuickCode.Demo.Infrastructure.Integration.Nswag.Clients.IdentityModuleApi.Contracts;
using QuickCode.Demo.Portal.Helpers;
using QuickCode.Demo.Portal.Helpers.Authorization;
using Api = QuickCode.Demo.Infrastructure.Integration.Nswag.Clients.EmailModuleApi.Contracts;

namespace QuickCode.Demo.Portal.Controllers.EmailModule
{
    /// <summary>EMAIL provider status, test message and queue run. Shows setting names, never values.</summary>
    [Permission("EmailModuleDelivery")]
    [Area("EmailModule")]
    [Route("EmailModuleDelivery")]
    public class DeliveryController : BaseController
    {
        private readonly Api.IDeliveryClient client;

        public DeliveryController(Api.IDeliveryClient client, ITableComboboxSettingsClient comboboxClient, IHttpContextAccessor accessor, IMemoryCache cache)
            : base(comboboxClient, accessor, cache) => this.client = client;

        [HttpGet("List")]
        public async Task<IActionResult> List()
        {
            Api.ChannelStatus status = null;
            try { status = await client.DeliveryStatusAsync(); }
            catch (QuickCodeSwaggerException e) { TempData["DeliveryError"] = FormatPortalQueryError(e); }
            return View("List", status);
        }

        // Insert and Update are the permission names the portal already checks.
        [HttpPost("Insert"), ValidateAntiForgeryToken]
        public Task<IActionResult> Insert(string recipient, string language) => Run(async () =>
        {
            var result = await client.DeliveryTestAsync(new Api.TestMessageRequest { Recipient = recipient ?? "", Language = language });
            return (result.Accepted, result.Accepted
                ? "The provider accepted the test message. Check the recipient to confirm delivery."
                : $"The test message was not accepted: {result.Status} ({result.ErrorCode}).");
        });

        [HttpPost("Update"), ValidateAntiForgeryToken]
        public Task<IActionResult> Update() => Run(async () =>
        {
            var result = await client.DeliveryRunQueueAsync();
            return (true, $"Processed {result.Processed} messages. The provider accepted {result.Accepted}. Marked as unknown: {result.Abandoned}.");
        });

        private async Task<IActionResult> Run(Func<Task<(bool Ok, string Text)>> action)
        {
            try
            {
                var (ok, text) = await action();
                TempData[ok ? "DeliveryInfo" : "DeliveryError"] = text;
            }
            catch (QuickCodeSwaggerException e) { TempData["DeliveryError"] = FormatPortalQueryError(e); }
            return RedirectToAction(nameof(List));
        }
    }
}
