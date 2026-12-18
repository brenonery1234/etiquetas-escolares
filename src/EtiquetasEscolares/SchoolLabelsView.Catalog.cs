using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView
{
    private sealed record CatalogEntry(string Code, string Title, string Collection, string Theme,
        string? CanvaUrl = null, int SourcePage = 0, Dictionary<string, string>? ModelUrls = null);
    private readonly Dictionary<string, CatalogEntry> catalog = new(StringComparer.OrdinalIgnoreCase);

    private CatalogEntry? ActiveCatalogEntry => catalog.GetValueOrDefault(Choice(CatalogBox));
    private bool UsesCanva => ActiveCatalogEntry?.CanvaUrl is not null;

    private static bool IsCanvaDesign(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == "https" &&
        url.Host == "www.canva.com" && url.AbsolutePath.StartsWith("/design/", StringComparison.Ordinal);

    private static bool ValidCanvaModels(IReadOnlyDictionary<string, string> models) =>
        models.All(pair => IsCanvaDesign(pair.Value) &&
            SchoolLabelFormats.All.Any(format => format.Id == pair.Key));

    private string CanvaModelPath(string code) =>
        Path.Combine(dataRoot, "montagem-avulsa", "canva-modelos", code + ".json");

    private void LoadCatalogIndex()
    {
        LoadCatalogIndex("canva-index.json", true);
        LoadCatalogIndex("drive-index.json", false);
    }

    private void LoadCatalogIndex(string index, bool canva)
    {
        var path = Path.Combine(SchoolLabelsProcess.CatalogRoot, index);
        if (!File.Exists(path)) return;
        try
        {
            var entries = JsonSerializer.Deserialize<CatalogEntry[]>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                var validSource = canva
                    ? entry.Theme == entry.Code && entry.SourcePage > 0 && IsCanvaDesign(entry.CanvaUrl) &&
                        (entry.ModelUrls is null || ValidCanvaModels(entry.ModelUrls))
                    : entry.CanvaUrl is null &&
                        (entry.Theme == entry.Code || entry.Theme is "lilas" or "jardim" or "espaco");
                if (!Regex.IsMatch(entry.Code ?? "", canva ? "^C[FM][0-9]{2}$" : "^[FM][0-9]{2}$") ||
                    !validSource || string.IsNullOrWhiteSpace(entry.Title) || !codes.Add(entry.Code!))
                    throw new RuleException("O índice do catálogo tem códigos ou temas inconsistentes.");
            }
            foreach (var entry in entries)
            {
                catalog.Add(entry.Code, canva ? WithLocalCanvaModels(entry) : entry);
                CatalogBox.Items.Add(new ComboBoxItem { Tag = entry.Code, Content = $"{entry.Code} · {entry.Title}" });
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or RuleException)
        {
            FeedbackText.Text = $"O catálogo {(canva ? "do Canva" : "do Drive")} não pôde ser carregado. {UserErrors.Explain(error)}";
        }
    }

    private CatalogEntry WithLocalCanvaModels(CatalogEntry entry)
    {
        var path = CanvaModelPath(entry.Code);
        if (!File.Exists(path)) return entry;
        try
        {
            var models = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (models is null || !ValidCanvaModels(models))
                throw new RuleException("Link inválido nos modelos cadastrados.");
            return entry with { ModelUrls = models };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or RuleException)
        {
            FeedbackText.Text = $"{entry.Code} · {UserErrors.Explain(error)}";
            return entry;
        }
    }

    internal void SaveCanvaModels(IReadOnlyDictionary<string, string> models)
    {
        var entry = ActiveCatalogEntry;
        if (entry?.CanvaUrl is null || busy || disposed) return;
        if (!ValidCanvaModels(models))
            throw new RuleException("Cole links de designs do Canva nos formatos que já estiverem prontos.");
        var path = CanvaModelPath(entry.Code);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(models));
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        catalog[entry.Code] = entry with { ModelUrls = new Dictionary<string, string>(models) };
        UpdateCatalogFields();
        UpdateButtons();
    }

    public bool SelectCatalogCode(string code)
    {
        if (busy || disposed) return false;
        if (!catalog.TryGetValue(code.Trim(), out var entry))
        {
            FeedbackText.Text = "Código indisponível. Confira o PDF do catálogo.";
            return false;
        }
        CatalogBox.SelectedItem = CatalogBox.Items.OfType<ComboBoxItem>().Single(item =>
            (string)item.Tag == entry.Code);
        CatalogCodeBox.Text = entry.Code;
        return artPath is not null;
    }

    private void FindCatalogClicked(object sender, RoutedEventArgs e) => SelectCatalogCode(CatalogCodeBox.Text);

    private void CatalogCodeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SelectCatalogCode(CatalogCodeBox.Text);
    }
}
