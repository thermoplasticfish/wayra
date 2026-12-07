using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Wayra.API.Endpoints;
using Wayra.API.Repositories;
using Wayra.API.Security;
using Wayra.Domain.Contracts;

var builder = WebApplication.CreateBuilder(args);

var store = new InMemoryWayraStore();
builder.Services.AddSingleton<IUserRepository>(store);
builder.Services.AddSingleton<IRefreshSessionRepository>(store);
builder.Services.AddSingleton<ITripRepository>(store);

var jwtTokenService = new JwtTokenService(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(jwtTokenService);
builder.Services.AddSingleton<LoginRateLimiter>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = jwtTokenService.CreateValidationParameters();
    });

builder.Services.AddAuthorization();
builder.Services.AddOpenApi();

var app = builder.Build();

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

app.Run();

public partial class Program;
