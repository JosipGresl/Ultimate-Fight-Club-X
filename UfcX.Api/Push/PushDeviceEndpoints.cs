using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;

namespace UfcX.Api.Push;

public record PushDeviceRequest(string Token, string Platform);
public record PushDeviceRemoval(string Token);

/// <summary>The app tells the server which phone belongs to the signed-in account.</summary>
public static class PushDeviceEndpoints
{
    public static void MapPushDeviceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/me/push-devices", Register).RequireAuthorization();
        app.MapPost("/api/me/push-devices/remove", Remove).RequireAuthorization();
    }

    private static async Task<IResult> Register(
        PushDeviceRequest request, ClaimsPrincipal user, UfcxDbContext db, TimeProvider time, CancellationToken ct)
    {
        var token = request.Token ?? "";
        var valid = request.Platform switch
        {
            // An iOS token becomes part of the address at Apple, so only hex digits are let through.
            PushPlatforms.Ios => token.Length is > 0 and <= 200 && token.All(char.IsAsciiHexDigit),
            PushPlatforms.Android => token.Length is > 0 and <= 4096 && !token.Any(char.IsWhiteSpace),
            _ => false
        };
        if (!valid)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["token"] = ["Neispravan uređaj."] });

        // A phone belongs to whoever signed in on it last.
        var device = await db.PushDevices.FirstOrDefaultAsync(d => d.Token == token, ct);
        if (device is null)
        {
            device = new PushDevice { Token = token, CreatedAt = time.GetUtcNow() };
            db.PushDevices.Add(device);
        }
        device.UserId = user.GetUserId();
        device.Platform = request.Platform;
        device.IsActive = true;
        device.LastSeenAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Remove(
        PushDeviceRemoval request, ClaimsPrincipal user, UfcxDbContext db, CancellationToken ct)
    {
        var userId = user.GetUserId();
        await db.PushDevices.Where(d => d.Token == request.Token && d.UserId == userId).ExecuteDeleteAsync(ct);
        return Results.NoContent();
    }
}
