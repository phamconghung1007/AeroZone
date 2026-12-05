using System.Globalization;
using AeroZone.Application.Abstractions;
using AeroZone.Web.Controllers;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace AeroZone.Web.Identity;

internal static class ManagementAuditBoundary
{
    internal static void Observe(HttpContext context)
    {
        var endpoint = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (endpoint is null || !typeof(ManagementController).IsAssignableFrom(endpoint.ControllerTypeInfo))
            return;

        context.Response.OnStarting(async () =>
        {
            var status = context.Response.StatusCode;
            var schedule = endpoint.ControllerName == "Schedule";
            var booking = context.GetEndpoint()?.Metadata.GetMetadata<BookingJsonAttribute>() is not null;
            if (booking && context.Items.ContainsKey(BookingJsonAttribute.AuditedByService))
                return;
            var denied = status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden ||
                status == StatusCodes.Status302Found &&
                context.Response.Headers.Location == "/account/password-required";
            if (!denied && status is not (StatusCodes.Status400BadRequest or StatusCodes.Status404NotFound or
                    StatusCodes.Status409Conflict or StatusCodes.Status413PayloadTooLarge or StatusCodes.Status429TooManyRequests) &&
                !((schedule || booking) && status is StatusCodes.Status422UnprocessableEntity or StatusCodes.Status503ServiceUnavailable))
                return;

            var id = int.TryParse(Convert.ToString(context.Request.RouteValues["id"], CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out var target) ? target : (int?)null;
            var entity = endpoint.ControllerName switch
            {
                "Branches" => "Branch",
                "Courts" => "Court",
                "Users" => "User",
                "Customers" or "Profile" => "Customer",
                "Tiers" => "MembershipTier",
                "Settings" => "SystemSettings",
                "PriceRules" => "PriceRule",
                "Schedule" => "Schedule",
                "CounterBookings" or "BookingLifecycle" => "Booking",
                "BookingReversals" when endpoint.ActionName.Contains("Cancel", StringComparison.Ordinal) ||
                    endpoint.ActionName.EndsWith("Preview", StringComparison.Ordinal) => "Booking",
                "BookingReversals" => "RefundRequest",
                "Invoices" => "Invoice",
                _ => "Management"
            };
            var operation = endpoint.ActionName switch
            {
                "Save" when endpoint.ControllerName == "PriceRules" => "Replaced",
                "Save" => id is null ? "Created" : "Updated",
                "Create" when HttpMethods.IsPost(context.Request.Method) => "Created",
                "Reset" => "PasswordReset",
                "Unlock" => "Unlocked",
                "SetBank" => "ReceivingAccountChanged",
                _ => endpoint.ActionName
            };
            var audit = context.RequestServices.GetRequiredService<IManagementFailureAudit>();
            try
            {
                await audit.RecordBoundaryAsync($"{entity}.{operation}", schedule ? null : id,
                    AuthenticationSetup.Correlation(context), denied, context.RequestAborted);
            }
            catch (Exception) when (schedule || booking)
            {
                // An unavailable audit store must not replace a structured schedule denial or error.
                context.RequestServices.GetRequiredService<ILogger<ScheduleController>>()
                    .LogWarning("Could not record an operations schedule boundary audit.");
            }
        });
    }
}
