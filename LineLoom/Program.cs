using Azure.Identity;
using LineLoom.Data;
using LineLoom.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig.Fonts.AdobeFontMetrics;

var builder = WebApplication.CreateBuilder(args);

// the connection string lives in appsettings.Local.json: published with the app (IIS), never committed to git
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
var cs = builder.Configuration.GetConnectionString("LineLoom")
    ?? throw new InvalidOperationException("Connection string 'LineLoom' is missing. Add it to appsettings.Local.json.");

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddDbContext<LineLoomDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<OrderImportService>();
builder.Services.AddScoped<OrderBookImportService>();
builder.Services.AddScoped<OrderBookBuyerService>();
builder.Services.AddScoped<ForecastService>();
builder.Services.AddScoped<TnaService>();
builder.Services.AddScoped<PlanningService>();
builder.Services.AddScoped<ScopeService>();
builder.Services.AddScoped<InsightsService>();
builder.Services.AddScoped<CopilotService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ManagementService>();
builder.Services.AddHostedService<SnapshotHostedService>();
builder.Services.AddScoped<PlanSyncEngine>();
builder.Services.AddSingleton<PlanSyncState>();
builder.Services.AddSingleton<PlanSyncHostedService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PlanSyncHostedService>());
builder.Services.AddAntiforgery(o => o.HeaderName = "RequestVerificationToken");   // fetch() calls send the token in this header

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/AccessDenied";
        o.SlidingExpiration = true;
        o.ExpireTimeSpan = TimeSpan.FromMinutes(builder.Configuration.GetValue("Auth:IdleTimeoutMinutes", 30));   // G-01 configurable idle timeout
        o.Cookie.HttpOnly = true;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        // API calls get 401 / 403 JSON-friendly responses instead of redirects to the login page
        o.Events.OnRedirectToLogin = ctx => { if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = 401; else ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = 403; else ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask; };
    });
builder.Services.AddAuthorization(o => o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser().Build());
builder.Services.AddControllersWithViews(o => o.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute()));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

await Seeder.SeedAsync(app.Services, builder.Configuration["Seed:AdminPassword"] ?? "LineLoom@2026");


app.Run();
