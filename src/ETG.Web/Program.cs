using ETG.Web.Features.Enquire;
using ETG.Web.Infrastructure;
using Kentico.Membership;
using MediatR;
using Kentico.Web.Mvc;
using Kentico.Xperience.Zapier;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.Rewrite;
using System.IO.Compression;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using XperienceCommunity.Redirects;

var builder = WebApplication.CreateBuilder(args);

var env = builder.Environment;
var config = builder.Configuration;

builder.Services
    .AddAppXperience(config, env)
    .AddAppMvc(env)
     .AddApp(config, env)
    .AddAuthentication();

// Multi-Factor Authentication (2FA / TOTP) & Security Options for Xperience administration
builder.Services.Configure<AdminIdentityOptions>(options =>
{
    options.AuthenticationOptions.MultiFactorAuthenticationOptions.Enabled = true;
    options.AuthenticationOptions.MultiFactorAuthenticationOptions.ApplicationName = "Entire Travel Group";
    options.EmailOptions.LinkExpiration = TimeSpan.FromHours(24);
});

builder.Services.AddKenticoZapier();

builder.Services.Configure<RouteOptions>(options =>
{
    options.LowercaseUrls = true;
    options.LowercaseQueryStrings = false;
});

builder.Services
    .AddControllersWithViews();

builder.Services.Configure<BrotliCompressionProviderOptions>(o =>
    o.Level = CompressionLevel.Fastest);

builder.Services.Configure<GzipCompressionProviderOptions>(o =>
    o.Level = CompressionLevel.Fastest);

builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<BrotliCompressionProvider>();
    o.Providers.Add<GzipCompressionProvider>();
    o.MimeTypes = ResponseCompressionDefaults.MimeTypes
        .Concat(new[] { "image/svg+xml" })
        .Distinct();
});

builder.Services.AddContactsImport();
builder.Services.AddXperienceCommunityRedirects();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Too many requests. Please try again in a minute."
        }, cancellationToken);
    };

    options.AddPolicy("FormSubmission", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: clientIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            });
    });
});

var app = builder.Build();

app
    .InitKentico()
    .UseForwardedHeaders()
    .UseRewriter(new RewriteOptions()
        .Add(new AdminDomainRedirectRule()))
    .IfDevelopment(env, b => b.UseDeveloperExceptionPage())
    .IfNotDevelopment(env, b => b.UseExceptionHandler("/error/500"))
    .UseResponseCompression()
    .UseStaticFiles()
    .UseKentico()
    .UseMiddleware<QueryStringRedirectMiddleware>()
    .UseMiddleware<CommunityRedirectMiddleware>()
    .UseRewriter(new RewriteOptions()
        .Add(new RedirectToLowercaseRule())
        .Add(new RemoveTrailingSlashRule()))
    .UseCors()
    .UseCookiePolicy()
    .UseAuthentication()
    .UseXperienceCommunityRedirects()
    //.UseMiddleware<EnquireUrlRewriteMiddleware>()
    .UseRateLimiter()
    .UseRequestLocalization()
    .UseStatusCodePagesWithReExecute("/error/{0}")
    .IfNotDevelopment(env, b => b.UseHsts())
    .UseAuthorization()
    .UseKenticoRoutes(app)
    .UseAppRoutes()
    .UseContactsImport()
    .Use(async (context, next) =>
        {
            var settings = await context.RequestServices
                .GetRequiredService<IMediator>()
                .Send(new WebsiteSettingsQuery(), context.RequestAborted);

            if (!settings.GlobalContent.WebsiteGlobalContentEnableIndexing)
            {
                context.Response.Headers["X-Robots-Tag"] =
                    "noindex, nofollow, noarchive";
            }

            await next();
        });

// Apple Pay merchant domain association verification endpoint
app.MapGet("/.well-known/apple-developer-merchantid-domain-association", async (HttpContext context) =>
{
    var filePath = Path.Combine(app.Environment.WebRootPath, ".well-known", "apple-developer-merchantid-domain-association");
    if (File.Exists(filePath))
    {
        context.Response.ContentType = "text/plain";
        await context.Response.SendFileAsync(filePath);
    }
    else
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
    }
});
app.Run();
