using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Calls the existing VAYRON desktop redemption endpoint without redirects or credential-bearing URLs.</summary>
public sealed class LicenseApiClient : IDisposable
{
    public const string DefaultServiceAddress = "https://node.waifly.com:27314";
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

    public async Task<LicenseStatus> RedeemAsync(string siteAddress, string licenseKey, string deviceHash, CancellationToken cancellationToken = default)
    {
        var endpoint = BuildEndpoint(siteAddress);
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
        return new(true, SanitizeType(parsed.Type), ParseExpiry(parsed.ExpiresAt), parsed.FirstActivation, null, when, SanitizeTicketUrl(parsed.TicketUrl));
    }

    public static Uri BuildEndpoint(string siteAddress)
    {
        if (!Uri.TryCreate((siteAddress ?? "").Trim(), UriKind.Absolute, out var baseUri)
            || !string.IsNullOrEmpty(baseUri.UserInfo)
            || !string.IsNullOrEmpty(baseUri.Query)
            || !string.IsNullOrEmpty(baseUri.Fragment)
            || !string.Equals(baseUri.AbsolutePath, "/", StringComparison.Ordinal))
            throw new ArgumentException("Saisis uniquement l’adresse HTTPS du site VAYRON (sans chemin, paramètres ou identifiants).", nameof(siteAddress));
        var isLoopback = baseUri.IsLoopback;
        if (!string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !(isLoopback && string.Equals(baseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Cette adresse HTTP publique n’est pas sûre pour une clé de licence. Aucune clé ni empreinte n’a été envoyée à Supabase. Configure d’abord HTTPS sur le site, puis saisis son adresse en https://… (HTTP reste réservé à localhost pour les tests).", nameof(siteAddress));
        return new Uri(baseUri, "/api/v1/desktop/license/redeem");
    }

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
    private static string? SanitizeTicketUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "discord.com") return null;
        return Regex.IsMatch(uri.AbsolutePath, @"^/channels/\d+/\d+/?$", RegexOptions.CultureInvariant) ? uri.ToString() : null;
    }
    private static string? SanitizeError(string? error) => error is "invalid_key" or "revoked" or "hwid_mismatch" or "already_used" or "expired" or "missing_client_role" or "invalid_request" or "license_service_unavailable" or "redirect_rejected" or "invalid_server_response" ? error : "license_rejected";

    public void Dispose() { if (_ownsClient) _http.Dispose(); }

    private sealed record ApiResponse(
        bool Ok,
        string? Type,
        [property: JsonPropertyName("expires_at")] string? ExpiresAt,
        [property: JsonPropertyName("first_activation")] bool FirstActivation,
        string? Error,
        [property: JsonPropertyName("ticket_url")] string? TicketUrl);
}
