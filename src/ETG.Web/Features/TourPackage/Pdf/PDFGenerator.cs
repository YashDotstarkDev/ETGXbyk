
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebSupergoo.ABCpdf12;

namespace ETG.Web.Features.TourPackage.Pdf;

public sealed class PDFGenerator : IPDFGenerator
{
    private readonly PdfSettings _settings;
    private readonly ILogger<PDFGenerator> _logger;

    public PDFGenerator(
        IOptions<PdfSettings> options,
        ILogger<PDFGenerator> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _settings = options.Value ?? new PdfSettings();
        _logger = logger;
    }

    public Task<MemoryStream> GeneratePdfFromHtmlAsync(
        string html,
        string baseUrl,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            throw new ArgumentException(
                "HTML cannot be empty.",
                nameof(html));
        }

        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new ArgumentException(
                "Base URL cannot be empty.",
                nameof(baseUrl));
        }

        return Task.Run(
            () => GenerateInternal(html, baseUrl, cancellationToken),
            cancellationToken);
    }

    private MemoryStream GenerateInternal(
        string html,
        string baseUrl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogInformation(
            "Starting PDF generation. BaseUrl: {BaseUrl}",
            baseUrl);

        if (string.IsNullOrWhiteSpace(_settings.LicenseKey))
        {
            throw new InvalidOperationException(
                "ABCpdf license key is missing. Configure Pdf:LicenseKey.");
        }

        // Install a valid ABCpdf license before PDF generation.
        XSettings.InstallLicense(_settings.LicenseKey);

        Doc doc = new();
        MemoryStream? stream = null;

        try
        {
            // Configure document page size and margins.
            doc.MediaBox.String = "A4";
            doc.Rect.String = doc.MediaBox.String;
            doc.Rect.Inset(
                _settings.MarginLeft,
                _settings.MarginTop);

            // Configure HTML rendering.
            doc.HtmlOptions.Engine = EngineType.Chrome86;
            doc.HtmlOptions.Media = MediaType.Print;
            doc.HtmlOptions.BrowserWidth = 1200;

            doc.HtmlOptions.Timeout = Math.Max(
                _settings.MinPageLoadTime * 1000,
                20000);

            doc.HtmlOptions.AddLinks = true;

            cancellationToken.ThrowIfCancellationRequested();

            // Render HTML into the first PDF page.
            int pageId = doc.AddImageHtml(
                html,
                true,
                0,
                true);

            // Continue rendering remaining HTML content.
            while (doc.Chainable(pageId))
            {
                cancellationToken.ThrowIfCancellationRequested();

                doc.Page = doc.AddPage();
                doc.Rect.String = doc.MediaBox.String;

                doc.Rect.Inset(
                    _settings.MarginLeft,
                    _settings.MarginTop);

                pageId = doc.AddImageToChain(pageId);
            }

            // Flatten generated pages.
            for (int i = 1; i <= doc.PageCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                doc.PageNumber = i;
                doc.Flatten();
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Save generated PDF into memory.
            stream = new MemoryStream();

            doc.Save(stream);
            stream.Position = 0;

            _logger.LogInformation(
                "PDF generated successfully. Pages: {Pages}, Size: {Size} bytes",
                doc.PageCount,
                stream.Length);

            return stream;
        }
        catch (OperationCanceledException)
        {
            stream?.Dispose();

            _logger.LogWarning(
                "PDF generation cancelled.");

            throw;
        }
        catch (Exception ex)
        {
            stream?.Dispose();

            _logger.LogError(
                ex,
                "Error generating PDF from HTML. BaseUrl: {BaseUrl}",
                baseUrl);

            throw;
        }
        finally
        {
            // Release ABCpdf document resources.
            doc.Clear();
        }
    }
}
