using CMS.ContentSynchronization;
using CMS.EmailEngine;
using Etg;
using ETG;
using ETG.Core.Content;
using ETG.Core.Content.Pages;
using ETG.Web.Components.PageBuilder.Sections.Grid;
using ETG.Web.Features.TourPackage.Pdf;
using ETG.Web.Features.Search;
using ETG.Web.Features.Search.Services;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.EmailBuilder.Web.Mvc;
using Kentico.OnlineMarketing.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Web.Mvc;
using Kentico.Xperience.Algolia;
using Microsoft.Extensions.Options;
using System.Net.Mime;
using System.Text;
using Kentico.Activities.Web.Mvc;

namespace Microsoft.Extensions.DependencyInjection;

using ContainerContent = ETG.Core.Content.Container;
using DefaultContent = ETG.Core.Content.Default;

public static class ServiceCollectionXperienceExtensions
{
    public static IServiceCollection AddAppXperience(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env) =>
        services
            .AddKentico(features =>
            {
                features.UsePageBuilder(new PageBuilderOptions
                {
                    DefaultSectionIdentifier = GridSection.IDENTIFIER,
                    RegisterDefaultSection = true,
                    ContentTypeNames =
                    [
                        Homepage.CONTENT_TYPE_NAME,
                        Destination.CONTENT_TYPE_NAME,
                        Container.CONTENT_TYPE_NAME,
                        Incentive.CONTENT_TYPE_NAME,
                        AgentPortalMainPage.CONTENT_TYPE_NAME,
                        IncentiveFolder.CONTENT_TYPE_NAME,
                        Article.CONTENT_TYPE_NAME,
                        Experience.CONTENT_TYPE_NAME,
                        TravelTypeLanding.CONTENT_TYPE_NAME,
                        TravelTypeDetail.CONTENT_TYPE_NAME,
                        Page.CONTENT_TYPE_NAME,
                        CareerRole.CONTENT_TYPE_NAME,
                        Tour.CONTENT_TYPE_NAME,
                        PaymentPage.CONTENT_TYPE_NAME,
                        DefaultContent.CONTENT_TYPE_NAME
                    ]
                });

                features.UseEmailBuilder();
                features.UseEmailMarketing();
                features.UseEmailStatisticsLogging();

                features.UseActivityTracking();

                features.UseWebPageRouting();
            })

            .Configure<EmailBuilderOptions>(options =>
            {
                options.AllowedEmailContentTypeNames =
                [
                    EmailTemplate.CONTENT_TYPE_NAME
                ];

                options.RegisterDefaultSection = true;
            })
            .AddKenticoAlgolia(b =>
            {
                b.RegisterStrategy<ArticleIndexingStrategy>("ArticleIndexingStrategy");
                b.RegisterStrategy<TourIndexingStrategy>("TourIndexingStrategy");
            }, config)
            .AddScoped<IAlgoliaSyncService, AlgoliaSyncService>()

            .AddKenticoTagManager(config)
            .AddXperienceChannelSmtp("ETGEmails", options =>
            {
                var smtpConfig = config.GetSection("SmtpOptions");

                options.Server = new SmtpServer
                {
                    Host = smtpConfig["Server:Host"],
                    Port = smtpConfig.GetValue<int>("Server:Port"),
                    UserName = smtpConfig["Server:UserName"],
                    Password = smtpConfig["Server:Password"]
                };

                options.Encoding = Encoding.UTF8;
                options.TransferEncoding = TransferEncoding.QuotedPrintable;
            })
            .AddXperienceSystemSmtp(options =>
            {
                var smtpConfig = config.GetSection("SmtpOptions");

                options.Server = new SmtpServer
                {
                    Host = smtpConfig["Server:Host"],
                    Port = smtpConfig.GetValue<int>("Server:Port"),
                    UserName = smtpConfig["Server:UserName"],
                    Password = smtpConfig["Server:Password"]
                };

                options.Encoding = Encoding.UTF8;
                options.TransferEncoding = TransferEncoding.QuotedPrintable;
            })
            .Configure<SystemEmailOptions>(config.GetSection("SystemEmailOptions"))
            .AddHttpContextAccessor()
            .Configure<PdfSettings>(
                config.GetSection(PdfSettings.SectionName))
            .AddScoped<IPDFGenerator, PDFGenerator>()
            .AddScoped<ITourPdfProvider, TourPdfProvider>()
            .AddAppContentSync(config);

    private static IServiceCollection AddAppContentSync(this IServiceCollection services, IConfiguration config)
    {
        var section = config.GetSection("ContentSync");
        var role = section["Role"]?.Trim();

        if (string.IsNullOrWhiteSpace(role))
        {
            return services;
        }

        var secret = section["Secret"];

        if (role.Equals("Source", StringComparison.OrdinalIgnoreCase))
        {
            var validatedSecret = ValidateContentSyncSecret(secret);
            var targetUrl = ValidateContentSyncTargetUrl(section["TargetUrl"]?.Trim());

            services.Configure<ContentSynchronizationOptions>(options =>
            {
                options.Source.Enabled = true;
                options.Source.Secret = validatedSecret;
                options.Source.TargetUrl = targetUrl;
            });

            return services;
        }

        if (role.Equals("Target", StringComparison.OrdinalIgnoreCase))
        {
            var validatedSecret = ValidateContentSyncSecret(secret);

            services.Configure<ContentSynchronizationOptions>(options =>
            {
                options.Target.Enabled = true;
                options.Target.Secret = validatedSecret;
            });

            return services;
        }

        throw new InvalidOperationException(
            $"Invalid ContentSync:Role '{role}'. Expected 'Source', 'Target', or empty.");
    }

    private static string ValidateContentSyncSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
        {
            throw new InvalidOperationException(
                "ContentSync:Secret must be at least 32 characters when ContentSync:Role is configured.");
        }

        return secret;
    }

    private static string ValidateContentSyncTargetUrl(string? targetUrl)
    {
        if (string.IsNullOrWhiteSpace(targetUrl) ||
            !Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException(
                "ContentSync:TargetUrl must be an absolute HTTPS URL without a query string or fragment when ContentSync:Role is 'Source'.");
        }

        return targetUrl;
    }
}
