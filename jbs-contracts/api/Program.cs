using JbsContracts.Api.Features;
using JbsContracts.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var settings = AppSettings.From(builder.Configuration, builder.Environment);

builder.AddAppLogging(settings);
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Db>();
builder.Services.AddSingleton<AuditLog>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddAppAuthentication(settings);
// Email (decision D-45): the JBS relay when a host is set; otherwise emails are kept and logged, not sent.
if (!string.IsNullOrWhiteSpace(settings.Email.Host))
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
else
{
    builder.Services.AddSingleton<CaptureEmailSender>();
    builder.Services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<CaptureEmailSender>());
}
builder.Services.AddSingleton<EmailDispatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<EmailDispatcher>());
builder.Services.AddSingleton<ReminderJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ReminderJob>());

var app = builder.Build();

// D-144: uploads of files up to 50 MB. The server's own limit (IIS in-process or Kestrel, 30 MB by default) is raised for every
// request here; IIS's request filtering is raised to match in web.config.
app.Use((context, next) =>
{
    if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        limit.MaxRequestBodySize = JbsContracts.Api.Features.DocumentEndpoints.MaxRequestBytes;
    return next(context);
});

if (settings.ApplyDatabaseScripts)
{
    var ran = await DatabaseScripts.ApplyAsync(settings.ConnectionString);
    if (ran.Count > 0) app.Logger.LogInformation("Applied database scripts: {Scripts}", string.Join(", ", ran));
}
try
{
    await FirstAdmins.EnsureAsync(app.Services.GetRequiredService<Db>(), app.Services.GetRequiredService<AuditLog>(), settings, app.Logger);
}
catch (Exception ex)
{
    // Keep running so /health/live can report the problem (it fails the deploy's smoke test) and the log says why.
    app.Logger.LogError(ex, "Could not check the first admins at start-up (is the database reachable and are its scripts applied?).");
}

app.UseSecurityHeaders();
app.UseDefaultFiles();
var staticTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
staticTypes.Mappings[".vtt"] = "text/vtt"; // the help videos' captions (D-89)
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = staticTypes,
    // Only the build's hashed assets (/assets) are cached for good; everything else (index.html, the help videos, the tab icons) is checked each time.
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl =
        c.File.Name == "index.html" || c.Context.Request.Path.StartsWithSegments("/help-videos") || !c.Context.Request.Path.StartsWithSegments("/assets")
            ? "no-cache" : "public, max-age=31536000, immutable",
});
app.UseBrandFonts(settings);
app.UseAuthentication();
app.UseAuthorization();
app.UseRequestForgeryGuard();
app.UseDeadlockRetry();

app.MapSystemEndpoints();
app.MapPeopleEndpoints();
app.MapListsEndpoints();
app.MapSupplierEndpoints();
app.MapContractEndpoints();
app.MapLegalEndpoints();
app.MapLegalRecordEndpoints();
app.MapContractTitleEndpoints();
app.MapApprovalEndpoints();
app.MapHomeEndpoints();
app.MapDemoDataEndpoints();
app.MapTryAsEndpoints();
app.MapReportEndpoints();
app.MapOverviewEndpoints();
app.MapTeamEndpoints();
app.MapFullExportEndpoints();
app.MapSupplierPageEndpoints();
app.MapLegacyImportEndpoints();
app.MapRenewalEndpoints();
app.MapReminderAdminEndpoints();
app.MapLockedChangeEndpoints();
app.MapVariationEndpoints();
app.MapDocumentEndpoints();
app.MapExcelEndpoints();
app.MapLayoutEndpoints();
app.MapFeedbackEndpoints();
app.MapQaClearEndpoints();

// Unknown /api paths are a plain 404; every other path is a screen of the front end.
app.Map("/api/{**rest}", () => ApiResults.NotFound("That isn't something JBS Contracts can do."));
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
});

app.Run();

public partial class Program;
