using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

internal static class SchoolCanvaConnection
{
    internal const string Callback = "http://127.0.0.1:38148/canva/";
    internal const string Scope = "design:content:read design:content:write design:meta:read";
    internal static readonly Uri Api = new("https://api.canva.com/rest/v1/");
    internal static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(45)
    };
    private static readonly SemaphoreSlim TokenGate = new(1, 1);
    private static readonly string Vault = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "EtiquetasEscolares", "canva-etiquetas.dat");

    internal sealed record Session(string ClientId, string Secret, string Access, string Refresh, DateTimeOffset Expires);

    internal static Session? Read()
    {
        if (!File.Exists(Vault)) return null;
        try
        {
            return JsonSerializer.Deserialize<Session>(
                ProtectedData.Unprotect(File.ReadAllBytes(Vault), null, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            throw new RuleException("A conexão Canva precisa ser refeita neste usuário do Windows.");
        }
    }

    private static void Save(Session value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Vault)!);
        var temp = Vault + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(value),
                null, DataProtectionScope.CurrentUser));
            File.Move(temp, Vault, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static async Task ConnectAsync(string clientId, string secret, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(secret))
            throw new RuleException("Informe o Client ID e o Client Secret do app Canva.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        var token = timeout.Token;
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var query = new Dictionary<string, string>
        {
            ["client_id"] = clientId, ["redirect_uri"] = Callback, ["state"] = state, ["scope"] = Scope,
            ["response_type"] = "code", ["code_challenge_method"] = "S256",
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
        };
        using var listener = new HttpListener();
        listener.Prefixes.Add(Callback);
        listener.Start();
        var url = "https://www.canva.com/api/oauth/authorize?" + string.Join("&",
            query.Select(pair => pair.Key + "=" + Uri.EscapeDataString(pair.Value)));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        while (true)
        {
            var context = await listener.GetContextAsync().WaitAsync(token);
            var received = context.Request.QueryString;
            var valid = context.Request.HttpMethod == "GET" &&
                context.Request.Url?.AbsolutePath == "/canva/" &&
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(received["state"] ?? ""),
                    Encoding.UTF8.GetBytes(state));
            if (!valid)
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                continue;
            }
            try
            {
                if (received["code"] is not { Length: > 0 } code || received["error"] is not null)
                    throw new RuleException("O Canva não concedeu autorização. Faça a conexão novamente.");
                await TokenGate.WaitAsync(token);
                try
                {
                    var session = await ExchangeAsync(clientId, secret, new Dictionary<string, string>
                    {
                        ["grant_type"] = "authorization_code", ["code"] = code,
                        ["code_verifier"] = verifier, ["redirect_uri"] = Callback
                    }, token);
                    Save(session);
                }
                finally { TokenGate.Release(); }
                await RespondAsync(context, "Canva conectado. Volte à Central de Produção.");
                return;
            }
            catch
            {
                await RespondAsync(context, "A conexão não foi concluída. Veja o aviso no aplicativo.");
                throw;
            }
        }
    }

    internal static async Task<string> AccessAsync(string? rejected, CancellationToken ct)
    {
        await TokenGate.WaitAsync(ct);
        try
        {
            var session = Read() ?? throw new RuleException("Conecte o Canva uma vez nesta Central.");
            if (session.Access != rejected && session.Expires > DateTimeOffset.UtcNow.AddMinutes(2))
                return session.Access;
            var next = await ExchangeAsync(session.ClientId, session.Secret, new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["refresh_token"] = session.Refresh
            }, ct);
            Save(next);
            return next.Access;
        }
        finally { TokenGate.Release(); }
    }

    private static async Task<Session> ExchangeAsync(string clientId, string secret,
        Dictionary<string, string> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Api, "oauth/token"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(clientId + ":" + secret)));
        request.Content = new FormUrlEncodedContent(form);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var reason = await OAuthFailureAsync(response, ct);
            throw new RuleException($"O Canva recusou a conexão (HTTP {(int)response.StatusCode}{reason}).");
        }
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var value = json.RootElement;
        return new Session(clientId, secret, value.GetProperty("access_token").GetString()!,
            value.GetProperty("refresh_token").GetString()!,
            DateTimeOffset.UtcNow.AddSeconds(value.GetProperty("expires_in").GetInt32()));
    }

    private static async Task<string> OAuthFailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            var body = json.RootElement;
            var code = body.TryGetProperty("code", out var error) ? error.GetString() : null;
            if (code is null || !Regex.IsMatch(code, @"\A[a-z_]{2,50}\z")) return "";
            var message = body.TryGetProperty("message", out var detail) ? detail.GetString() ?? "" : "";
            var field = Regex.Match(message,
                @"\b(?:code_verifier|code_challenge|redirect_uri|client_secret|client_id|grant_type|authorization code|refresh token|scope)\b",
                RegexOptions.IgnoreCase);
            return " · " + code + (field.Success ? " · " + field.Value : "");
        }
        catch (JsonException) { return ""; }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task RespondAsync(HttpListenerContext context, string message)
    {
        context.Response.ContentType = "text/plain; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "no-store";
        try { await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(message)); }
        catch (IOException) { }
        finally { context.Response.Close(); }
    }
}
