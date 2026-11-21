using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<MaterialsAlstar.Services.IUserPersonaService>(sp =>
    new MaterialsAlstar.Services.UserPersonaService(
        sp.GetRequiredService<IHttpContextAccessor>(),
        sp.GetRequiredService<IWebHostEnvironment>()));
builder.Services.AddScoped<MaterialsAlstar.Services.IErrorLogService, MaterialsAlstar.Services.ErrorLogService>();
builder.Services.AddScoped<MaterialsAlstar.Services.ShippingService>();

// Configure EF Core with In-Memory Database for local testing
builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseInMemoryDatabase("MaterialsAlstarDb");
});

var app = builder.Build();

// Seed initial test data
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var context = services.GetRequiredService<AppDbContext>();
    DbInitializer.Initialize(context);
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthorization();
app.UseAntiforgery();

app.MapPost("/persona/switch", (
    HttpContext http,
    IWebHostEnvironment env,
    [Microsoft.AspNetCore.Mvc.FromForm] string personaId,
    [Microsoft.AspNetCore.Mvc.FromForm] string? returnUrl) =>
{
    if (!env.IsDevelopment())
    {
        return Results.Forbid();
    }

    if (MaterialsAlstar.Services.UserPersonaService.IsValidPersonaId(personaId))
    {
        var resolved = MaterialsAlstar.Services.UserPersonaService.ResolvePersona(personaId);
        http.Response.Cookies.Append(
            MaterialsAlstar.Services.UserPersonaService.PersonaCookieName,
            resolved.Id,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = http.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddDays(30)
            });
    }

    var target = MaterialsAlstar.Services.UrlSafetyHelper.IsSafeLocalReturnUrl(returnUrl)
        ? returnUrl!.Trim()
        : "/";
    return Results.LocalRedirect(target);
});

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
