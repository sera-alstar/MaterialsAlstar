using System.Text.RegularExpressions;
using Xunit;

namespace MaterialsAlstar.Tests;

public class ResponsiveLayoutAndShippingButtonsTests
{
    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MaterialsAlstar.csproj")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!;
    }

    private static string ExtractTableBlock(string cshtml, string tableMarker)
    {
        var idx = cshtml.IndexOf($"id=\"{tableMarker}\"", StringComparison.Ordinal);
        if (idx < 0)
        {
            idx = cshtml.IndexOf(tableMarker, StringComparison.Ordinal);
        }
        Assert.True(idx >= 0, $"Table marker '{tableMarker}' not found.");
        var tableStart = cshtml.LastIndexOf("<table", idx, StringComparison.Ordinal);
        Assert.True(tableStart >= 0, $"<table for '{tableMarker}' not found.");
        var tableEnd = cshtml.IndexOf("</table>", idx, StringComparison.Ordinal);
        Assert.True(tableEnd > tableStart, $"</table> for '{tableMarker}' not found.");
        return cshtml[tableStart..(tableEnd + "</table>".Length)];
    }

    private static string ReadModuleView(DirectoryInfo root, string viewFile)
    {
        var controllerName = Path.GetFileNameWithoutExtension(viewFile);
        return File.ReadAllText(Path.Combine(root.FullName, "HUB.Modules.Materials", "Views", controllerName, "Index.cshtml"));
    }

    [Fact]
    public void ShippingLog_UsesFixedColgroupLayout_DescriptiveUniqueIconButtons_AndViewBolModal()
    {
        var root = FindRepoRoot();
        var html = ReadModuleView(root, "Shipping.cshtml");
        var bolTable = ExtractTableBlock(html, "bolTable");

        Assert.Contains("<colgroup>", bolTable);
        Assert.DoesNotContain("<div class=\"modal", bolTable);

        var theadEnd = bolTable.IndexOf("</thead>", StringComparison.Ordinal);
        Assert.True(theadEnd > 0);
        var thead = bolTable[..theadEnd];
        Assert.DoesNotContain("min-width:", thead, StringComparison.OrdinalIgnoreCase);

        // Every row action button must be descriptive with a unique icon, and View BOL uses bi-eye
        Assert.Contains("<i class=\"bi bi-eye me-1\"></i>View BOL", bolTable);
        Assert.DoesNotContain("bi-file-earmark-pdf-fill", bolTable);
        Assert.Contains("<i class=\"bi bi-pencil-square me-1\"></i>Edit BOL", bolTable);
        Assert.Contains("<i class=\"bi bi-list-check me-1\"></i>Edit Pick List", bolTable);
        Assert.Contains("<i class=\"bi bi-pen me-1\"></i>Sign &amp; Dispatch", bolTable);
        Assert.Contains("<i class=\"bi bi-patch-check-fill me-1\"></i>View Signature", bolTable);
        Assert.Contains("<i class=\"bi bi-shield-check me-1\"></i>Review Kit", bolTable);
        Assert.Contains("<i class=\"bi bi-box-seam me-1\"></i>Open Kit", bolTable);

        Assert.Contains("id=\"viewBolModal\"", html);
        Assert.Contains("openViewBolModal(this)", bolTable);
    }

    [Fact]
    public void ErrorLog_UsesFixedColgroupLayout_NoMinWidthOverflow_AndErrorDetailModal()
    {
        var root = FindRepoRoot();
        var html = ReadModuleView(root, "ErrorLog.cshtml");
        var errorTable = ExtractTableBlock(html, "errorLogTable");

        Assert.Contains("<colgroup>", errorTable);
        Assert.DoesNotContain("<div class=\"modal", errorTable);

        var theadEnd = errorTable.IndexOf("</thead>", StringComparison.Ordinal);
        Assert.True(theadEnd > 0);
        var thead = errorTable[..theadEnd];
        Assert.DoesNotContain("min-width:", thead, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("id=\"errorDetailModal\"", html);
        Assert.Contains("openErrorDetailModal(this)", errorTable);
    }

    [Theory]
    [InlineData("ReceivingLog.cshtml", "receivingLogTable")]
    [InlineData("OrderingLog.cshtml", "orderingLogTable")]
    [InlineData("OrderingDashboard.cshtml", "orderingDashboardTable")]
    [InlineData("InventoryLog.cshtml", "rollupTable")]
    [InlineData("InventoryLog.cshtml", "ledgerTable")]
    [InlineData("InventoryLog.cshtml", "outboundTable")]
    [InlineData("AuditLog.cshtml", "audit-table alstar-table-responsive")]
    [InlineData("KittingLog.cshtml", "kit-table alstar-table-responsive")]
    public void OperationalPages_HaveColgroupFixedTables_AndNoModalsInsideTables(string pageFile, string tableMarker)
    {
        var root = FindRepoRoot();
        var html = ReadModuleView(root, pageFile);
        var tableHtml = ExtractTableBlock(html, tableMarker);

        Assert.Contains("<colgroup>", tableHtml);
        Assert.DoesNotContain("<div class=\"modal", tableHtml);
        Assert.Contains("alstar-table-responsive", tableHtml);

        // Every visible data cell inside the table should have mobile card data-label support
        Assert.Matches(new Regex(@"<td[^>]+data-label=""", RegexOptions.IgnoreCase), tableHtml);
    }

    [Fact]
    public void InventoryLog_DefinesLedgerDetailModalOutsideTables()
    {
        var root = FindRepoRoot();
        var html = ReadModuleView(root, "InventoryLog.cshtml");
        var ledgerTable = ExtractTableBlock(html, "ledgerTable");

        Assert.Contains("id=\"invLedgerDetailModal\"", html);
        Assert.DoesNotContain("invLedgerDetailModal", ledgerTable);
        Assert.Contains("openInvLedgerDetailModal(this)", ledgerTable);
    }

    [Theory]
    [InlineData("shipping-log.css")]
    [InlineData("error-log.css")]
    [InlineData("receiving-log.css")]
    [InlineData("ordering-log.css")]
    [InlineData("ordering-dashboard.css")]
    [InlineData("inventory-log.css")]
    [InlineData("audit-log.css")]
    [InlineData("kitting-log.css")]
    public void ModuleStylesheets_EnforceFixedLayout_AndThreeTierBreakpoints(string cssFile)
    {
        var root = FindRepoRoot();
        var css = File.ReadAllText(Path.Combine(root.FullName, "wwwroot", "css", cssFile));

        Assert.Contains("table-layout: fixed", css);
        Assert.Contains("1279.98px", css);
        Assert.Contains("767.98px", css);
    }

    [Fact]
    public void SidebarCollapse_PreventsLogoToggleOverlap_CentersAlstarHubIcons_AndRendersHrisAntennaHoverFlyout()
    {
        var root = FindRepoRoot();
        var siteCss = File.ReadAllText(Path.Combine(root.FullName, "wwwroot", "css", "site.css"));
        var hubCss = File.ReadAllText(Path.Combine(root.FullName, "wwwroot", "css", "alstar-hub.css"));
        var layout = File.ReadAllText(Path.Combine(root.FullName, "Views", "Shared", "_Layout.cshtml"));
        var siteJs = File.ReadAllText(Path.Combine(root.FullName, "wwwroot", "js", "site.js"));

        Assert.Contains(".alstar-shell.sidebar-collapsed .alstar-sidebar-brand", siteCss);
        Assert.Contains("flex-direction: column;", siteCss);
        Assert.Contains(".alstar-shell.sidebar-collapsed .alstar-rail-toggle", siteCss);
        Assert.Contains("position: static;", siteCss);
        Assert.Contains(".alstar-shell.sidebar-collapsed .alstar-nav-link .badge", siteCss);

        Assert.DoesNotContain(".alstar-sidebar-collapsed", hubCss);
        Assert.Contains(".alstar-shell.sidebar-collapsed .alstar-hub-back-link", hubCss);
        Assert.Contains(".alstar-shell.sidebar-collapsed .hub-hris-sidebar-box", hubCss);
        Assert.Contains(".hub-hris-flyout", hubCss);
        Assert.Contains("position: fixed;", hubCss);

        Assert.Contains("id=\"hubHrisSidebarTrigger\"", layout);
        Assert.Contains("bi-broadcast-pin", layout);
        var asideEndIdx = layout.IndexOf("</aside>", StringComparison.Ordinal);
        var flyoutIdx = layout.IndexOf("id=\"alstarHrisFlyout\"", StringComparison.Ordinal);
        Assert.True(asideEndIdx > 0 && flyoutIdx > asideEndIdx, "HRIS flyout must live outside <aside> so sidebar overflow never clips it.");
        Assert.Contains("HRIS Live Feed", layout[flyoutIdx..]);
        Assert.Contains("Safety &amp; HSE", layout[flyoutIdx..]);
        Assert.Contains("QA / ABSA", layout[flyoutIdx..]);
        Assert.Contains("AlstarHUB Timeclock", layout[flyoutIdx..]);

        Assert.Contains("initHrisSidebarFlyout();", siteJs);
        Assert.Contains("function initHrisSidebarFlyout()", siteJs);
    }

    [Fact]
    public void ExpandedSidebar_FitsLongModuleTitlesWithinColumnConfines_WithoutNowrapClipping()
    {
        var root = FindRepoRoot();
        var siteCss = File.ReadAllText(Path.Combine(root.FullName, "wwwroot", "css", "site.css"));

        Assert.Contains("--sidebar-width: 272px;", siteCss);

        var navLinkStart = siteCss.IndexOf(".alstar-nav-link {", StringComparison.Ordinal);
        var navLinkEnd = siteCss.IndexOf(".alstar-nav-btn {", navLinkStart, StringComparison.Ordinal);
        Assert.True(navLinkStart > 0 && navLinkEnd > navLinkStart);
        var navLinkBlock = siteCss[navLinkStart..navLinkEnd];
        Assert.Contains("white-space: normal;", navLinkBlock);
        Assert.Contains("max-width: 100%;", navLinkBlock);
        Assert.DoesNotContain("white-space: nowrap;", navLinkBlock);

        Assert.Contains(".alstar-nav-text {", siteCss);
        Assert.Contains("overflow-wrap: break-word;", siteCss);
        Assert.Contains(".alstar-nav-link .badge", siteCss);
        Assert.Contains("flex-shrink: 0;", siteCss);
    }
}
