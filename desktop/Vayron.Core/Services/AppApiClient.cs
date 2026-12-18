
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Vayron.Core.Services;

/// <summary>Client du flux Discord et des API de l'application VAYRON.</summary>
public sealed class AppApiClient : IDisposable
{
    // Adresse demandée pour le serveur VAYRON.
    // Attention : HTTP ne chiffre pas les jetons.
    public const string BaseAddress = "http://node.waifly.com:27314";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public AppApiClient(HttpClient? client = null)
    {
        if (client is not null)
        {
            _http = client;
            return;
        }

        _http = new HttpClient(
            new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        _ownsClient = true;
    }

    public async Task<DeviceStart> StartDiscordLoginAsync(
        string hwid,
        CancellationToken ct = default)
    {
        using var response = await _http.PostAsync(
            BaseAddress + "/api/app/auth/device/start",
            JsonContent(new { hwid }), ct).ConfigureAwait(false);

        using var doc = await ReadJsonAsync(response, ct)
            .ConfigureAwait(false);

        var root = doc.RootElement;
        EnsureSuccess(response, root);

        var verificationUrl = RequiredString(root, "verification_url");

        if (!Uri.TryCreate(
                verificationUrl,
                UriKind.Absolute,
                out var verificationUri)
            || verificationUri.Scheme != Uri.UriSchemeHttp
            || verificationUri.Host != "node.waifly.com"
            || verificationUri.AbsolutePath != "/app/link")
        {
            throw new InvalidDataException(
                "Le serveur a fourni une URL de connexion Discord non autorisée.");
        }

        return new DeviceStart(
            RequiredString(root, "device_code"),
            RequiredString(root, "user_code"),
            verificationUrl,
            root.TryGetProperty("expires_in", out var exp)
                ? exp.GetInt32()
                : 600,
            root.TryGetProperty("interval", out var interval)
                ? interval.GetInt32()
                : 3);
    }

    public async Task<DevicePoll> PollDiscordLoginAsync(
        string deviceCode,
        CancellationToken ct = default)
    {
        using var response = await _http.PostAsync(
            BaseAddress + "/api/app/auth/device/poll",
            JsonContent(new { device_code = deviceCode }), ct)
            .ConfigureAwait(false);

        using var doc = await ReadJsonAsync(response, ct)
            .ConfigureAwait(false);

        var root = doc.RootElement;
        EnsureSuccess(response, root);

        var status = root.TryGetProperty("status", out var st)
            ? st.GetString() ?? "unknown"
            : "unknown";

        var token = root.TryGetProperty("token", out var t)
            ? t.GetString()
            : null;

        var user = root.TryGetProperty("user", out var u)
            ? u
            : default;

        var username =
            user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty("username", out var un)
                ? un.GetString()
                : null;

        var userId =
            user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty("id", out var ui)
                ? ui.GetString()
                : null;

        return new DevicePoll(status, token, username, userId);
    }

    public async Task LogoutAsync(
        string token,
        CancellationToken ct = default)
    {
        using var doc = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/app/auth/logout",
            token,
            new { },
            ct).ConfigureAwait(false);
    }

    public async Task<JsonDocument> GetMeAsync(
        string token,
        CancellationToken ct = default)
        => await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/app/me",
            token,
            null,
            ct).ConfigureAwait(false);

    public async Task<JsonDocument> ActivateLicenseAsync(
        string token,
        string key,
        string hwid,
        string deviceName,
        CancellationToken ct = default)
        => await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/app/license/activate",
            token,
            new { key, hwid, device_name = deviceName },
            ct).ConfigureAwait(false);

    public async Task<JsonDocument> CheckLicenseAsync(
        string token,
        string hwid,
        CancellationToken ct = default)
        => await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/app/license/check",
            token,
            new { hwid },
            ct).ConfigureAwait(false);

    public async Task<JsonDocument> StaffGetAsync(
        string token,
        string path,
        CancellationToken ct = default)
        => await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/app" + path,
            token,
            null,
            ct).ConfigureAwait(false);

    public async Task<JsonDocument> StaffPostAsync(
        string token,
        string path,
        object payload,
        CancellationToken ct = default)
        => await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/app" + path,
            token,
            payload,
            ct).ConfigureAwait(false);

    public async Task<JsonDocument> StaffDeleteAsync(
        string token,
        string path,
        CancellationToken ct = default)
        => await SendAuthorizedAsync(
            HttpMethod.Delete,
            "/api/app" + path,
            token,
            null,
            ct).ConfigureAwait(false);

    private async Task<JsonDocument> SendAuthorizedAsync(
        HttpMethod method,
        string path,
        string token,
        object? payload,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(
            method,
            BaseAddress + path);

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        request.Headers.Accept.ParseAdd("application/json");

        if (payload is not null)
            request.Content = JsonContent(payload);

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            ct).ConfigureAwait(false);

        using var doc = await ReadJsonAsync(response, ct)
            .ConfigureAwait(false);

        EnsureSuccess(response, doc.RootElement);

        return JsonDocument.Parse(doc.RootElement.GetRawText());
    }

    private static StringContent JsonContent(object value)
        => new(
            JsonSerializer.Serialize(value, JsonOptions),
            Encoding.UTF8,
            "application/json");

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct)
            .ConfigureAwait(false);

        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new InvalidDataException(
                "Le serveur VAYRON a renvoyé une réponse JSON invalide.");
        }
    }

    private static void EnsureSuccess(
        HttpResponseMessage response,
        JsonElement root)
    {
        if (response.IsSuccessStatusCode)
            return;

        var error = root.TryGetProperty("error", out var value)
            ? value.GetString()
            : null;

        throw new AppApiException(
            error ?? "server_error",
            (int)response.StatusCode);
    }

    private static string RequiredString(
        JsonElement root,
        string name)
        => root.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String
            ? value.GetString()
                ?? throw new InvalidDataException(
                    "Champ serveur manquant : " + name)
            : throw new InvalidDataException(
                "Champ serveur manquant : " + name);

    public void Dispose()
    {
        if (_ownsClient)
            _http.Dispose();
    }
}

public sealed record DeviceStart(
    string DeviceCode,
    string UserCode,
    string VerificationUrl,
    int ExpiresIn,
    int Interval);

public sealed record DevicePoll(
    string Status,
    string? Token,
    string? Username,
    string? UserId);

public sealed class AppApiException(
    string errorCode,
    int statusCode)
    : Exception("Erreur API VAYRON : " + errorCode)
{
    public string ErrorCode { get; } = errorCode;
    public int StatusCode { get; } = statusCode;
}
