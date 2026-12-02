using HUB.Core.Services;
using HUB.Modules.Materials;

var builder = WebApplication.CreateBuilder(args);

// Ensure HUB.Modules.Materials assembly is loaded for DynamicModuleDiscovery
_ = typeof(MaterialsModule).Assembly;

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});

builder.Services
    .AddControllersWithViews()
    .DiscoverAndRegisterModules(builder.Services, builder.Configuration);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Backward-compatible rewrite for any legacy ?handler=<Action> query URLs targeting module controllers
var legacyModuleRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "/OrderingLog",
    "/ReceivingLog",
    "/ErrorLog",
    "/InventoryLog",
    "/KittingLog",
    "/Shipping"
};

app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.TrimEnd('/');
    if (!string.IsNullOrEmpty(path) &&
        legacyModuleRoots.Contains(path) &&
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
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapDiscoveredModules();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Materials}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

public partial class Program { }
