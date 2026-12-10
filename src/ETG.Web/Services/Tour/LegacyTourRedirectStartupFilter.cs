namespace ETG.Web.Services.Tour;

public class LegacyTourRedirectStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.UseMiddleware<LegacyTourRedirectMiddleware>();
            next(app);
        };
}