using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Calls the fixed VAYRON license endpoint without redirects or user-controlled destinations.</summary>
public sealed class LicenseApiClient : IDisposable
{
    public const string DefaultServiceAddress = "https://vayron-api.torzuoliloan2803.workers.dev";
    private static readonly Regex KeyPattern = new(@"^VAYR-[A-Z2-9]{5}(?:-[A-Z2-9]{5}){3}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex HashPattern = new(@"^[0-9a-f]{64}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public LicenseApiClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null) { _http = httpClient; return; }
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
        _ownsClient = true;
    }

    public async Task<LicenseStatus> RedeemAsync(string licenseKey, string deviceHash, CancellationToken cancellationToken = default)
    {
        var endpoint = BuildEndpoint();
        var key = (licenseKey ?? "").Trim().ToUpperInvariant();
        if (!KeyPattern.IsMatch(key)) throw new ArgumentException("La clé VAYRON n’a pas le format attendu.", nameof(licenseKey));
        if (!HashPattern.IsMatch(deviceHash ?? "")) throw new ArgumentException("L’identifiant d’appareil n’est pas valide.", nameof(deviceHash));

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { licenseKey = key, deviceHash = deviceHash.ToLowerInvariant() }, JsonOptions), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            return new(false, null, null, false, "redirect_rejected", DateTimeOffset.UtcNow);
        var body = await ReadLimitedAsync(response, 16 * 1024, cancellationToken).ConfigureAwait(false);
        ApiResponse? parsed;
        try { parsed = JsonSerializer.Deserialize<ApiResponse>(body, JsonOptions); }
        catch (JsonException) { return new(false, null, null, false, "invalid_server_response", DateTimeOffset.UtcNow); }
        if (parsed is null) return new(false, null, null, false, "invalid_server_response", DateTimeOffset.UtcNow);
        var when = DateTimeOffset.UtcNow;
        if (!response.IsSuccessStatusCode || !parsed.Ok)
            return new(false, parsed.Type, ParseExpiry(parsed.ExpiresAt), false, SanitizeError(parsed.Error), when, SanitizeTicketUrl(parsed.TicketUrl));
        var roles = parsed.DiscordRoles?
            .Where(x => !string.IsNullOrWhiteSpace(x.Name))
            .Select(x => x.Name!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(100)
            .ToArray();
        return new(true, SanitizeType(parsed.Type), ParseExpiry(parsed.ExpiresAt), parsed.FirstActivation, null, when,
            SanitizeTicketUrl(parsed.TicketUrl), SanitizeUsername(parsed.DiscordUsername), roles,
            parsed.DisabledOptimizationIds?.Where(id => Regex.IsMatch(id, @"^[a-z0-9._-]{2,64}$", RegexOptions.CultureInvariant)).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray(),
            parsed.StaffPermissions?.Where(id => Regex.IsMatch(id, @"^[a-z0-9._-]{2,64}$", RegexOptions.CultureInvariant)).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray());
    }

    public static Uri BuildEndpoint()
        => new(new Uri(DefaultServiceAddress, UriKind.Absolute), "/api/v1/desktop/license/redeem");

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, int maximumBytes, CancellationToken cancellationToken)
    {
        var contentLength = response.Content.Headers.ContentLength;
        if (contentLength.HasValue && contentLength.Value > maximumBytes) throw new InvalidDataException("La réponse du serveur de licence est trop volumineuse.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[2048];
        while (true)
        {
            var count = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            if (buffer.Length + count > maximumBytes) throw new InvalidDataException("La réponse du serveur de licence est trop volumineuse.");
            buffer.Write(chunk, 0, count);
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static DateTimeOffset? ParseExpiry(string? value)
        => DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var expiry) ? expiry : null;
    private static string? SanitizeType(string? type) => type is "one_time" or "week" or "month" or "lifetime" ? type : null;
    private static string? SanitizeUsername(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, 64)];
    private static string? SanitizeTicketUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "discord.com") return null;
        return Regex.IsMatch(uri.AbsolutePath, @"/channels/\d+/\d+/?$", RegexOptions.CultureInvariant) ? uri.ToString() : null;
    }
    private static string? SanitizeError(string? error) => error is "invalid_key" or "revoked" or "hwid_mismatch" or "already_used" or "expired" or "missing_client_role" or "invalid_request" or "license_service_unavailable" or "redirect_rejected" or "invalid_server_response" ? error : "license_rejected";

    public void Dispose() { if (_ownsClient) _http.Dispose(); }

    private sealed record DiscordRole([property: JsonPropertyName("id")] string? Id, [property: JsonPropertyName("name")] string? Name);
    private sealed record ApiResponse(
        bool Ok,
        string? Type,
        [property: JsonPropertyName("expires_at")] string? ExpiresAt,
        [property: JsonPropertyName("first_activation")] bool FirstActivation,
        string? Error,
        [property: JsonPropertyName("ticket_url")] string? TicketUrl,
        [property: JsonPropertyName("discord_username")] string? DiscordUsername,
        [property: JsonPropertyName("discord_roles")] List<DiscordRole>? DiscordRoles,
        [property: JsonPropertyName("disabled_optimization_ids")] List<string>? DisabledOptimizationIds,
        [property: JsonPropertyName("staff_permissions")] List<string>? StaffPermissions);
}
