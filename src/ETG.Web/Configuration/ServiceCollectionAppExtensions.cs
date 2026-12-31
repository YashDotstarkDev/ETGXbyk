using ETG.Admin.Features.ETGBooking.ImportBookingPrices;
using ETG.Core;
using ETG.Core.Operations;
using ETG.Web;
using ETG.Web.Components.PageBuilder.Widgets.Heading;
using ETG.Web.Components.ViewComponents.Shared;
using ETG.Web.Configuration;
using ETG.Web.Features.Brochures;
using ETG.Web.Features.Enquire;
using ETG.Web.Features.Errors;
using ETG.Web.Features.SEO;
using ETG.Web.Infrastructure;
using ETG.Web.Rendering;
using ETG.Web.Services.Email;
using ETG.Web.Services.Storage;
using ETG.Web.Services;
using ETG.Web.Services.Tour;
using ETG.Web.Services.Unsubscribe;
using ETG.Web.Services.Utm;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using Sidio.Sitemap.AspNetCore;
using Sidio.Sitemap.Core.Services;
using Slugify;
using CMS.EmailEngine;
using ETG.Web.Features.TourPackage;
using ETG.Core.Operations.UrlRedirects;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceCollectionAppExtensions
{
    public static IServiceCollection AddApp(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env) =>
    services
        .AddSEO()
        .AddRendering()
        .AddOperations(config)
        .AddInfrastructure(config)
        .AddTransient<IStartupFilter, PdfInlineStartupFilter>()
        .AddTransient<IStartupFilter, EnquireUrlRewriteStartupFilter>()
        .AddGoogleReviews()
        .AddCurrency(config)
        .AddScoped<IShareLinksService, ShareLinksService>()
        .AddScoped<ITourSummaryService, TourSummaryService>()
        .AddScoped<ITourPricingService, TourPricingService>()
        .AddScoped<IUtmService, UtmService>()
        .AddScoped<IBlobStorageService, AzureBlobStorageService>()
        .AddAzureBlobStorage(config, env)
        .AddScoped<IFormEmailService, FormEmailService>()
        .AddScoped<IDestinationNotificationEmailService, DestinationNotificationEmailService>()
        .AddTransient<IStartupFilter, DestinationNotificationEmailStartupFilter>()
        .DecorateEmailServiceForDestinationOverride()
        .AddScoped<IFormAutoresponderConfigurationService, FormAutoresponderConfigurationService>()
        .AddScoped<ContactTagService>()
        .AddScoped<ETG.Web.Automation.EnquiryAutomationService>()
        .AddScoped<ETG.Web.Automation.FormAutomationService>()
        .AddScoped<ETG.Web.Services.Payment.ITravelPayService, ETG.Web.Services.Payment.TravelPayService>()
        .AddScoped<UnsubscribeRedirectService>()
        .AddScoped<IWebsiteLayoutAccessor, WebsiteLayoutAccessor>()        
        .AddScoped<ITourSlugLookup, TourSlugLookup>()
        .AddTransient<IStartupFilter, LegacyTourRedirectStartupFilter>()
        .AddTransient<IStartupFilter, CustomUrlRedirectStartupFilter>()
        .AddMemoryCache()
        .AddTransient<UnpublishedTourRedirectMiddleware>()
        .AddTransient<IStartupFilter, UnpublishedTourRedirectStartupFilter>()
        .Configure<EmailQueueOptions>(options =>{options.ArchiveDuration = 30; options.BatchSize = 100;options.LoadInterval = 60000;});

    private static IServiceCollection DecorateEmailServiceForDestinationOverride(this IServiceCollection services)
    {
        var descriptor = services.LastOrDefault(d => d.ServiceType == typeof(IEmailService));
        if (descriptor is null)
        {
            return services;
        }

        services.Remove(descriptor);

        services.Add(new ServiceDescriptor(
            typeof(IEmailService),
            sp =>
            {
                var inner = descriptor.ImplementationInstance as IEmailService
                    ?? (descriptor.ImplementationFactory is not null
                        ? (IEmailService)descriptor.ImplementationFactory(sp)
                        : (IEmailService)ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType!));

                return new DestinationNotificationEmailServiceDecorator(
                    inner,
                    sp.GetRequiredService<ILogger<DestinationNotificationEmailServiceDecorator>>());
            },
            descriptor.Lifetime));

        return services;
    }

    private static IServiceCollection AddOperations(this IServiceCollection services, IConfiguration config) =>
        services
            .AddSingleton<ICacheDependencyKeysBuilder, CacheDependencyKeysBuilder>()
            .Configure<DefaultQueryCacheSettings>(settings =>
            {
                var section = config.GetSection("Cache:Query");

                settings.CacheItemDuration = TimeSpan.FromMinutes(section.GetValue<int>("CacheItemDuration"));
                settings.IsEnabled = section.GetValue<bool>("IsEnabled");
                settings.IsSlidingExpiration = section.GetValue<bool>("IsSlidingExpiration");
            })
            .AddMediatR(cfg => cfg
                .RegisterServicesFromAssembly(typeof(ServiceCollectionAppExtensions).Assembly)
                .RegisterServicesFromAssembly(typeof(GetActiveUrlRedirectsQuery).Assembly) // <-- ADD THIS LINE
                .AddOpenBehavior(typeof(CommandHandlerLogDecorator<,>))
                .AddOpenBehavior(typeof(QueryCachingPipelineBehavior<,>)))
            .AddTransient<WebPageCommandTools>()
            .AddTransient<IContentQueryExecutionOptionsCreator, DefaultContentQueryExecutionOptionsCreator>()
            .AddTransient<WebPageQueryTools>()
            .AddTransient<ContentItemQueryTools>()
            .AddTransient<DataItemCommandTools>()
            .AddTransient<DataItemQueryTools>()
            .AddTransient<IQueryCacheKeysCreator<PageNotFoundQuery, PageNotFoundViewModel>, PageNotFoundQueryHandler>()
            .AddTransient<IQueryCacheSettingsCustomizer<PageNotFoundQuery, PageNotFoundViewModel>, PageNotFoundQueryHandler>()
            .AddTransient<
                IQueryCacheKeysCreator<GetActiveUrlRedirectsQuery, IReadOnlyDictionary<string, UrlRedirectRule>>,
                GetActiveUrlRedirectsQueryHandler>()
            .AddTransient<
                IQueryCacheSettingsCustomizer<GetActiveUrlRedirectsQuery, IReadOnlyDictionary<string, UrlRedirectRule>>,
                GetActiveUrlRedirectsQueryHandler>()
            .AddScoped<BookingPriceImportService>()
            .AddUnsubscribe(config);

    private static IServiceCollection AddRendering(this IServiceCollection services) =>
        services
            .AddSingleton<ISlugHelper>(_ => new SlugHelper(new SlugHelperConfiguration()))
            .AddScoped<IHeadingContext, HeadingContext>()
            .AddScoped<ViewService>()
            .AddScoped<IPageBuilderContext, PageBuilderContext>();

    private static IServiceCollection AddSEO(this IServiceCollection services) =>
        services
            .AddScoped<WebPageMetaService>()
            .AddTransient<SitemapRetriever>()
            .AddDefaultSitemapServices<HttpContextBaseUrlProvider>();

    private static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var imgixSection = config.GetSection(ImgixOptions.SectionName);
        services.Configure<ImgixOptions>(imgixSection);

        var imgixOptions = imgixSection.Get<ImgixOptions>() ?? new ImgixOptions();
        ImgixExtensions.Initialize(imgixOptions);

        services.AddHttpClient(CaptchaValidator.HTTP_CLIENT_NAME, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        return services
            .AddScoped<CaptchaValidator>()
            .AddScoped<IContainerExpiryService, ContainerExpiryService>()
            .Configure<ReCaptchaSettings>(config.GetSection("ReCaptcha"))
            .Configure<AdminRedirectOptions>(config.GetSection(AdminRedirectOptions.SectionName));
    }

    private static IServiceCollection AddUnsubscribe(
this IServiceCollection services,
IConfiguration config)
    {
        services.AddScoped<
            IUnsubscribeReasonService,
            UnsubscribeReasonService>();

        services.AddScoped<
            IContactUnsubscribeService,
            ContactUnsubscribeService>();

        services.AddScoped<UnsubscribeLinkService>();

        return services;
    }
}
