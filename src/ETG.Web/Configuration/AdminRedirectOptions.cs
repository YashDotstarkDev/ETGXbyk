namespace ETG.Web.Configuration;

/// <summary>
/// Configuration options for restricting Kentico administration access to a dedicated domain.
/// </summary>
public sealed class AdminRedirectOptions
{
    public const string SectionName = "AdminRedirectOptions";

    public string RedirectDomain { get; set; } = string.Empty;
}
