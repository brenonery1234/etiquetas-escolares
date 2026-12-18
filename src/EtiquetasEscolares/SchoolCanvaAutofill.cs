using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

internal sealed class SchoolCanvaAutofill(HttpClient http,
    Func<string?, CancellationToken, Task<string>> access)
{
    private const int MaxPng = 20 * 1024 * 1024;

    internal static string DesignId(string link)
    {
        var url = new Uri(link);
        var path = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var id = path.ElementAtOrDefault(1) == "editor"
            ? System.Web.HttpUtility.ParseQueryString(url.Query)["designId"] : path.ElementAtOrDefault(1);
        return SafeId(id);
    }

    private static string SafeId(string? id) =>
        id is { Length: > 0 } && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,120}\z")
            ? id : throw new RuleException("Identificador inválido no retorno ou link do Canva.");

    internal async Task<Dictionary<string, TextValue>> FieldsAsync(string designId,
        SchoolLabelsRequest order, CancellationToken ct)
    {
        var body = await RequestAsync($"designs/{designId}/dataset", null, ct);
        var fields = body.GetProperty("dataset");
        var words = order.Name.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var data = new Dictionary<string, TextValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields.EnumerateObject())
        {
            if (field.Value.GetProperty("type").GetString() != "text") continue;
            var value = field.Name.ToUpperInvariant() switch
            {
                "NOME" => order.Name,
                "NOME_CURTO" => order.ShortName.Length == 0 ? words[0] : order.ShortName,
                "PRIMEIRO_NOME" => words[0],
                "SOBRENOME" => words.ElementAtOrDefault(1) ?? " ",
                "TURMA" or "ANO" => order.ClassName.Length == 0 ? " " : order.ClassName,
                _ => null
            };
            if (value is not null) data.Add(field.Name, new TextValue("text", value));
        }
        if (!data.ContainsKey("NOME") && !data.ContainsKey("NOME_CURTO") &&
            !(data.ContainsKey("PRIMEIRO_NOME") && data.ContainsKey("SOBRENOME")))
            throw new RuleException("O modelo ainda precisa dos rótulos de nome no Canva.");
        if (order.ClassName.Length > 0 && !data.ContainsKey("TURMA") && !data.ContainsKey("ANO"))
            throw new RuleException("O modelo ainda precisa do rótulo TURMA ou ANO no Canva.");
        return data;
    }

    internal sealed record TextValue(string Type, string Text);
    internal sealed record Jobs(string? AutofillId = null, string? DesignId = null, string? ExportId = null);

    internal async Task<string> ExportAsync(string designId, Dictionary<string, TextValue> data, string title,
        int width, string destination, string checkpoint, CancellationToken ct)
    {
        var jobs = File.Exists(checkpoint)
            ? JsonSerializer.Deserialize<Jobs>(File.ReadAllBytes(checkpoint)) ?? new Jobs() : new Jobs();
        void Persist(Jobs value)
        {
            jobs = value;
            var temp = checkpoint + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(temp, checkpoint, true);
        }

        if (jobs.DesignId is null)
        {
            var aut = jobs.AutofillId;
            if (aut is null)
            {
                var created = await RequestAsync("autofills",
                    new { type = "create_from_design", design_id = designId, data, title }, ct);
                aut = SafeId(created.GetProperty("job").GetProperty("id").GetString());
                Persist(jobs with { AutofillId = aut });
            }
            var filled = await WaitAsync("autofills", aut, () => Persist(new Jobs()), ct);
            var id = SafeId(filled.GetProperty("result").GetProperty("design").GetProperty("id").GetString());
            Persist(jobs with { DesignId = id });
        }
        if (jobs.ExportId is null)
        {
            var export = await RequestAsync("exports", new
            {
                design_id = jobs.DesignId, format = new { type = "png", width, pages = new[] { 1 }, export_quality = "pro" }
            }, ct);
            Persist(jobs with { ExportId = SafeId(export.GetProperty("job").GetProperty("id").GetString()) });
        }
        var result = await WaitAsync("exports", jobs.ExportId!, () => Persist(jobs with { ExportId = null }), ct);
        var urls = result.GetProperty("urls");
        if (urls.GetArrayLength() != 1 || !Uri.TryCreate(urls[0].GetString(), UriKind.Absolute, out var download) ||
            download.Scheme != "https" || !download.Host.EndsWith(".canva.com", StringComparison.OrdinalIgnoreCase))
            throw new RuleException("O Canva não devolveu um único PNG em domínio de exportação válido.");
        using var response = await http.GetAsync(download, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone)
            Persist(jobs with { ExportId = null });
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxPng)
            throw new RuleException($"Não foi possível baixar o PNG do Canva (HTTP {(int)response.StatusCode}).");
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(destination);
        var buffer = new byte[65536];
        var total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, ct)) != 0)
        {
            total += count;
            if (total > MaxPng) throw new RuleException("O PNG exportado pelo Canva excede 20 MB.");
            await output.WriteAsync(buffer.AsMemory(0, count), ct);
        }
        return jobs.DesignId!;
    }

    internal async Task ExportDesignAsync(string designId, int width, string destination,
        string checkpoint, CancellationToken ct)
    {
        File.WriteAllBytes(checkpoint, JsonSerializer.SerializeToUtf8Bytes(new Jobs(DesignId: SafeId(designId))));
        await ExportAsync(designId, new(), "", width, destination, checkpoint, ct);
    }

    private async Task<JsonElement> WaitAsync(string resource, string id, Action reset, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 45; attempt++)
        {
            var response = await RequestAsync($"{resource}/{SafeId(id)}", null, ct);
            var job = response.GetProperty("job");
            switch (job.GetProperty("status").GetString())
            {
                case "success": return job;
                case "failed":
                    reset();
                    var code = job.TryGetProperty("error", out var error) && error.TryGetProperty("code", out var value)
                        ? value.GetString() : "falha";
                    throw new RuleException($"O Canva não concluiu a {(resource == "exports" ? "exportação" : "personalização")} ({code}).");
                case "in_progress": break;
                default: throw new RuleException("O Canva retornou um status de geração desconhecido.");
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        throw new RuleException("O Canva ainda está montando este formato. Clique novamente para retomar.");
    }

    private async Task<JsonElement> RequestAsync(string path, object? body, CancellationToken ct)
    {
        string? rejected = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await access(rejected, ct);
            using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post,
                new Uri(SchoolCanvaConnection.Api, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                rejected = token;
                continue;
            }
            if (!response.IsSuccessStatusCode)
                throw new RuleException($"O Canva recusou a operação (HTTP {(int)response.StatusCode}). Confira a conexão e o acesso ao modelo.");
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            return json.RootElement.Clone();
        }
        throw new RuleException("Reconecte o Canva nesta Central.");
    }
}
