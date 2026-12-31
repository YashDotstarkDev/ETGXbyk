using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.RegularExpressions;

namespace ETG.Core.Models.Payment;

public class CreatePaymentRequest : IValidatableObject
{
    [Required(ErrorMessage = "First name is required.")]
    [StringLength(100, ErrorMessage = "First name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "First name can contain only letters, spaces, apostrophes and hyphens.")]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Last name is required.")]
    [StringLength(100, ErrorMessage = "Last name cannot exceed 100 characters.")]
    [RegularExpression(
        @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$",
        ErrorMessage = "Last name can contain only letters, spaces, apostrophes and hyphens.")]
    public string LastName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email address is required.")]
    [StringLength(254, ErrorMessage = "Email cannot exceed 254 characters.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [RegularExpression(
        @"^[A-Za-z0-9._+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$",
        ErrorMessage = "Please enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone number is required.")]
    [StringLength(40, ErrorMessage = "Phone number formatting is too long.")]
    [RegularExpression(
        @"^\+?[0-9 ()-]+$",
        ErrorMessage = "Please enter a valid phone number.")]
    public string Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Invoice booking reference is required.")]
    [StringLength(100, ErrorMessage = "Invoice booking reference cannot exceed 100 characters.")]
    public string InvoiceReference { get; set; } = string.Empty;

    [Range(0.01, double.MaxValue, ErrorMessage = "Payment amount must be greater than zero.")]
    public double Amount { get; set; }

    public string? RecaptchaToken { get; set; }

    [Range(typeof(bool), "true", "true", ErrorMessage = "Please agree to the Terms & Conditions and Payment Conditions to proceed.")]
    public bool AcceptTerms { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(FirstName) && FirstName.Contains("http", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult("Please enter a valid first name.", new[] { nameof(FirstName) });
        }

        if (!string.IsNullOrWhiteSpace(LastName) && LastName.Contains("http", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult("Please enter a valid last name.", new[] { nameof(LastName) });
        }

        if (!string.IsNullOrWhiteSpace(FirstName) &&
            !string.IsNullOrWhiteSpace(LastName) &&
            string.Equals(FirstName.Trim(), LastName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult("First and last name cannot be the same.", new[] { nameof(LastName) });
        }

        if (!string.IsNullOrWhiteSpace(Phone))
        {
            string phone = Phone.Trim();
            string digits = Regex.Replace(phone, @"[^0-9]", string.Empty, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

            if (digits.Length < 8 || digits.Length > 15 || (digits.Length > 1 && digits.All(d => d == digits[0])))
            {
                yield return new ValidationResult("Please enter a valid phone number.", new[] { nameof(Phone) });
            }
            else
            {
                bool insideParentheses = false;
                bool hasDigitInside = false;
                bool invalidParentheses = false;

                foreach (char ch in phone)
                {
                    if (ch == '(')
                    {
                        if (insideParentheses) { invalidParentheses = true; break; }
                        insideParentheses = true;
                        hasDigitInside = false;
                    }
                    else if (ch == ')')
                    {
                        if (!insideParentheses || !hasDigitInside) { invalidParentheses = true; break; }
                        insideParentheses = false;
                    }
                    else if (insideParentheses && ch >= '0' && ch <= '9')
                    {
                        hasDigitInside = true;
                    }
                }

                if (invalidParentheses || insideParentheses)
                {
                    yield return new ValidationResult("Please enter a valid phone number.", new[] { nameof(Phone) });
                }
            }
        }

        // Reject SQL/XSS query payloads in invoice reference without blocking normal references.
        if (!string.IsNullOrWhiteSpace(InvoiceReference) &&
            (InvoiceReference.Any(c => char.IsControl(c)) ||
             Regex.IsMatch(
                 InvoiceReference,
                 @"(\b(SELECT\s+\*|SELECT\s+.+\s+FROM|INSERT\s+INTO|UPDATE\s+.+\s+SET|DELETE\s+FROM|DROP\s+(TABLE|DATABASE)|ALTER\s+TABLE|TRUNCATE\s+TABLE|UNION(\s+ALL)?\s+SELECT|EXEC(UTE)?\s+)\b|(\bOR\b\s+['""]?\d+['""]?\s*=\s*['""]?\d+)|<\/?script\b|javascript:|on\w+\s*=)",
                 RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                 TimeSpan.FromMilliseconds(100))))
        {
            yield return new ValidationResult("Please enter a valid invoice booking reference.", new[] { nameof(InvoiceReference) });
        }
    }
}

public class CreatePaymentResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int PaymentId { get; set; }
    public TravelPayClientParameters? TravelPay { get; set; }
}

public class TravelPayClientParameters
{
    public string ApiUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public string MerchantCode { get; set; } = string.Empty;
    public string CustomerReference { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public double PaymentAmount { get; set; }
    public int OrderId { get; set; }
    public string Timestamp { get; set; } = string.Empty;
    public int Mode { get; set; }
    public string RedirectUrl { get; set; } = string.Empty;
}

public class TravelPayCallbackResult
{
    public int PaymentStatus { get; set; }
    public string PaymentStatusString { get; set; } = string.Empty;
    public string PaymentReference { get; set; } = string.Empty;
    public double BaseAmount { get; set; }
    public double CustomerFee { get; set; }
    public double FundsToMerchant { get; set; }
    public double ProcessedAmount { get; set; }
    public string CardNo { get; set; } = string.Empty;
    public string CardType { get; set; } = string.Empty;
    public string FailureCode { get; set; } = string.Empty;
    public string FailureReason { get; set; } = string.Empty;
}

public class TravelPayVerificationResult
{
    public bool IsSuccess { get; set; }
    public bool IsApproved { get; set; }
    public bool IsInvalidRequest { get; set; }
    public string PaymentReference { get; set; } = string.Empty;
    public string MerchantUniquePaymentId { get; set; } = string.Empty;
    public double Amount { get; set; }
    public string Currency { get; set; } = "AUD";
    public int PaymentStatus { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
    public string FailureReason { get; set; } = string.Empty;
    public string? CardMasked { get; set; }
    public string? CardType { get; set; }
    public string? RawPayload { get; set; }
}
