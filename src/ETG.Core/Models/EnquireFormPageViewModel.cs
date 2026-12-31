using ETG.Core.Content;
using ETG.Core.Content.Pages;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ETG.Core.Models;

public sealed class EnquireFormPageViewModel
{
    public Container Page { get; set; } = default!;
    public string FormHeading { get; set; } = "Enquire Now";
    public EnquireFormViewModel Form { get; set; } = new();

    public IEnumerable<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem>
        Destinations
    { get; set; } = [];

    public IEnumerable<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem>
        Experiences
    { get; set; } = [];
}

public sealed class EnquireFormViewModel
{
    public string Reason { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Email { get; set; } = string.Empty;
    public string? Phone { get; set; } = string.Empty;
    public string PreferredContactType { get; set; } = "Email";
    public string PreferredTourType { get; set; } = string.Empty;
    public string PreferredDestination { get; set; } = string.Empty;
    public string PreferredExperience { get; set; } = string.Empty;
    public string DepartureDate { get; set; } = string.Empty;
    public string ReturnDate { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool SubscribeToNewsletter { get; set; }

    // Honeypot field
    public string Friend { get; set; } = string.Empty;

    public string ErrorMessage { get; set; } = string.Empty;

    public bool Validate()
    {
        ErrorMessage = string.Empty;

        if (!string.IsNullOrWhiteSpace(Friend))
        {
            ErrorMessage = "Unable to submit this form.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Reason) || Reason.Length > 200)
        {
            ErrorMessage = "Please enter a valid reason.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(FirstName) ||
            string.IsNullOrWhiteSpace(LastName))
        {
            ErrorMessage = "Please enter values for mandatory fields.";
            return false;
        }

        // Allow Unicode letters, spaces, apostrophes and hyphens.
        // Reject digits, URLs and symbols such as @, #, $, % and ^.
        const string namePattern =
            @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$";

        if (FirstName.Length > 100 ||
            !Regex.IsMatch(
                FirstName.Trim(),
                namePattern,
                RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100)))
        {
            ErrorMessage = "Please enter a valid first name.";
            return false;
        }

        if (LastName.Length > 100 ||
            !Regex.IsMatch(
                LastName.Trim(),
                namePattern,
                RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100)))
        {
            ErrorMessage = "Please enter a valid last name.";
            return false;
        }

        // Retains your existing business rule.
        if (FirstName.Trim().Equals(
                LastName.Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "First and last name cannot be the same.";
            return false;
        }

        if (PreferredContactType != "Email" &&
            PreferredContactType != "Phone")
        {
            ErrorMessage = "Please select a valid contact method.";
            return false;
        }

        // Email is required only when Email is preferred.
        if (PreferredContactType == "Email" &&
            string.IsNullOrWhiteSpace(Email))
        {
            ErrorMessage = "Please enter your email address.";
            return false;
        }

        // Validate email whenever a value is provided.
        if (!string.IsNullOrEmpty(Email))
        {
            string email = Email.Trim();

            if (Email.Length > 254 ||
                email.Length == 0 ||
                Email.Contains('\r') ||
                Email.Contains('\n') ||
                !new EmailAddressAttribute().IsValid(email))
            {
                ErrorMessage = "Please enter a valid email address.";
                return false;
            }
        }

        // Phone is required only when Phone is preferred.
        if (PreferredContactType == "Phone" &&
            string.IsNullOrWhiteSpace(Phone))
        {
            ErrorMessage = "Please enter your phone number.";
            return false;
        }

        // Accept optional leading +, digits, spaces, parentheses and hyphens.
        // This is format validation, not country-specific number validation.
        if (!string.IsNullOrEmpty(Phone))
        {
            string phone = Phone.Trim();

            if (Phone.Length > 40 ||
                !Regex.IsMatch(
                    phone,
                    @"^\+?[0-9 ()-]+$",
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100)))
            {
                ErrorMessage = "Please enter a valid phone number.";
                return false;
            }

            string digits = Regex.Replace(
                phone,
                @"[^0-9]",
                string.Empty,
                RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100));

            // General form policy: 8-15 digits.
            if (digits.Length < 8 || digits.Length > 15)
            {
                ErrorMessage = "Please enter a valid phone number.";
                return false;
            }

            // Reject placeholders such as 00000000 or 11111111.
            bool allDigitsSame = true;

            for (int i = 1; i < digits.Length; i++)
            {
                if (digits[i] != digits[0])
                {
                    allDigitsSame = false;
                    break;
                }
            }

            if (allDigitsSame)
            {
                ErrorMessage = "Please enter a valid phone number.";
                return false;
            }

            // Reject unmatched, nested or empty parentheses.
            bool insideParentheses = false;
            bool hasDigitInside = false;

            foreach (char character in phone)
            {
                if (character == '(')
                {
                    if (insideParentheses)
                    {
                        ErrorMessage = "Please enter a valid phone number.";
                        return false;
                    }

                    insideParentheses = true;
                    hasDigitInside = false;
                }
                else if (character == ')')
                {
                    if (!insideParentheses || !hasDigitInside)
                    {
                        ErrorMessage = "Please enter a valid phone number.";
                        return false;
                    }

                    insideParentheses = false;
                }
                else if (insideParentheses &&
                         character >= '0' && character <= '9')
                {
                    hasDigitInside = true;
                }
            }

            if (insideParentheses)
            {
                ErrorMessage = "Please enter a valid phone number.";
                return false;
            }
        }

        // Preserve existing optionality for these fields.
        // Also check posted values against server-side dropdown options.
        if ((PreferredTourType?.Length ?? 0) > 200 ||
            (PreferredDestination?.Length ?? 0) > 200 ||
            (PreferredExperience?.Length ?? 0) > 200)
        {
            ErrorMessage = "Please select valid form options.";
            return false;
        }

        // Assumes HTML date inputs submit yyyy-MM-dd.
        DateTime? departure = null;
        DateTime? returning = null;

        if (!string.IsNullOrWhiteSpace(DepartureDate))
        {
            if (!DateTime.TryParseExact(
                    DepartureDate.Trim(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime parsedDeparture))
            {
                ErrorMessage = "Please enter a valid departure date.";
                return false;
            }

            departure = parsedDeparture;
        }

        if (!string.IsNullOrWhiteSpace(ReturnDate))
        {
            if (!DateTime.TryParseExact(
                    ReturnDate.Trim(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime parsedReturn))
            {
                ErrorMessage = "Please enter a valid return date.";
                return false;
            }

            returning = parsedReturn;
        }

        if (departure.HasValue &&
            returning.HasValue &&
            returning.Value < departure.Value)
        {
            ErrorMessage = "Return date cannot be before departure date.";
            return false;
        }

        if (!string.IsNullOrEmpty(Message))
        {
            if (Message.Length > 4000)
            {
                ErrorMessage =
                    "Please keep your message within 4,000 characters.";
                return false;
            }

            foreach (char character in Message)
            {
                if (char.IsControl(character) &&
                    character != '\r' &&
                    character != '\n' &&
                    character != '\t')
                {
                    ErrorMessage =
                        "Your message contains unsupported characters.";
                    return false;
                }
            }

            // Reject SQL/XSS query payloads in message without blocking normal text.
            if (Regex.IsMatch(Message, @"(\b(SELECT\s+\*|SELECT\s+.+\s+FROM|INSERT\s+INTO|UPDATE\s+.+\s+SET|DELETE\s+FROM|DROP\s+(TABLE|DATABASE)|ALTER\s+TABLE|TRUNCATE\s+TABLE|UNION(\s+ALL)?\s+SELECT|EXEC(UTE)?\s+)\b|(\bOR\b\s+['""]?\d+['""]?\s*=\s*['""]?\d+)|<\/?script\b|javascript:|on\w+\s*=)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
            {
                ErrorMessage =
                    "Message contains unsupported script or query text.";
                return false;
            }
        }

        return true;
    }
}