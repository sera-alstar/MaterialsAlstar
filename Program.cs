using Microsoft.EntityFrameworkCore;
using MaterialsAlstar.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AddPageRoute("/ReportingDashboard", "");
});
builder.Services.AddMemoryCache();
builder.Services.AddDataProtection();
builder.Services.AddHttpClient();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddAuthentication(MaterialsAlstar.Services.PersonaForbidAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, MaterialsAlstar.Services.PersonaForbidAuthenticationHandler>(
        MaterialsAlstar.Services.PersonaForbidAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddSingleton<MaterialsAlstar.Services.IDatabaseModeService, MaterialsAlstar.Services.DatabaseModeService>();
builder.Services.AddSingleton<MaterialsAlstar.Services.LiveDatabasePersistenceService>();
builder.Services.AddSingleton<MaterialsAlstar.Services.DatabaseSchemaCatalog>(sp =>
    new MaterialsAlstar.Services.DatabaseSchemaCatalog(sp.GetRequiredService<MaterialsAlstar.Services.IDatabaseModeService>()));
builder.Services.AddSingleton<MaterialsAlstar.Services.GoogleOAuthManager>();
builder.Services.AddSingleton<MaterialsAlstar.Services.IGoogleSheetsApiAdapter, MaterialsAlstar.Services.GoogleSheetsHttpApiAdapter>();
builder.Services.AddSingleton<MaterialsAlstar.Services.GoogleSheetsSyncService>();
builder.Services.AddHostedService<MaterialsAlstar.Services.GoogleSheetsSyncHostedService>();
builder.Services.AddScoped<MaterialsAlstar.Services.SpreadsheetImportEngine>();
builder.Services.AddScoped<MaterialsAlstar.Services.IUserPersonaService>(sp =>
    new MaterialsAlstar.Services.UserPersonaService(
        sp.GetRequiredService<IHttpContextAccessor>(),
        sp.GetRequiredService<IWebHostEnvironment>()));
builder.Services.AddScoped<MaterialsAlstar.Services.IErrorLogService, MaterialsAlstar.Services.ErrorLogService>();
builder.Services.AddScoped<MaterialsAlstar.Services.ShippingService>();
builder.Services.AddScoped<MaterialsAlstar.Services.KittingSyncService>();

// Dynamic Database Context switching between blank/imported Live DB ("MaterialsAlstarDb_Live")
// and seeded Test Mock DB ("MaterialsAlstarDb_Test"), with auto-persistence on Live DB mutations
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    var modeService = sp.GetRequiredService<MaterialsAlstar.Services.IDatabaseModeService>();
    options.UseInMemoryDatabase(modeService.ActiveStoreName);
});

builder.Services.AddScoped<AppDbContext>(sp =>
{
    var opts = sp.GetRequiredService<DbContextOptions<AppDbContext>>();
    var ctx = new AppDbContext(opts);
    var modeService = sp.GetRequiredService<MaterialsAlstar.Services.IDatabaseModeService>();
    if (modeService.IsLiveMode)
    {
        var livePersistence = sp.GetRequiredService<MaterialsAlstar.Services.LiveDatabasePersistenceService>();
        ctx.OnSavedAsync = db => livePersistence.SaveFromLiveContextAsync(db);
        ctx.OnSaved = db => livePersistence.SaveFromLiveContextAsync(db).GetAwaiter().GetResult();
    }
    return ctx;
});

var app = builder.Build();

// Initialize both named stores independently:
// 1. Test store gets full 25-job, 4-yard Mock Data
// 2. Live store starts completely blank unless a persisted snapshot exists in App_Data/live_database.json
using (var scope = app.Services.CreateScope())
{
    var livePersistence = scope.ServiceProvider.GetRequiredService<MaterialsAlstar.Services.LiveDatabasePersistenceService>();

    var testOpts = new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(MaterialsAlstar.Services.DatabaseModeService.TestStoreName)
        .Options;
    using (var testContext = new AppDbContext(testOpts))
    {
        DbInitializer.Initialize(testContext);
    }

    var liveOpts = new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(MaterialsAlstar.Services.DatabaseModeService.LiveStoreName)
        .Options;
    using (var liveContext = new AppDbContext(liveOpts))
    {
        livePersistence.LoadIntoLiveContext(liveContext);
    }
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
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

app.MapPost("/scope/switch", (
    HttpContext http,
    [Microsoft.AspNetCore.Mvc.FromForm] string? client,
    [Microsoft.AspNetCore.Mvc.FromForm] string? job,
    [Microsoft.AspNetCore.Mvc.FromForm] string? returnUrl) =>
{
    var cookieOpts = new CookieOptions
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Expires = DateTimeOffset.UtcNow.AddDays(30)
    };

    var normClient = MaterialsAlstar.Services.UserPersonaService.NormalizeClient(client);
    var normJob = MaterialsAlstar.Services.UserPersonaService.NormalizeJobForClient(normClient, job);

    // If a specific job was chosen while client was "all", auto-infer its parent client for clear UI state
    if (normClient == null && normJob != null)
    {
        normClient = MaterialsAlstar.Services.UserPersonaService.InferClientForJob(normJob);
    }

    if (normClient != null)
        http.Response.Cookies.Append(MaterialsAlstar.Services.UserPersonaService.ClientCookieName, normClient, cookieOpts);
    else
        http.Response.Cookies.Delete(MaterialsAlstar.Services.UserPersonaService.ClientCookieName);

    if (normJob != null)
        http.Response.Cookies.Append(MaterialsAlstar.Services.UserPersonaService.JobCookieName, normJob, cookieOpts);
    else
        http.Response.Cookies.Delete(MaterialsAlstar.Services.UserPersonaService.JobCookieName);

    var target = MaterialsAlstar.Services.UrlSafetyHelper.IsSafeLocalReturnUrl(returnUrl)
        ? returnUrl!.Trim()
        : "/";
    return Results.LocalRedirect(target);
});

// Redesign_v2: Global Ctrl+K Command Palette Search API (scoped to active Persona + Client/Job)
app.MapGet("/api/search", async (
    string? q,
    AppDbContext db,
    MaterialsAlstar.Services.IUserPersonaService persona) =>
{
    var term = (q ?? string.Empty).Trim();
    if (term.Length < 2)
    {
        return Results.Ok(new { query = term, results = Array.Empty<object>() });
    }

    var results = new List<object>();

    var orders = (await db.ExpectedOrders.AsNoTracking().ToListAsync())
        .Where(o => persona.CanAccessYard(o.DestinationYard)
            && persona.MatchesClientJobScope(o.ClientName, o.JobNumber)
            && (Matches(o.OrderId, term) || Matches(o.JpKey, term) || Matches(o.PoNumber, term) || Matches(o.VendorName, term) || Matches(o.PackingSlipNumber, term) || Matches(o.JobNumber, term)))
        .Take(5);
    foreach (var o in orders)
    {
        var isRequestStage = string.Equals(o.OrderStage, "Requested", StringComparison.OrdinalIgnoreCase)
            || string.Equals(o.OrderStage, "Quoting", StringComparison.OrdinalIgnoreCase);
        results.Add(new
        {
            category = isRequestStage ? "Ordering Dashboard" : "Expected Receiving",
            icon = isRequestStage ? "bi-cart-plus-fill" : "bi-clock-history",
            title = $"{o.DisplayTrackingId} • {(string.IsNullOrWhiteSpace(o.VendorName) ? o.RequestedBy : o.VendorName)}",
            subtitle = $"PO {(string.IsNullOrWhiteSpace(o.PoNumber) ? "Pending" : o.PoNumber)} • {o.DestinationYard} • {(isRequestStage ? o.OrderStage : o.YardStatus)}",
            url = isRequestStage
                ? $"/OrderingDashboard?SearchTerm={Uri.EscapeDataString(o.DisplayTrackingId)}"
                : $"/OrderingLog?SearchTerm={Uri.EscapeDataString(o.DisplayTrackingId)}",
            badge = isRequestStage ? o.OrderStage : o.YardStatus,
            heat = (string?)null
        });
    }

    var receipts = (await db.ReceivingLogs.AsNoTracking().ToListAsync())
        .Where(r => persona.CanAccessYard(r.YardName)
            && persona.MatchesClientJobScope(r.ClientName, r.JobNumber)
            && (Matches(r.InspectionId, term) || Matches(r.OrderId, term) || Matches(r.JpKey, term) || Matches(r.PoNumber, term) || Matches(r.VendorName, term) || Matches(r.PackingSlipNumber, term) || Matches(r.BolNumber, term)))
        .Take(5);
    foreach (var r in receipts)
    {
        var recKey = !string.IsNullOrWhiteSpace(r.InspectionId) ? r.InspectionId : r.JpKey;
        results.Add(new
        {
            category = "Ready to be Received",
            icon = "bi-geo-alt",
            title = $"{recKey} • {r.VendorName}",
            subtitle = $"PS {r.PackingSlipNumber} • {r.YardName} • {r.StagingLocation}",
            url = $"/ReceivingLog?SearchTerm={Uri.EscapeDataString(recKey)}",
            badge = r.Status,
            heat = (string?)null
        });
    }

    var errors = (await db.InspectionErrors.AsNoTracking().ToListAsync())
        .Where(e => persona.CanAccessError(e.YardName, e.OriginYard)
            && persona.MatchesClientJobScope(null, e.JobNumber)
            && (Matches(e.ErrorId, term) || Matches(e.InspectionId, term) || Matches(e.OrderId, term) || Matches(e.JpKey, term) || Matches(e.VendorName, term) || Matches(e.BomId, term) || Matches(e.HeatNumber, term) || Matches(e.ErrorDescription, term)))
        .Take(5);
    foreach (var e in errors)
    {
        var errKey = !string.IsNullOrWhiteSpace(e.ErrorId) ? e.ErrorId : e.JpKey;
        results.Add(new
        {
            category = "Error Log",
            icon = "bi-exclamation-triangle",
            title = $"{errKey} • {e.ErrorType}",
            subtitle = $"{e.BomId} • Heat {e.HeatNumber} • {e.YardName}",
            url = $"/ErrorLog?SearchTerm={Uri.EscapeDataString(errKey)}",
            badge = e.Status,
            heat = string.IsNullOrWhiteSpace(e.HeatNumber) ? null : e.HeatNumber
        });
    }

    var materials = (await db.Materials.AsNoTracking().ToListAsync())
        .Where(m => persona.CanAccessYard(m.YardName)
            && persona.MatchesClientJobScope(null, m.JobNumber)
            && (Matches(m.InventoryId, term) || Matches(m.OrderId, term) || Matches(m.InspectionId, term) || Matches(m.BomId, term) || Matches(m.Description, term) || Matches(m.HeatNumber, term) || Matches(m.BinLocation, term) || Matches(m.PoNumber, term) || Matches(m.ControlNumber, term)))
        .Take(6);
    foreach (var m in materials)
    {
        results.Add(new
        {
            category = "Inventory Log",
            icon = "bi-boxes",
            title = $"{(!string.IsNullOrWhiteSpace(m.InventoryId) ? m.InventoryId + " • " : "")}{m.BomId} • {m.Description}",
            subtitle = $"Bin {m.BinLocation} • Heat {m.HeatNumber} • {m.YardName} ({m.QuantityReceived:0.##} {m.Unit})",
            url = $"/InventoryLog?SearchTerm={Uri.EscapeDataString(m.BomId)}",
            badge = m.Status,
            heat = string.IsNullOrWhiteSpace(m.HeatNumber) ? null : m.HeatNumber
        });
    }

    var kittingLogs = (await db.KittingLogs.AsNoTracking().ToListAsync())
        .Where(k => persona.CanAccessYard(k.OriginYard)
            && persona.MatchesClientJobScope(k.ClientName, k.JobNumber)
            && (Matches(k.BolNumber, term) || Matches(k.JobNumber, term) || Matches(k.ShipTo, term) || Matches(k.DestinationDepartment, term) || Matches(k.CustodyTransferredTo, term)))
        .Take(5);
    foreach (var k in kittingLogs)
    {
        results.Add(new
        {
            category = "Kitting Log",
            icon = "bi-box-seam",
            title = $"{k.BolNumber} • Job {k.JobNumber}",
            subtitle = $"{k.OriginYard} -> {k.DestinationDepartment} • {k.Status}",
            url = $"/KittingLog?SearchTerm={Uri.EscapeDataString(k.BolNumber)}",
            badge = k.Status,
            heat = (string?)null
        });
    }

    var bols = (await db.BillsOfLading.AsNoTracking().ToListAsync())
        .Where(b => (persona.CanAccessYard(b.OriginYard) || (!string.IsNullOrEmpty(b.DestinationYard) && persona.CanAccessYard(b.DestinationYard)))
            && persona.MatchesClientJobScope(null, b.JobNumber)
            && (Matches(b.BolNumber, term) || Matches(b.ShipTo, term) || Matches(b.JobNumber, term) || Matches(b.Priorities, term) || Matches(b.CarrierName, term)))
        .Take(5);
    foreach (var b in bols)
    {
        results.Add(new
        {
            category = "Shipping Log",
            icon = "bi-truck",
            title = $"{b.BolNumber} → {b.ShipTo}",
            subtitle = $"Job {b.JobNumber} • {b.OriginYard} • {b.Status}",
            url = $"/Shipping?SearchTerm={Uri.EscapeDataString(b.BolNumber)}",
            badge = b.Status,
            heat = (string?)null
        });
    }

    return Results.Ok(new { query = term, results });

    static bool Matches(string? value, string needle)
        => !string.IsNullOrEmpty(value) && value.Contains(needle, StringComparison.OrdinalIgnoreCase);
});

// Redesign_v2: Heat # / BOM ID Chain-of-Custody Traceability API
app.MapGet("/api/traceability", async (
    string? heat,
    string? bomId,
    AppDbContext db,
    MaterialsAlstar.Services.IUserPersonaService persona) =>
{
    var heatTerm = (heat ?? string.Empty).Trim();
    var bomTerm = (bomId ?? string.Empty).Trim();
    if (string.IsNullOrEmpty(heatTerm) && string.IsNullOrEmpty(bomTerm))
    {
        return Results.BadRequest(new { error = "Provide heat or bomId." });
    }

    static bool ContainsHeat(string? heatStr, string needle)
    {
        if (string.IsNullOrWhiteSpace(heatStr) || string.IsNullOrWhiteSpace(needle)) return false;
        return heatStr.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(tok => string.Equals(tok.Trim(), needle, StringComparison.OrdinalIgnoreCase));
    }

    var matchedMaterials = (await db.Materials.AsNoTracking().ToListAsync())
        .Where(m => persona.CanAccessYard(m.YardName)
            && persona.MatchesClientJobScope(null, m.JobNumber)
            && ((!string.IsNullOrEmpty(heatTerm) && ContainsHeat(m.HeatNumber, heatTerm))
                || (!string.IsNullOrEmpty(bomTerm) && string.Equals(m.BomId, bomTerm, StringComparison.OrdinalIgnoreCase))))
        .ToList();

    var jpKeys = matchedMaterials
        .Select(m => $"{m.JobNumber}{m.PoNumber}")
        .Where(k => !string.IsNullOrWhiteSpace(k))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    var matchedErrors = (await db.InspectionErrors.AsNoTracking().ToListAsync())
        .Where(e => persona.CanAccessError(e.YardName, e.OriginYard)
            && persona.MatchesClientJobScope(null, e.JobNumber)
            && ((!string.IsNullOrEmpty(heatTerm) && ContainsHeat(e.HeatNumber, heatTerm))
                || (!string.IsNullOrEmpty(bomTerm) && string.Equals(e.BomId, bomTerm, StringComparison.OrdinalIgnoreCase))))
        .Select(e => new { e.Id, e.JpKey, e.ErrorType, e.Status, e.BallInCourt, e.YardName, e.OriginYard, e.ErrorDescription })
        .ToList();

    var recIds = matchedMaterials
        .Where(m => m.ReceivingLogEntryId.HasValue)
        .Select(m => m.ReceivingLogEntryId!.Value)
        .ToHashSet();

    var matchedReceipts = (await db.ReceivingLogs.AsNoTracking().ToListAsync())
        .Where(r => persona.CanAccessYard(r.YardName)
            && persona.MatchesClientJobScope(r.ClientName, r.JobNumber)
            && (recIds.Contains(r.Id) || jpKeys.Contains(r.JpKey)))
        .Select(r => new
        {
            r.Id,
            r.JpKey,
            Vendor = r.VendorName,
            r.PackingSlipNumber,
            r.YardName,
            r.Status,
            r.MaterialsMtrCheck,
            r.QcMtrCheck,
            r.MrrNumber,
            AuditPdfPath = MaterialsAlstar.Services.UrlSafetyHelper.IsSafeAuditPdfPath(r.AuditPdfPath) ? r.AuditPdfPath : null,
            r.AuditPdfFileName
        })
        .Take(6)
        .ToList();

    var matchedBols = (await db.BillsOfLading.Include(b => b.LineItems).AsNoTracking().ToListAsync())
        .Where(b => (persona.CanAccessYard(b.OriginYard) || (!string.IsNullOrEmpty(b.DestinationYard) && persona.CanAccessYard(b.DestinationYard)))
            && persona.MatchesClientJobScope(null, b.JobNumber)
            && b.LineItems.Any(li =>
                (!string.IsNullOrEmpty(heatTerm) && ContainsHeat(li.HeatNumber, heatTerm))
                || (!string.IsNullOrEmpty(bomTerm) && string.Equals(li.BomId, bomTerm, StringComparison.OrdinalIgnoreCase))))
        .Select(b => new { b.Id, b.BolNumber, b.OriginYard, b.ShipTo, b.Status, b.DriverName, SignedAt = b.DriverSignedAt })
        .Take(6)
        .ToList();

    return Results.Ok(new
    {
        heat = heatTerm,
        bomId = bomTerm,
        materials = matchedMaterials.Select(m => new
        {
            m.Id, m.JobNumber, m.PoNumber, m.BomId, m.Description, m.HeatNumber,
            m.YardName, m.BinLocation, AvailableOnHand = m.QuantityReceived, m.Unit,
            m.Status, m.TransactionType, KittingCategory = m.KittingType, m.ControlNumber, ProjectPriority = m.Priority
        }),
        receipts = matchedReceipts,
        errors = matchedErrors,
        bols = matchedBols
    });
});

app.MapGet("/Index", () => Results.Redirect("/PipelineBreakdown"));
app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
