using CMS.OnlineForms;
using ETG.Core.Content.Forms;
using ETG.Web.Services;
using ETG.Web.Services.Email;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace ETG.Web.Components.ViewComponents.SubscribeNow;

public class SubscribeNowViewComponent : ViewComponent
{
    public IViewComponentResult Invoke()
    {
        return View(
            "~/Components/ViewComponents/SubscribeNow/SubscribeNow.cshtml",
            GetSubscribeNowQuery.Get());
    }
}

public class SubscribeNowViewModel
{
    [Required(ErrorMessage = "Please enter your email address.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [StringLength(254, ErrorMessage = "Email address is too long.")]
    [RegularExpression(
        @"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?)+$",
        ErrorMessage = "Please enter a valid email address.")]
    public string EmailAddress { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please select an option.")]
    [RegularExpression(
        "^(Yes|No)$",
        ErrorMessage = "Please select Yes or No.")]
    public string IsTravelAgent { get; set; } = string.Empty;

    // Honeypot field
    public string? Friend { get; set; }

    // Optional: supplied by the page, omitted by the footer.
    [StringLength(100, ErrorMessage = "First name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "First name can contain only letters, spaces, apostrophes and hyphens.")]
    public string? FirstName { get; set; }

    [StringLength(100, ErrorMessage = "Last name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "Last name can contain only letters, spaces, apostrophes and hyphens.")]
    public string? LastName { get; set; }
}

public static class GetSubscribeNowQuery
{
    public static SubscribeNowViewModel Get()
    {
        return new SubscribeNowViewModel();
    }

    public static async Task<bool> SaveAsync(SubscribeNowViewModel model, IFormEmailService formEmailService, ILogger logger, ContactTagService contactTagService, ETG.Web.Automation.FormAutomationService? formAutomationService = null)
    {
        if (model == null)
        {
            throw new ArgumentNullException(nameof(model));
        }

        // Server-side honeypot validation.
        if (!string.IsNullOrEmpty(model.Friend))
        {
            return false;
        }

        // Names remain optional because the footer does not supply them.
        const string namePattern =
            @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$";

        foreach (var name in new[] { model.FirstName, model.LastName })
        {
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (name.Length > 100 || string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            if (!System.Text.RegularExpressions.Regex.IsMatch(
                    name.Trim(),
                    namePattern,
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100)))
            {
                return false;
            }
        }

        var validationResults = new List<ValidationResult>();

        if (!Validator.TryValidateObject(
                model,
                new ValidationContext(model),
                validationResults,
                validateAllProperties: true))
        {
            return false;
        }

        var email = model.EmailAddress.Trim();

        var consumers = BizFormItemProvider
            .GetItems<CompetitionItem>()
            .WhereEquals(
                nameof(CompetitionItem.EmailAddress),
                email)
            .ToList();

        var agents = BizFormItemProvider
            .GetItems<CompetitionAgentsItem>()
            .WhereEquals(
                nameof(CompetitionAgentsItem.EmailAddress),
                email)
            .ToList();

        var previouslySubscribed =
            consumers.Count > 0 || agents.Count > 0;

        if (model.IsTravelAgent == "Yes")
        {
            var agent = agents
                .OrderBy(x => x.ItemID)
                .FirstOrDefault();

            if (agent == null)
            {
                agent = new CompetitionAgentsItem
                {
                    FirstName = string.Empty,
                    LastName = string.Empty
                };
            }

            agent.EmailAddress = email;
            agent.HasPreviouslySubscribed = previouslySubscribed;

            if (!string.IsNullOrWhiteSpace(model.FirstName))
            {
                agent.FirstName = model.FirstName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(model.LastName))
            {
                agent.LastName = model.LastName.Trim();
            }

            agent.FormUpdated = DateTime.Now;

            BizFormItemProvider.SetItem(agent);
            if (agent.ItemID > 0)
            {
                var formData = new Dictionary<string, string?>
                {
                    ["EmailAddress"] = agent.EmailAddress,
                    ["FirstName"] = agent.FirstName,
                    ["LastName"] = agent.LastName
                };

                try
                {
                    await formEmailService.SendCustomerConfirmationAsync(
                        FormEmailNames.CompetitionAgents,
                        agent.EmailAddress,
                        formData);
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        ex,
                        "CompetitionAgents confirmation email failed. ItemID: {ItemID}",
                        agent.ItemID);
                }
            }

            try
            {
                await contactTagService.TagCompetitionContactAsync(
                    agent.EmailAddress,
                    agent.FirstName,
                    agent.LastName,
                    isAgent: true);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "CompetitionAgents contact tagging failed. ItemID: {ItemID}", agent.ItemID);
            }

            if (formAutomationService is not null)
            {
                await formAutomationService.FireFormSubmittedAsync(agent, CompetitionAgentsItem.CLASS_NAME, email: agent.EmailAddress);
            }

            return agent.ItemID > 0;
        }

        var consumer = consumers
            .OrderBy(x => x.ItemID)
            .FirstOrDefault();

        if (consumer == null)
        {
            consumer = new CompetitionItem
            {
                FirstName = string.Empty,
                LastName = string.Empty
            };
        }

        consumer.EmailAddress = email;

        consumer.SetValue(
            nameof(CompetitionItem.IsTravelAgent),
            false);

        consumer.SetValue(
            nameof(CompetitionItem.HasPreviouslySubscribed),
            previouslySubscribed);

        if (!string.IsNullOrWhiteSpace(model.FirstName))
        {
            consumer.FirstName = model.FirstName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(model.LastName))
        {
            consumer.LastName = model.LastName.Trim();
        }

        consumer.FormUpdated = DateTime.Now;

        BizFormItemProvider.SetItem(consumer);

        if (consumer.ItemID > 0)
        {
            var formData = new Dictionary<string, string?>
            {
                ["EmailAddress"] = consumer.EmailAddress,
                ["IsTravelAgent"] = consumer.IsTravelAgent.ToString()
            };

            try
            {
                await formEmailService.SendCustomerConfirmationAsync(
                    FormEmailNames.Competition,
                    consumer.EmailAddress,
                    formData);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Competition confirmation email failed. ItemID: {ItemID}",
                    consumer.ItemID);
            }
        }

        try
        {
            await contactTagService.TagCompetitionContactAsync(
                consumer.EmailAddress,
                consumer.FirstName,
                consumer.LastName,
                isAgent: false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Competition contact tagging failed. ItemID: {ItemID}", consumer.ItemID);
        }

        if (formAutomationService is not null)
        {
            await formAutomationService.FireFormSubmittedAsync(consumer, CompetitionItem.CLASS_NAME, email: consumer.EmailAddress);
        }

        return consumer.ItemID > 0;
    }
}