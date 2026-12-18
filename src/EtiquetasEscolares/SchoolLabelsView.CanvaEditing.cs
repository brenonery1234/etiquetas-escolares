using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView
{
    private readonly Dictionary<string, string> studentCanvaDesigns = new();

    private void EditStudentCanva(object sender, RoutedEventArgs e) => Ready = EditStudentCanvaAsync();
    private void RefreshStudentCanva(object sender, RoutedEventArgs e) => Ready = RefreshStudentCanvaAsync();

    private async Task<string> StudentCanvaDesignAsync(SchoolCanvaAutofill canva,
        SchoolLabelFormat format, CancellationToken ct)
    {
        if (studentCanvaDesigns.TryGetValue(format.Id, out var saved)) return saved;
        var entry = ActiveCatalogEntry;
        var link = entry?.ModelUrls?.GetValueOrDefault(format.Id);
        if (link is null)
            throw new RuleException("Personalize este formato no Canva antes de editar a arte do aluno.");
        var id = SchoolCanvaAutofill.DesignId(link);
        var request = Request();
        // Older drafts already contain the personalized design ID in their job checkpoint.
        var requests = format.Id == "mini" && !string.IsNullOrWhiteSpace(request.ShortName)
            ? new[] { request with { Name = request.ShortName }, request }
            : new[] { request };
        foreach (var candidate in requests)
        {
            var fields = await canva.FieldsAsync(id, candidate, ct);
            var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { id, fields })));
            var path = Path.Combine(session, $"{format.Id}-canva-{key}.json");
            if (!File.Exists(path)) continue;
            var jobs = JsonSerializer.Deserialize<SchoolCanvaAutofill.Jobs>(File.ReadAllBytes(path));
            if (jobs?.DesignId is not { } design) continue;
            _ = SchoolCanvaAutofill.DesignId("https://www.canva.com/design/" + design + "/edit");
            studentCanvaDesigns[format.Id] = design;
            SaveDraft();
            return design;
        }
        throw new RuleException("Este formato foi importado sem vínculo com uma arte do aluno no Canva. Cadastre ou gere a cópia personalizada para usar a atualização automática.");
    }

    internal async Task EditStudentCanvaAsync()
    {
        if (busy || disposed || !UsesCanva || !finalModels.ContainsKey(Choice(ModelBox))) return;
        busy = true;
        cancellation = new CancellationTokenSource();
        UpdateButtons();
        try
        {
            var format = SchoolLabelFormats.Get(Choice(ModelBox));
            var canva = new SchoolCanvaAutofill(SchoolCanvaConnection.Http, SchoolCanvaConnection.AccessAsync);
            var design = await StudentCanvaDesignAsync(canva, format, cancellation.Token);
            OpenCanvaUrl("https://www.canva.com/design/" + design + "/edit");
            FeedbackText.Text = $"Edite {FormatLabel(format)} no Canva. Aguarde salvar e clique em Atualizar do Canva nesta Central.";
        }
        catch (OperationCanceledException) { FeedbackText.Text = "Abertura da arte cancelada."; }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally
        {
            cancellation.Dispose(); cancellation = null; busy = false;
            if (!disposed) UpdateButtons();
        }
    }

    internal async Task RefreshStudentCanvaAsync()
    {
        if (busy || disposed || !UsesCanva || !finalModels.ContainsKey(Choice(ModelBox))) return;
        var format = SchoolLabelFormats.Get(Choice(ModelBox));
        busy = true;
        cancellation = new CancellationTokenSource();
        UpdateButtons();
        var download = Path.Combine(session, $"{format.Id}-refresh-{Guid.NewGuid():N}.png");
        var checkpoint = Path.ChangeExtension(download, ".json");
        var model = Path.Combine(session, $"{format.Id}-canva-{Guid.NewGuid():N}.png");
        try
        {
            FeedbackText.Text = $"Atualizando {FormatLabel(format)} com as alterações salvas no Canva...";
            var ct = cancellation.Token;
            var canva = new SchoolCanvaAutofill(SchoolCanvaConnection.Http, SchoolCanvaConnection.AccessAsync);
            var design = await StudentCanvaDesignAsync(canva, format, ct);
            var width = (int)Math.Round(format.WidthCm * 300 / 2.54m);
            await canva.ExportDesignAsync(design, width, download, checkpoint, ct);
            await Task.Run(() => WriteCanvaModel(download, model, format), ct);
            ct.ThrowIfCancellationRequested();
            if (disposed) return;
            approvedModels.Clear();
            InvalidatePreview();
            SaveComposedModel(format, model);
            FeedbackText.Text = "Arte atualizada do Canva. Confira os cinco formatos e aprove novamente antes de montar a grade e a faca.";
        }
        catch (OperationCanceledException) { FeedbackText.Text = "Atualização cancelada. A prévia anterior continua salva."; }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally
        {
            if (File.Exists(download)) File.Delete(download);
            if (File.Exists(checkpoint)) File.Delete(checkpoint);
            cancellation.Dispose(); cancellation = null; busy = false;
            if (!disposed) { ShowModels(); ShowModelStatus(); UpdateButtons(); }
        }
    }
}
