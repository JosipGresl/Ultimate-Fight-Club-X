using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<UfcxDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default"))
           .UseSnakeCaseNamingConvention());

var app = builder.Build();

app.MapGet("/health", async (UfcxDbContext db) =>
    await db.Database.CanConnectAsync()
        ? Results.Ok(new { status = "ok" })
        : Results.Problem("Database is not reachable"));

app.Run();