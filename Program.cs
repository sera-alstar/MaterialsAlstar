using HUB.Core.Services;
using HUB.Modules.Materials;

var builder = WebApplication.CreateBuilder(args);

// Ensure HUB.Modules.Materials assembly is loaded for DynamicModuleDiscovery
_ = typeof(MaterialsModule).Assembly;

builder.Services.AddAuthentication(MaterialsAlstar.Services.PersonaForbidAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, MaterialsAlstar.Services.PersonaForbidAuthenticationHandler>(
        MaterialsAlstar.Services.PersonaForbidAuthenticationHandler.SchemeName,
        _ => { });

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});

builder.Services
    .AddControllersWithViews()
    .DiscoverAndRegisterModules(builder.Services, builder.Configuration);

var app = builder.Build();

var configuredPathBase = builder.Configuration["PathBase"];
if (!string.IsNullOrWhiteSpace(configuredPathBase))
{
    app.UsePathBase(configuredPathBase.TrimEnd('/'));
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

// Backward-compatible rewrite for any ?handler=<Action> query URLs targeting controllers
var queryRewriteRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "/ReportingDashboard",
    "/PipelineBreakdown",
    "/Materials",
    "/OrderingDashboard",
    "/OrderingLog",
    "/ReceivingLog",
    "/AuditLog",
    "/ErrorLog",
    "/InventoryLog",
    "/KittingLog",
    "/Shipping",
    "/DeveloperDatabase",
    "/DataStudio"
};

// Routes gated strictly to Materials & Logistics module access (Data Studio lives at AlstarHUB global level)
var materialsModuleRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "/ReportingDashboard",
    "/PipelineBreakdown",
    "/Materials",
    "/OrderingDashboard",
    "/OrderingLog",
    "/ReceivingLog",
    "/AuditLog",
    "/ErrorLog",
    "/InventoryLog",
    "/KittingLog",
    "/Shipping"
};

app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.TrimEnd('/');
    if (!string.IsNullOrEmpty(path) &&
        queryRewriteRoots.Contains(path) &&
        context.Request.Query.TryGetValue("handler", out var handlerValues))
    {
        var handler = handlerValues.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(handler))
        {
            context.Request.Path = $"{path}/{handler}";
        }
    }

    await next();
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.TrimEnd('/');
    if (!string.IsNullOrEmpty(path) && materialsModuleRoots.Contains(path))
    {
        var personaSvc = context.RequestServices.GetService<MaterialsAlstar.Services.IUserPersonaService>();
        if (personaSvc != null && !personaSvc.CanAccessHubModule("materials"))
        {
            if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            {
                var homeUrl = context.Request.PathBase.HasValue
                    ? context.Request.PathBase.Value!.TrimEnd('/') + "/"
                    : "/";
                context.Response.Redirect(homeUrl);
                return;
            }
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }

    await next();
});
app.UseAntiforgery();

app.MapStaticAssets();
app.MapDiscoveredModules();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=HubHome}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

public partial class Program { }
