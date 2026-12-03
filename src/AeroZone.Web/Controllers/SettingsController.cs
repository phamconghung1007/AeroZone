using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Admin"), Route("manage/settings")]
public sealed class SettingsController(ISettingsAdministration settings) : ManagementController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var result = await settings.ListAsync(ct);
        return result.IsSuccess ? View(result.Data) : ProblemPage(result.Error);
    }

    [HttpPost]
    public async Task<IActionResult> Save(CancellationToken ct)
    {
        var keys = SystemSettingRules.All.SelectMany(rule => new[] { rule.Key, $"version.{rule.Key}" }).ToArray();
        if (!OnlyFields(keys)) return InvalidForm();
        var input = new List<SettingRow>();
        foreach (var rule in SystemSettingRules.All)
        {
            if (!Request.Form.TryGetValue(rule.Key, out var value) ||
                !Request.Form.TryGetValue($"version.{rule.Key}", out var encoded))
                return InvalidForm();
            var version = new byte[8];
            if (!Convert.TryFromBase64String(encoded.ToString(), version, out var count) || count != version.Length)
                return InvalidForm();
            input.Add(new SettingRow(rule.Key, value.ToString(), version));
        }
        return Completed(await settings.SaveAsync(input, Correlation, ct), "/manage/settings");
    }
}
