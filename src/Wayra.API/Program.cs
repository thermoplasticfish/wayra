using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Wayra.API.Endpoints;
using Wayra.API.Maps;
using Wayra.API.Repositories;
using Wayra.API.Security;
using Wayra.Domain.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<FileWayraStore>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var env = sp.GetRequiredService<IHostEnvironment>();
    var dataDirectory = WayraStorageOptions.ResolveDataDirectory(config, env);
    var seedDefaultAccount = config.GetValue(
        $"{WayraStorageOptions.SectionName}:{nameof(WayraStorageOptions.SeedDefaultAccount)}",
        defaultValue: true);
    return new FileWayraStore(dataDirectory, seedDefaultAccount);
});
builder.Services.AddSingleton<IUserRepository>(sp => sp.GetRequiredService<FileWayraStore>());
builder.Services.AddSingleton<IRefreshSessionRepository>(sp => sp.GetRequiredService<FileWayraStore>());
builder.Services.AddSingleton<ITripRepository>(sp => sp.GetRequiredService<FileWayraStore>());

builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<LoginRateLimiter>();
builder.Services.Configure<WayraMapsOptions>(builder.Configuration.GetSection(WayraMapsOptions.SectionName));
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient(HybridMapService.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
});
builder.Services.AddSingleton<IMapService, HybridMapService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<JwtTokenService>((options, jwtTokenService) =>
    {
        options.TokenValidationParameters = jwtTokenService.CreateValidationParameters();
    });

builder.Services.AddAuthorization();
builder.Services.AddOpenApi();

var app = builder.Build();
_ = app.Services.GetRequiredService<FileWayraStore>();

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var feature = context.Features.Get<IExceptionHandlerFeature>();
        if (feature?.Error is UnauthorizedAccessException)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new ApiErrorResponse("unauthorized", "Please sign in again."));
            return;
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(
            new ApiErrorResponse("server_error", "Something went wrong. Please try again."));
    });
});

app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.CacheControl = "no-store";
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

var v1 = app.MapGroup("/api/v1");
v1.MapGet("/health", () => Results.Ok(new { ok = true, service = "Wayra.API" }));
v1.MapGroup("/auth").MapAuthEndpoints();
v1.MapGroup("/screens").MapScreenEndpoints();
v1.MapGroup("/trips").MapTripEndpoints();
v1.MapGroup("/maps").MapMapEndpoints();

app.Run();

public partial class Program;
