using System.Net.Http;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

public sealed record SchoolLabelFormat(string Id, string Name, decimal WidthCm, decimal HeightCm,
    int ApiWidth, int ApiHeight, int CountPerInitialKit);

public static class SchoolLabelFormats
{
    public static readonly SchoolLabelFormat[] All =
    [
        new("grande", "Grande · 7 × 4 cm", 7, 4, 1536, 1024, 4),
        new("media", "Média · 5 × 2 cm", 5, 2, 1536, 1024, 8),
        new("redonda", "Redonda · Ø 3,5 cm", 3.5m, 3.5m, 1024, 1024, 4),
        new("fina", "Fina · 4 × 0,8 cm", 4, .8m, 1536, 1024, 14),
        new("mini", "Mini · 2,5 × 0,8 cm", 2.5m, .8m, 1536, 1024, 20)
    ];

    public static SchoolLabelFormat Get(string id) => All.Single(f => f.Id == id);

    public static string CatalogLabel(string id) => id switch
    {
        "grande" => "Caderno e agenda · 7 × 4 cm",
        "media" => "Estojo e régua · 5 × 2 cm",
        "redonda" => "Potes e tampas · Ø 3,5 cm",
        "fina" => "Canetas e marcadores · 4 × 1,2 cm",
        "mini" => "Lápis e lápis de cor · 2,5 × 1 cm",
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
}

public interface ISchoolLabelModelAi
{
    Task<ArtworkAiImageResult> GenerateAsync(SchoolLabelFormat format, string referencePath,
        string guidance, CancellationToken cancellationToken);
}

public sealed class SchoolLabelsAi : ISchoolLabelModelAi, IDisposable
{
    private readonly OrderStore store;
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromMinutes(6) };

    public SchoolLabelsAi(string dataRoot) => store = new OrderStore(dataRoot);

    public async Task<ArtworkAiImageResult> GenerateAsync(SchoolLabelFormat format, string referencePath,
        string guidance, CancellationToken cancellationToken)
    {
        var preferences = store.ReadArtworkAiPreferences();
        if (!preferences.Enabled || !preferences.CorrectionEnabled)
            throw new RuleException("Ative geração de imagem nas configurações de IA do aplicativo.");
        var key = new ArtworkAiVault(store).Load();
        var source = await Task.Run(() => ArtworkAiRaster.Png(referencePath), cancellationToken);
        var ratio = format.Id == "fina"
            ? "A resposta da API e 3:2 e o formato fisico e muito estreito. Coloque TODO texto e elementos essenciais na faixa central, com folga vertical para o corte final."
            : format.Id == "redonda"
                ? "A etiqueta sera recortada em circulo; mantenha textos e elementos essenciais dentro do circulo com folga da borda."
                : "Mantenha textos e elementos essenciais afastados das bordas para o recorte final.";
        var prompt = $"Modelo: {format.Name}. Formato fisico final: {format.WidthCm} x {format.HeightCm} cm. " +
            $"Adapte a arte de referencia JA PRONTA para esse tamanho. Preserve o nome da crianca, turma, numeros e TODOS os textos exatamente como aparecem na referencia, sem acrescentar, traduzir ou trocar letras. " +
            $"Integre o texto ao desenho com a mesma linguagem visual; nao crie faixa branca ou painel generico para escrever o nome. {ratio} " +
            "Nao inclua faca ou marcas de corte. Saida: uma etiqueta plana completa, sem fotografia de produto ou cartela. " +
            (string.IsNullOrWhiteSpace(guidance) ? "" : "Ajuste pedido pelo operador: " + guidance.Trim());
        var client = new OpenAiArtworkClient(http, key);
        return await client.CorrectAsync(preferences.ImageModel, source, prompt,
            format.ApiWidth, format.ApiHeight, transparent: false, cancellationToken,
            schoolLabelDesign: true);
    }

    public void Dispose() => http.Dispose();
}
