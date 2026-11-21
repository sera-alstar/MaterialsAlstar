using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();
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
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddDays(30)
            });
    }

    var target = (!string.IsNullOrWhiteSpace(returnUrl) && Uri.IsWellFormedUriString(returnUrl, UriKind.Relative))
        ? returnUrl
        : "/";
    return Results.LocalRedirect(target);
}).DisableAntiforgery();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
