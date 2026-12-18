using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView
{
    private static BitmapImage PngPreview(string path)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(Path.GetFullPath(path));
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void ShowModelStatus()
    {
        if (!initialized) return;
        var id = Choice(ModelBox);
        if (id.Length == 0) return;
        var format = SchoolLabelFormats.Get(id);
        SummaryText.Text = finalModels.Count == SchoolLabelFormats.All.Length
            ? approvedModels.Count == SchoolLabelFormats.All.Length
                ? "Cinco formatos aprovados. Monte a grade e a faca."
                : "Confira nome, letras e informações nos cinco formatos. Refaça qualquer modelo errado antes de aprovar o conjunto."
            : $"{FormatLabel(format)}: {(finalModels.ContainsKey(id) ? "pronto" : "pendente")}. " +
                (UsesCanva ? "Importe os formatos restantes." : "Gere os formatos restantes.");
    }

    private void ShowModels()
    {
        if (!initialized) return;
        var allReady = finalModels.Count == SchoolLabelFormats.All.Length &&
            SchoolLabelFormats.All.All(format => finalModels.TryGetValue(format.Id, out var path) && File.Exists(path));
        AllModelsPanel.Visibility = allReady ? Visibility.Visible : Visibility.Collapsed;
        ModelPreviewImage.Visibility = allReady ? Visibility.Collapsed : Visibility.Visible;
        if (!allReady) return;
        AllModelsGrid.Children.Clear();
        foreach (var format in SchoolLabelFormats.All)
        {
            var item = new StackPanel { Width = 290 };
            item.Children.Add(new TextBlock { Text = FormatLabel(format), FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            item.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(6),
                Height = 175, Child = new Image { Source = PngPreview(finalModels[format.Id]), Stretch = Stretch.Uniform } });
            var selected = Choice(ModelBox) == format.Id;
            var card = new Button { Content = item, Tag = format.Id, Margin = new Thickness(6),
                Padding = new Thickness(7), BorderThickness = new Thickness(2),
                BorderBrush = selected ? Brushes.DodgerBlue : Brushes.Transparent,
                Background = selected ? new SolidColorBrush(Color.FromRgb(235, 245, 255)) : Brushes.Transparent,
                ToolTip = "Selecionar " + FormatLabel(format), IsEnabled = !busy };
            System.Windows.Automation.AutomationProperties.SetName(card, "Selecionar " + FormatLabel(format));
            card.Click += (_, _) =>
            {
                if (busy || disposed) return;
                ModelBox.SelectedIndex = Array.FindIndex(SchoolLabelFormats.All, value => value.Id == format.Id);
            };
            AllModelsGrid.Children.Add(card);
        }
    }

    private void ModelSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        var id = Choice(ModelBox);
        ModelPreviewImage.Source = finalModels.TryGetValue(id, out var path) && File.Exists(path)
            ? PngPreview(path) : null;
        ModelStage.Visibility = Visibility.Visible;
        AssemblyStage.Visibility = Visibility.Collapsed;
        ReviewBox.Visibility = PdfActions.Visibility = Visibility.Collapsed;
        ShowModels(); ShowModelStatus(); UpdateButtons();
    }

    private void GenerateModel(object sender, RoutedEventArgs e)
    {
        if (UsesCanva) ImportCanvaFormat();
        else Ready = GenerateSelectedModelAsync();
    }
    private void GenerateAllModels(object sender, RoutedEventArgs e) =>
        Ready = UsesCanva ? GenerateCanvaModelsAsync() : GenerateAllModelsAsync();

    public async Task GenerateAllModelsAsync()
    {
        if (busy || disposed || UsesCanva) return;
        SchoolLabelsRequest request;
        try { request = Request(); }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); return; }
        if (SchoolLabelFormats.All.All(format => finalModels.ContainsKey(format.Id)))
        {
            ShowModels(); FeedbackText.Text = "Os cinco modelos já estão gerados. Confira e aprove o conjunto.";
            return;
        }
        InvalidatePreview();
        busy = true; cancellation = new(); UpdateButtons();
        var completed = 0;
        SchoolLabelFormat? current = null;
        try
        {
            foreach (var format in SchoolLabelFormats.All)
            {
                if (finalModels.ContainsKey(format.Id)) continue;
                current = format;
                cancellation.Token.ThrowIfCancellationRequested();
                ModelBox.SelectedIndex = Array.FindIndex(SchoolLabelFormats.All, item => item.Id == format.Id);
                FeedbackText.Text = $"Gerando {FormatLabel(format)} · {completed + 1} de 5.";
                if (rawModels.TryGetValue(format.Id, out var raw) && File.Exists(raw))
                    await ComposeSelectedAsync(request, format, raw, cancellation.Token);
                else
                    await GenerateFormatAsync(request, format, cancellation.Token);
                if (disposed) return;
                completed++;
                UpdateButtons();
            }
            ModelBox.SelectedIndex = 0;
            ShowModels(); FeedbackText.Text = "Cinco modelos prontos. Confira todos juntos e aprove o conjunto.";
        }
        catch (OperationCanceledException)
        {
            FeedbackText.Text = $"Geração cancelada após {completed} modelo(s). O rascunho guarda os concluídos.";
        }
        catch (Exception error)
        {
            var detail = UsesCatalog ? UserErrors.Explain(error) : ArtworkAiConnection.Explain(error);
            FeedbackText.Text = $"{(current is null ? "Modelos" : FormatLabel(current))}: {detail} {completed} modelo(s) concluído(s) no rascunho.";
        }
        finally
        {
            cancellation?.Dispose(); cancellation = null; busy = false;
            ShowModels(); ShowModelStatus(); UpdateButtons();
        }
    }

    public async Task GenerateSelectedModelAsync()
    {
        if (busy || disposed || UsesCanva) return;
        SchoolLabelsRequest request;
        SchoolLabelFormat format;
        try
        {
            request = Request(); format = SchoolLabelFormats.Get(Choice(ModelBox));
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); return; }
        InvalidatePreview();
        finalModels.Remove(format.Id); approvedModels.Remove(format.Id);
        approvedModels.Clear();
        ModelPreviewImage.Source = null;
        SaveDraft(); ShowModels();
        busy = true; cancellation = new(); UpdateButtons(); ShowModelStatus();
        FeedbackText.Text = UsesCatalog ? $"Montando {FormatLabel(format)}."
            : $"Gerando {format.Name} com IA. Uma solicitação pode ser cobrada...";
        try
        {
            await GenerateFormatAsync(request, format, cancellation.Token);
            FeedbackText.Text = $"{FormatLabel(format)}. Confira o conjunto ou refaça este formato.";
        }
        catch (OperationCanceledException) { FeedbackText.Text = "Geração cancelada."; }
        catch (Exception error) { FeedbackText.Text = UsesCatalog ? UserErrors.Explain(error) : ArtworkAiConnection.Explain(error); }
        finally
        {
            cancellation?.Dispose(); cancellation = null; busy = false;
            ShowModels(); ShowModelStatus(); UpdateButtons();
        }
    }

    private async Task GenerateFormatAsync(SchoolLabelsRequest request, SchoolLabelFormat format,
        CancellationToken token)
    {
        if (UsesCatalog)
        {
            var modelPath = await SchoolLabelsProcess.ComposeCatalogAsync(dataRoot, session, request, format, token);
            SaveComposedModel(format, modelPath);
            return;
        }
        var candidate = await modelAi.GenerateAsync(format, request.PhotoPath,
            GuidanceBox.Text.Trim(), token);
        ArtworkAiRaster.ValidateResult(candidate.Bytes);
        var size = ArtworkAiImages.ValidatePng(candidate.Bytes);
        if (size.Width != format.ApiWidth || size.Height != format.ApiHeight)
            throw new RuleException("A IA devolveu um tamanho diferente do solicitado; candidato não aprovado.");
        Directory.CreateDirectory(session);
        var id = Guid.NewGuid().ToString("N");
        var raw = Path.Combine(session, $"{format.Id}-ia-{id}.png");
        await File.WriteAllBytesAsync(raw, candidate.Bytes, token);
        rawModels[format.Id] = raw;
        SaveDraft();
        var metadata = new { kind = format.Id, model = candidate.Usage.Model,
            request_id = candidate.Usage.RequestId, source_sha256 = request.PhotoSha256,
            created_utc = DateTimeOffset.UtcNow };
        await File.WriteAllTextAsync(Path.Combine(session, $"{format.Id}-ia-{id}.json"),
            JsonSerializer.Serialize(metadata), token);
        await ComposeSelectedAsync(request, format, raw, token);
    }

    private async Task ComposeSelectedAsync(SchoolLabelsRequest request, SchoolLabelFormat format,
        string raw, CancellationToken token)
    {
        var path = await SchoolLabelsProcess.ComposeAsync(dataRoot, session, request, format, raw, token);
        ArtworkAiRaster.ValidateResult(await File.ReadAllBytesAsync(path, token));
        SaveComposedModel(format, path);
    }

    private void SaveComposedModel(SchoolLabelFormat format, string path)
    {
        if (disposed) return;
        finalModels[format.Id] = path;
        SaveDraft();
        ShowModels();
        ModelPreviewImage.Source = PngPreview(path);
        ModelStage.Visibility = Visibility.Visible;
        AssemblyStage.Visibility = Visibility.Collapsed;
        ReviewBox.Visibility = PdfActions.Visibility = Visibility.Collapsed;
    }

    private void ApproveAllModels(object sender, RoutedEventArgs e) => ApproveAllModels();

    public void ApproveAllModels()
    {
        if (busy || disposed || finalModels.Count != SchoolLabelFormats.All.Length) return;
        try
        {
            var hashes = SchoolLabelFormats.All.ToDictionary(format => format.Id,
                format => Hash(finalModels[format.Id]));
            approvedModels.Clear();
            foreach (var pair in hashes) approvedModels[pair.Key] = pair.Value;
            File.WriteAllText(Path.Combine(session, "aprovacao-conjunto.json"),
                JsonSerializer.Serialize(new { models = hashes, source_sha256 = artHash,
                    approved_utc = DateTimeOffset.UtcNow }));
            SaveDraft();
            InvalidatePreview(); ShowModelStatus(); UpdateButtons();
            FeedbackText.Text = "Conjunto aprovado. Clique em Montar grade e faca.";
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }

    private void ConfigureAi(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        try
        {
            var store = new OrderStore(dataRoot);
            new ArtworkAiSettingsWindow(store) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        catch (Exception error) { FeedbackText.Text = ArtworkAiConnection.Explain(error); }
    }
}
