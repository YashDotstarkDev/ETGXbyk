using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using TourContent = ETG.Core.Content.Tour;

namespace ETG.Core.Models.Tour;

public sealed class TourEnquireViewModel
{
    [BindNever]
    [ValidateNever]
    public TourContent? Tour { get; set; }

    public TourEnquireFormViewModel Form { get; set; } = new();

    [BindNever]
    [ValidateNever]
    public ShareLinksViewModel? ShareLinks { get; set; }
}

public sealed class TourEnquireFormViewModel : IValidatableObject
{
    [Required(ErrorMessage = "Please enter a valid first name.")]
    [StringLength(100, ErrorMessage = "First name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "First name can contain only letters, spaces, apostrophes and hyphens.")]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter a valid last name.")]
    [StringLength(100, ErrorMessage = "Last name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "Last name can contain only letters, spaces, apostrophes and hyphens.")]
    public string LastName { get; set; } = string.Empty;

    [StringLength(254, ErrorMessage = "Email cannot exceed 254 characters.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [RegularExpression(
        @"^[^\s\r\n]+$",
        ErrorMessage = "Email cannot contain whitespace.")]
    public string? Email { get; set; } = string.Empty;

    // Formatting characters do not count toward the 15-digit limit.
    [StringLength(40, ErrorMessage = "Phone number formatting is too long.")]
    [RegularExpression(
        @"^\+?[0-9 ()-]+$",
        ErrorMessage = "Phone number can contain only digits, an optional leading +, spaces, parentheses and hyphens.")]
    public string? Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please select a preferred contact method.")]
    [RegularExpression(
        @"^(Email|Phone)$",
        ErrorMessage = "Please select Email or Phone.")]
    public string PreferredContactMethod { get; set; } = "Email";

    [StringLength(4000, ErrorMessage = "Message cannot exceed 4,000 characters.")]
    public string? Message { get; set; } = string.Empty;

    public bool SubscribeToNewsletter { get; set; }

    // Honeypot field: must remain empty.
    public string? Friend { get; set; } = string.Empty;

    public string? TourCode { get; set; } = string.Empty;
    public string? TourLink { get; set; } = string.Empty;
    public string? TourName { get; set; } = string.Empty;
    public string? TourClass { get; set; } = string.Empty;
    public string? TourDepartureCity { get; set; } = string.Empty;
    public string? TourQuotedPrice { get; set; } = string.Empty;
    public string? PriceCurrency { get; set; } = string.Empty;
    public string? TourDiscountText { get; set; } = string.Empty;
    public string? TourDate { get; set; } = string.Empty;
    public DateTime DepartureDate { get; set; } = DateTime.Now;
    public DateTime? ReturnDate { get; set; } = DateTime.Now;
    public string? ErrorMessage { get; set; } = string.Empty;

    [StringLength(200, ErrorMessage = "Destination cannot exceed 200 characters.")]
    public string? PreferredDestination { get; set; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (!string.IsNullOrEmpty(Friend))
        {
            yield return new ValidationResult(
                "Unable to submit this form.",
                new[] { nameof(Friend) });
        }

        if (PreferredContactMethod == "Email" &&
            string.IsNullOrWhiteSpace(Email))
        {
            yield return new ValidationResult(
                "Please enter your email address.",
                new[] { nameof(Email) });
        }

        if (PreferredContactMethod == "Phone" &&
            string.IsNullOrWhiteSpace(Phone))
        {
            yield return new ValidationResult(
                "Please enter your phone number.",
                new[] { nameof(Phone) });
        }

        if (!string.IsNullOrEmpty(Phone))
        {
            // Attribute validation checks allowed characters.
            // Only run further checks on bounded, well-formed input.
            if (Phone.Length <= 40 &&
                Regex.IsMatch(
                    Phone,
                    @"^\+?[0-9 ()-]+$",
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100)))
            {
                string digits = Regex.Replace(
                    Phone,
                    @"[^0-9]",
                    string.Empty,
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100));

                // No universal minimum is imposed here.
                if (digits.Length == 0 || digits.Length > 15)
                {
                    yield return new ValidationResult(
                        "Please enter a valid phone number.",
                        new[] { nameof(Phone) });
                }
                else
                {
                    bool allDigitsSame = digits.Length > 1;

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
                        yield return new ValidationResult(
                            "Please enter a valid phone number.",
                            new[] { nameof(Phone) });
                    }
                }

                bool insideParentheses = false;
                bool hasDigitInside = false;
                bool invalidParentheses = false;

                foreach (char character in Phone)
                {
                    if (character == '(')
                    {
                        if (insideParentheses)
                        {
                            invalidParentheses = true;
                            break;
                        }

                        insideParentheses = true;
                        hasDigitInside = false;
                    }
                    else if (character == ')')
                    {
                        if (!insideParentheses || !hasDigitInside)
                        {
                            invalidParentheses = true;
                            break;
                        }

                        insideParentheses = false;
                    }
                    else if (insideParentheses &&
                             character >= '0' && character <= '9')
                    {
                        hasDigitInside = true;
                    }
                }

                if (invalidParentheses || insideParentheses)
                {
                    yield return new ValidationResult(
                        "Please check the parentheses in your phone number.",
                        new[] { nameof(Phone) });
                }
            }
        }

        if (DepartureDate == default)
        {
            yield return new ValidationResult(
                "Please enter a valid departure date.",
                new[] { nameof(DepartureDate) });
        }

        if (ReturnDate.HasValue &&
            ReturnDate.Value.Date < DepartureDate.Date)
        {
            yield return new ValidationResult(
                "Return date cannot be before departure date.",
                new[] { nameof(ReturnDate) });
        }

        if (!string.IsNullOrEmpty(Message) && Message.Length <= 4000)
        {
            foreach (char character in Message)
            {
                if (char.IsControl(character) &&
                    character != '\r' &&
                    character != '\n' &&
                    character != '\t')
                {
                    yield return new ValidationResult(
                        "Message contains unsupported characters.",
                        new[] { nameof(Message) });

                    break;
                }
            }

            // Reject SQL/XSS query payloads in message without blocking normal text.
            if (Regex.IsMatch(
                    Message,
                    @"(\b(SELECT\s+\*|SELECT\s+.+\s+FROM|INSERT\s+INTO|UPDATE\s+.+\s+SET|DELETE\s+FROM|DROP\s+(TABLE|DATABASE)|ALTER\s+TABLE|TRUNCATE\s+TABLE|UNION(\s+ALL)?\s+SELECT|EXEC(UTE)?\s+)\b|(\bOR\b\s+['""]?\d+['""]?\s*=\s*['""]?\d+)|<\/?script\b|javascript:|on\w+\s*=)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100)))
            {
                yield return new ValidationResult(
                    "Message contains unsupported script or query text.",
                    new[] { nameof(Message) });
            }
        }
    }
}