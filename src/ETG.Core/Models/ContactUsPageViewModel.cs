using ETG.Core.Content;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace ETG.Core.Models;

public sealed class ContactUsPageViewModel
{
    public Page Page { get; set; } = default!;

    public ContactUsFormViewModel Form { get; set; } = new();
}

public sealed class ContactUsFormViewModel : IValidatableObject
{
    [Required(ErrorMessage = "Please enter your first name.")]
    [StringLength(100, ErrorMessage = "First name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "First name can contain only letters, spaces, apostrophes and hyphens.")]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter your last name.")]
    [StringLength(100, ErrorMessage = "Last name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "Last name can contain only letters, spaces, apostrophes and hyphens.")]
    public string LastName { get; set; } = string.Empty;

    [StringLength(
        254,
        ErrorMessage = "Email cannot exceed 254 characters.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [RegularExpression(
        @"\A[^\s@\p{C}]+@[^\s@\p{C}]+\z",
        ErrorMessage = "Email cannot contain whitespace or control characters.")]
    public string? Email { get; set; } = string.Empty;

    [StringLength(40, ErrorMessage = "Phone number formatting is too long.")]
    [RegularExpression(
        @"^\+?[0-9]+(?:[ -]?[0-9]+|\([0-9]+\)|[ -]\([0-9]+\))*$",
        ErrorMessage = "Please enter a valid phone format, such as +61 412 345 678.")]
    public string? Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please select a preferred contact method.")]
    [RegularExpression(
        @"^(Email|Phone)$",
        ErrorMessage = "Please select Email or Phone.")]
    public string PreferredContactType { get; set; } = "Email";

    [StringLength(4000, ErrorMessage = "Message cannot exceed 4,000 characters.")]
    public string? Message { get; set; } = string.Empty;

    public bool SubscribeToNewsletter { get; set; }

    // K13 honeypot field
    public string? Friend { get; set; } = string.Empty;

    public string ErrorMessage { get; set; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (!string.IsNullOrEmpty(Friend))
        {
            yield return new ValidationResult(
                "Unable to submit this form.",
                new[] { nameof(Friend) });
        }

        if (PreferredContactType == "Email" &&
            string.IsNullOrWhiteSpace(Email))
        {
            yield return new ValidationResult(
                "Please enter your email address.",
                new[] { nameof(Email) });
        }

        if (PreferredContactType == "Phone" &&
            string.IsNullOrWhiteSpace(Phone))
        {
            yield return new ValidationResult(
                "Please enter your phone number.",
                new[] { nameof(Phone) });
        }

        if (!string.IsNullOrEmpty(Phone) && Phone.Length <= 40)
        {
            int digitCount = 0;
            char firstDigit = '\0';
            bool allDigitsSame = true;

            foreach (char character in Phone)
            {
                if (character >= '0' && character <= '9')
                {
                    if (digitCount == 0)
                    {
                        firstDigit = character;
                    }
                    else if (character != firstDigit)
                    {
                        allDigitsSame = false;
                    }

                    digitCount++;
                }
            }

            if (digitCount == 0 || digitCount > 15)
            {
                yield return new ValidationResult(
                    "Please enter a valid phone number.",
                    new[] { nameof(Phone) });
            }
            else if (digitCount > 1 && allDigitsSame)
            {
                yield return new ValidationResult(
                    "Please enter a valid phone number.",
                    new[] { nameof(Phone) });
            }

            if (Phone.StartsWith("+", StringComparison.Ordinal) &&
                firstDigit == '0')
            {
                yield return new ValidationResult(
                    "An international country code cannot start with zero.",
                    new[] { nameof(Phone) });
            }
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