using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SelectPdf;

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
            "Starting PDF generation with SelectPdf. BaseUrl: {BaseUrl}",
            baseUrl);

        if (string.IsNullOrWhiteSpace(_settings.LicenseKey))
        {
            throw new InvalidOperationException(
                "SelectPdf license key is missing. Configure Pdf:LicenseKey.");
        }

        GlobalProperties.LicenseKey = _settings.LicenseKey;

        var converter = new HtmlToPdf();

        // Match K13 ETG.PDF\PDFGenerator.cs options.
        converter.Options.JavaScriptEnabled = true;
        converter.Options.ExternalLinksEnabled = true;
        converter.Options.DisplayCutText = true;
        converter.Options.DisplayFooter = false;
        converter.Options.DisplayHeader = false;
        converter.Options.DrawBackground = true;
        converter.Options.InternalLinksEnabled = true;
        converter.Options.EmbedFonts = true;
        converter.Options.KeepImagesTogether = true;
        converter.Options.JpegCompressionEnabled = true;
        converter.Options.KeepTextsTogether = true;
        converter.Options.PageBreaksEnhancedAlgorithm = true;
        converter.Options.MarginTop = _settings.MarginTop;
        converter.Options.MarginBottom = _settings.MarginBottom;
        converter.Options.MarginLeft = _settings.MarginLeft;
        converter.Options.MarginRight = _settings.MarginRight;
        converter.Options.MinPageLoadTime = _settings.MinPageLoadTime > 0 ? _settings.MinPageLoadTime : 3;
        converter.Options.MaxPageLoadTime = 60;

        cancellationToken.ThrowIfCancellationRequested();

        PdfDocument? doc = null;
        var stream = new MemoryStream();

        try
        {
            doc = converter.ConvertHtmlString(html, baseUrl);

            doc.Save(stream);
            stream.Position = 0;

            _logger.LogInformation(
                "PDF generated successfully with SelectPdf. Pages: {Pages}, Size: {Size} bytes",
                doc.Pages.Count,
                stream.Length);

            return stream;
        }
        catch (OperationCanceledException)
        {
            stream.Dispose();

            _logger.LogWarning(
                "PDF generation cancelled.");

            throw;
        }
        catch (Exception ex)
        {
            stream.Dispose();

            _logger.LogError(
                ex,
                "Error generating PDF from HTML with SelectPdf. BaseUrl: {BaseUrl}",
                baseUrl);

            throw;
        }
        finally
        {
            doc?.Close();
        }
    }
}

/*
// Legacy ABCpdf implementation commented out for reference / rollback.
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
            doc.HtmlOptions.BaseURI = baseUrl;

            doc.HtmlOptions.Timeout = Math.Max(
                _settings.MinPageLoadTime * 1000,
                90000);

            doc.HtmlOptions.AddLinks = true;
            doc.HtmlOptions.UseScript = false;
            doc.HtmlOptions.UseVideo = false;
            doc.HtmlOptions.AddMovies = false;
            doc.HtmlOptions.IgnoreCertificateErrors = true;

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
*/
