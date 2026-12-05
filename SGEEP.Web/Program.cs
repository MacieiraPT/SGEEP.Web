using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SGEEP.Infrastructure.Data;
using SGEEP.Web.Middleware;
using SGEEP.Web.Models;
using SGEEP.Web.Services;

QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

// Base de dados
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// Identity
builder.Services.AddDefaultIdentity<IdentityUser>(options =>
{
    options.SignIn.RequireConfirmedAccount = false;
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = false;

    // Brute-force protection: lock account after 5 failed attempts for 15 minutes
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<ApplicationDbContext>();

// Revalidar o security stamp com frequência para que contas bloqueadas ou com
// email/password alterados percam acesso rapidamente.
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.FromMinutes(5);
});

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Identity/Account/Login";
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";
});

// Suporte a reverse proxies (X-Forwarded-For / X-Forwarded-Proto) para que
// rate limiting, HTTPS redirection e IP de auditoria reflitam o cliente real.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;

    var section = builder.Configuration.GetSection("ForwardedHeaders");
    if (section.GetValue<bool>("TrustAllProxies"))
    {
        // Apenas para plataformas PaaS/cloud com IPs de ingress efémeros atrás de proxy controlado.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
    }
    else
    {
        foreach (var proxy in section.GetSection("KnownProxies").Get<string[]>() ?? Array.Empty<string>())
        {
            if (System.Net.IPAddress.TryParse(proxy.Trim(), out var ip))
                options.KnownProxies.Add(ip);
        }

        foreach (var cidr in section.GetSection("KnownNetworks").Get<string[]>() ?? Array.Empty<string>())
        {
            if (System.Net.IPNetwork.TryParse(cidr.Trim(), out var network))
                options.KnownIPNetworks.Add(network);
        }
    }
});

// Serviços
builder.Services.AddScoped<NotificacaoService>();
builder.Services.AddScoped<AuditoriaService>();
builder.Services.AddScoped<ContaIdentityService>();
builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.Configure<SupabaseSettings>(builder.Configuration.GetSection("Supabase"));
builder.Services.AddSingleton<IFicheiroStorageService, SupabaseStorageService>();
builder.Services.AddHttpContextAccessor();

// Limites para upload de ficheiros (11 MB acomoda ficheiros de 10 MB + overhead multipart)
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 11_534_336;
});
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 11_534_336;
});

// MVC
builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();

// Rate limiting for login endpoints
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/Error", "?statusCode={0}");

app.UseHttpsRedirection();

// Security headers. Atribuímos via indexer (em vez de Append) para não duplicar
// cabeçalhos quando UseStatusCodePagesWithReExecute reexecuta o pipeline.
// X-XSS-Protection é intencionalmente omitido (orientação OWASP moderna).
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    headers["Content-Security-Policy"] =
        "default-src 'self'; " +
        "script-src 'self' https://cdn.jsdelivr.net; " +
        // Bootstrap/Inter inline-styled views require 'unsafe-inline' for styles.
        "style-src 'self' https://cdn.jsdelivr.net https://fonts.googleapis.com 'unsafe-inline'; " +
        "font-src 'self' https://cdn.jsdelivr.net https://fonts.gstatic.com data:; " +
        "img-src 'self' data:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'";
    await next();
});

app.UseStaticFiles();
app.UseRouting();
// UseRateLimiter tem de correr APÓS UseRouting para aplicar [EnableRateLimiting("login")] nos endpoints.
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<ForcePasswordChangeMiddleware>();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");
app.MapRazorPages();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync();
    await SGEEP.Web.Data.SeedData.InicializarAsync(scope.ServiceProvider);
}

app.Run();