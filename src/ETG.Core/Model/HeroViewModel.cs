namespace ETG.Core.Models;

public record HeroGalleryImageItem(string ImageUrl, string? AltText = "", string? Caption = "", string? HeroImageAccreditation = "");

public class HeroViewModel
{
    public string HeroImageUrl { get; init; } = "";
    public string HeroImageAltText { get; init; } = "";

    public IReadOnlyList<HeroGalleryImageItem> GalleryImages { get; init; } = [];

    public string Heading { get; init; } = "";
    public string? HeadingText { get; init; }
    public string? HeroCaption { get; init; }
    public string? HeroAccreditation { get; init; }
    public string? HeroContactUsPath { get; init; }
    public string? HeroPhone { get; init; }
    public string? HeroForegroundImageUrl { get; init; }
    public string? HeroImageAccreditation { get; init; }
    public bool? DisableOverlay { get; init; }
    public string HeroOverlayBrightness { get; init; } = "50";
    public bool UseNewHero { get; init; }
    public bool HideShareButton { get; init; }
    public string? HeroIconSvg { get; init; }

    public string? HeroCtaBtnText { get; init; }

    public string? HeroCtaBtnUrl { get; init; }

    public string JsonSchema { get; set; } = string.Empty;
}