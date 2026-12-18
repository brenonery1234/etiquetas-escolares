using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CentralProducao.Core;
using Microsoft.Win32;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView : UserControl, IDisposable
{
    private readonly string dataRoot;
    private string session;
    private readonly string folderPreference;
    private readonly ISchoolLabelModelAi modelAi;
    private readonly bool ownsModelAi;
    private string? artPath, artHash, preparedPath, preparedFingerprint;
    private CancellationTokenSource? cancellation;
    private bool initialized, disposed, busy, saved;
    private int preparedPages, currentPage;
    private readonly HashSet<int> reviewedPages = [];
    private readonly Dictionary<string, string> rawModels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> finalModels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> approvedModels = new(StringComparer.Ordinal);

    public Task Ready { get; private set; } = Task.CompletedTask;
    public bool IsBusy => busy;

    public SchoolLabelsView(string root, ISchoolLabelModelAi? imageGenerator = null)
    {
        dataRoot = Path.GetFullPath(root);
        session = NewDraftPath();
        modelAi = imageGenerator ?? new SchoolLabelsAi(dataRoot);
        ownsModelAi = imageGenerator is null;
        folderPreference = Path.Combine(dataRoot, "montagem-avulsa", "etiquetas-escolares-saida.json");
        InitializeComponent();
        LoadCatalogIndex();
        FolderBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Etiquetas Escolares");
        try
        {
            if (File.Exists(folderPreference))
                FolderBox.Text = JsonSerializer.Deserialize<string>(File.ReadAllText(folderPreference)) ?? FolderBox.Text;
        }
        catch (JsonException) { }
        initialized = true;
        DraftPathText.Text = "Rascunho: " + session;
        UpdateComposition(); UpdateButtons();
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string Choice(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
    private string CatalogTheme => ActiveCatalogEntry?.Theme ?? Choice(CatalogBox);
    private bool UsesCatalog => CatalogTheme.Length > 0;
    private string FormatLabel(SchoolLabelFormat format) =>
        UsesCatalog ? SchoolLabelFormats.CatalogLabel(format.Id) : format.Name;
    private int SelectedKit => int.TryParse(Choice(KitBox), out var kit) ? kit : 100;
    private string NewDraftPath() => Path.Combine(dataRoot, "montagem-avulsa",
        "etiquetas-escolares-rascunhos", Guid.NewGuid().ToString("N"));

    private void UpdateComposition()
    {
        if (!initialized) return;
        var scale = SelectedKit / 50;
        KitCompositionText.Text = UsesCatalog
            ? $"{4 * scale} caderno · {8 * scale} estojo · {4 * scale} potes · {14 * scale} canetas · {20 * scale} lápis"
            : $"{20 * scale} mini 2,5 × 0,8 · {14 * scale} finas 4 × 0,8 · " +
            $"{8 * scale} médias 5 × 2 · {4 * scale} grandes 7 × 4 · {4 * scale} redondas Ø 3,5 cm";
    }

    private void UpdateCatalogFields()
    {
        var on = UsesCatalog;
        CatalogCodeBox.Text = ActiveCatalogEntry?.Code ?? "";
        CatalogFields.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CanvaFields.Visibility = UsesCanva ? Visibility.Visible : Visibility.Collapsed;
        var savedCanvaModels = ActiveCatalogEntry?.ModelUrls?.Count ?? 0;
        CanvaSourceText.Text = UsesCanva
            ? $"Página {ActiveCatalogEntry!.SourcePage} · {savedCanvaModels} de 5 modelos cadastrados. " +
                (savedCanvaModels == 5 ? "Personalize a partir dos modelos salvos." : "Prepare e cadastre os formatos quando chegar um pedido.")
            : "";
        ManualArtFields.Visibility = AiFields.Visibility = AiSettingsButton.Visibility = AiGenerationNote.Visibility =
            on ? Visibility.Collapsed : Visibility.Visible;
        GenerateAllButton.Content = UsesCanva ? "Personalizar os 5 modelos no Canva"
            : on ? "Montar os 5 modelos do tema" : "Gerar os 5 modelos com IA";
        GenerateModelButton.Content = UsesCanva ? "Importar PNG deste formato"
            : on ? "Refazer este formato" : "Gerar este modelo com IA";
        foreach (var item in ModelBox.Items.OfType<ComboBoxItem>())
            item.Content = FormatLabel(SchoolLabelFormats.Get((string)item.Tag));
        UpdateComposition();
    }

    private void CatalogSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || busy || disposed || restoringDraft) return;
        session = NewDraftPath();
        DraftPathText.Text = "Rascunho: " + session;
        artPath = artHash = null;
        rawModels.Clear(); finalModels.Clear(); studentCanvaDesigns.Clear(); approvedModels.Clear();
        ModelPreviewImage.Source = null;
        ArtNameText.Text = "Nenhuma arte escolhida";
        UpdateCatalogFields();
        InvalidatePreview();
        ShowModels();
        FeedbackText.Text = "Envie a arte pronta para adaptar aos cinco formatos.";
        if (!UsesCatalog) return;
        try
        {
            var reference = Path.Combine(SchoolLabelsProcess.CatalogRoot, CatalogTheme, "01.png");
            if (!File.Exists(reference)) reference = Path.Combine(SchoolLabelsProcess.CatalogRoot, "referencia.png");
            Directory.CreateDirectory(session);
            var copy = Path.Combine(session, "arte-tema.png");
            File.Copy(reference, copy);
            artHash = Hash(copy);
            artPath = copy;
            ModelPreviewImage.Source = PngPreview(copy);
            FeedbackText.Text = UsesCanva
                ? $"{ActiveCatalogEntry!.Code} · página {ActiveCatalogEntry.SourcePage}. Importe as artes personalizadas do Canva."
                : ActiveCatalogEntry is { } entry
                ? $"{entry.Code} · {entry.Title}. Preencha nome e turma."
                : "Preencha nome e turma e monte os cinco modelos.";
            SaveDraft();
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally { ShowModelStatus(); UpdateButtons(); }
    }

    private void UpdateButtons()
    {
        if (!initialized) return;
        foreach (var field in new Control[] { KitBox, CatalogBox, CatalogCodeBox, FindCatalogButton, NameBox, ShortNameBox, ClassBox, ModelBox,
            JobBox, ChooseArtButton, ClearArtButton, ChooseFolderButton, ConfigurePythonButton,
            GuidanceBox, AiSettingsButton, OpenDraftButton, NewButton, OpenCanvaButton, OpenCanvaModelButton,
            EditCanvaModelsButton, ConnectCanvaButton, EditStudentCanvaButton, RefreshCanvaButton })
            field.IsEnabled = !busy;
        var selected = Choice(ModelBox);
        ParentProofButton.IsEnabled = !busy && SchoolLabelFormats.All.All(format =>
            finalModels.TryGetValue(format.Id, out var proofPath) && File.Exists(proofPath));
        foreach (var card in AllModelsGrid.Children.OfType<Button>()) card.IsEnabled = !busy;
        OpenCanvaModelButton.Visibility = ActiveCatalogEntry?.ModelUrls?.ContainsKey(selected) == true
            ? Visibility.Visible : Visibility.Collapsed;
        EditStudentCanvaButton.Visibility = RefreshCanvaButton.Visibility = UsesCanva
            ? Visibility.Visible : Visibility.Collapsed;
        EditStudentCanvaButton.IsEnabled = RefreshCanvaButton.IsEnabled =
            !busy && UsesCanva && finalModels.ContainsKey(selected);
        var viewingKit = preparedPath is not null;
        StageTitle.Text = viewingKit ? "Prévia do kit: impressão e faca" : "Confira os 5 modelos";
        ApproveAllButton.Visibility = PreviewButton.Visibility =
            viewingKit ? Visibility.Collapsed : Visibility.Visible;
        GenerateAllButton.Visibility = viewingKit ? Visibility.Collapsed : Visibility.Visible;
        ImportCanvaButton.Visibility = !viewingKit && UsesCanva ? Visibility.Visible : Visibility.Collapsed;
        var canGenerate = !busy && artPath is not null && (!UsesCatalog || NameBox.Text.Trim().Length > 0);
        ImportCanvaButton.IsEnabled = canGenerate;
        GenerateAllButton.IsEnabled = canGenerate && (!UsesCanva || ActiveCatalogEntry?.ModelUrls?.Count == 5) &&
            SchoolLabelFormats.All.Any(format => !finalModels.ContainsKey(format.Id));
        GenerateModelButton.IsEnabled = canGenerate;
        ApproveAllButton.IsEnabled = !busy && finalModels.Count == SchoolLabelFormats.All.Length &&
            approvedModels.Count != SchoolLabelFormats.All.Length;
        PreviewButton.IsEnabled = !busy && approvedModels.Count == SchoolLabelFormats.All.Length;
        PreviousPageButton.Visibility = NextPageButton.Visibility =
            preparedPath is not null && preparedPages > 1 ? Visibility.Visible : Visibility.Collapsed;
        PageText.Visibility = preparedPath is not null ? Visibility.Visible : Visibility.Collapsed;
        PreviousPageButton.IsEnabled = !busy && preparedPath is not null && currentPage > 0;
        NextPageButton.IsEnabled = !busy && preparedPath is not null && currentPage + 1 < preparedPages;
        ReviewBox.IsEnabled = !busy && preparedPath is not null && reviewedPages.Count == preparedPages;
        SaveButton.IsEnabled = !busy && preparedPath is not null && reviewedPages.Count == preparedPages &&
            ReviewBox.IsChecked == true && !saved;
        OpenPrintButton.IsEnabled = OpenCutButton.IsEnabled = OpenNativeCutButton.IsEnabled = OpenImportCutButton.IsEnabled = !busy && preparedPath is not null;
        CancelButton.Visibility = busy && cancellation is not null ? Visibility.Visible : Visibility.Collapsed;
        ModelStatusText.Text = $"{approvedModels.Count} de 5 aprovados · " +
            string.Join(" · ", SchoolLabelFormats.All.Select(format =>
                FormatLabel(format).Split(' ')[0] + ": " + (approvedModels.ContainsKey(format.Id) ? "aprovado" :
                    finalModels.ContainsKey(format.Id) ? "conferir" : rawModels.ContainsKey(format.Id) ? "atualizar nome" : "pendente")));
    }

    private void InvalidatePreview()
    {
        if (!initialized || busy) return;
        preparedPath = preparedFingerprint = null;
        preparedPages = currentPage = 0; reviewedPages.Clear(); PageText.Text = "";
        saved = false;
        ReviewBox.IsChecked = false;
        PrintPreviewImage.Source = CutPreviewImage.Source = null;
        SummaryText.Text = "";
        ModelStage.Visibility = Visibility.Visible;
        AssemblyStage.Visibility = Visibility.Collapsed;
        ReviewBox.Visibility = PdfActions.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }

    private void SettingsChanged(object sender, TextChangedEventArgs e)
    {
        if (!initialized || restoringDraft) return;
        InvalidatePreview();
        if (sender != JobBox)
        {
            finalModels.Clear(); studentCanvaDesigns.Clear(); approvedModels.Clear(); ModelPreviewImage.Source = null;
            ShowModels(); ShowModelStatus(); UpdateButtons();
        }
        SaveDraft();
    }
    private void SettingsSelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (restoringDraft) return; UpdateComposition(); InvalidatePreview(); SaveDraft(); }
    private void ReviewChanged(object sender, RoutedEventArgs e) => UpdateButtons();

    private SchoolLabelsRequest Request()
    {
        if (artPath is null || artHash is null) throw new RuleException("Escolha a arte aprovada pelo cliente.");
        if (UsesCatalog)
        {
            var name = NameBox.Text.Trim();
            if (name.Length == 0) throw new RuleException("Informe o nome da criança.");
            return new SchoolLabelsRequest(name, ShortNameBox.Text.Trim(), ClassBox.Text.Trim(),
                JobBox.Text.Trim(), CatalogTheme, SelectedKit, artPath, artHash, true,
                CatalogCode: ActiveCatalogEntry?.Code);
        }
        return new SchoolLabelsRequest("Arte enviada", "", "", JobBox.Text.Trim(),
            "arte-aprovada", SelectedKit, artPath, artHash, true);
    }

    private SchoolLabelsRequest FinalRequest() => Request() with
    {
        ModelPaths = new Dictionary<string, string>(finalModels, StringComparer.Ordinal),
        ModelSha256 = new Dictionary<string, string>(approvedModels, StringComparer.Ordinal)
    };

    private static string Fingerprint(SchoolLabelsRequest request) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request))));

    private void ChooseArt(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Arte aprovada pelo cliente",
            Filter = "Imagem JPG ou PNG|*.jpg;*.jpeg;*.jfif;*.png", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) Ready = LoadArtAsync(picker.FileName);
    }

    public async Task LoadArtAsync(string path)
    {
        if (disposed || busy || UsesCatalog) return;
        if (artPath is not null)
        {
            session = NewDraftPath();
            DraftPathText.Text = "Rascunho: " + session;
        }
        busy = true; UpdateButtons();
        try
        {
            var result = await Task.Run(() =>
            {
                if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".jfif") ||
                    !File.Exists(path) || new FileInfo(path).Length is <= 0 or > 64 * 1024 * 1024)
                    throw new RuleException("Escolha JPG ou PNG de até 64 MB.");
                var info = BannerAssemblies.Inspect(path);
                if (info.Width * info.Height > 64_000_000) throw new RuleException("Imagem excede 64 milhões de pixels.");
                Directory.CreateDirectory(session);
                var copy = Path.Combine(session, "arte-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
                File.Copy(path, copy);
                return (copy, hash: Hash(copy));
            });
            if (disposed) return;
            artPath = result.copy; artHash = result.hash;
            rawModels.Clear(); finalModels.Clear(); studentCanvaDesigns.Clear(); approvedModels.Clear();
            ArtNameText.Text = Path.GetFileName(path);
            ShowModels(); ShowModelStatus();
            FeedbackText.Text = "Arte carregada. Gere os cinco formatos com IA.";
            SaveDraft();
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally
        {
            busy = false; InvalidatePreview(); UpdateButtons();
        }
    }

    private void ClearArt(object sender, RoutedEventArgs e)
    {
        session = NewDraftPath(); DraftPathText.Text = "Rascunho: " + session;
        artPath = artHash = null;
        rawModels.Clear(); finalModels.Clear(); studentCanvaDesigns.Clear(); approvedModels.Clear();
        ArtNameText.Text = "Nenhuma arte escolhida";
        ModelPreviewImage.Source = null; ShowModels(); ShowModelStatus(); InvalidatePreview(); UpdateButtons();
        SaveDraft();
    }

    private void GeneratePreview(object sender, RoutedEventArgs e) => Ready = PrepareAsync();

    public async Task PrepareAsync()
    {
        if (disposed || busy) return;
        SchoolLabelsRequest request;
        try { request = Request(); }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); return; }
        if (approvedModels.Count != SchoolLabelFormats.All.Length)
        {
            FeedbackText.Text = "Aprove os cinco modelos antes de montar a grade e a faca.";
            return;
        }
        request = FinalRequest();
        InvalidatePreview();
        busy = true; cancellation = new CancellationTokenSource(); UpdateButtons();
        FeedbackText.Text = "Montando a grade e a faca com os cinco modelos aprovados...";
        try
        {
            var output = await SchoolLabelsProcess.GenerateAsync(dataRoot, session, request, cancellation.Token);
            var preview = await Task.Run(() => Verify(output, request, cancellation.Token), cancellation.Token);
            if (disposed) return;
            PrintPreviewImage.Source = preview.print.Image;
            CutPreviewImage.Source = preview.cut.Image;
            preparedPath = output; preparedFingerprint = Fingerprint(request);
            preparedPages = preview.pages; currentPage = 0; reviewedPages.Add(0);
            PageText.Text = "Folha única";
            ModelStage.Visibility = Visibility.Collapsed;
            AssemblyStage.Visibility = Visibility.Visible;
            ReviewBox.Visibility = PdfActions.Visibility = Visibility.Visible;
            SummaryText.Text = $"Kit {request.Kit}: folha compacta de {preview.widthMm / 10:0.#} × {preview.heightMm / 10:0.#} cm. " +
                "Cinco lotes separados por tamanho. PLT para importar no SignMaster; .Cut para o Vinyl Spooler. Marcas L na impressão.";
            FeedbackText.Text = "Confira lotes, impressão, faca e marcas. Salve os PDFs, PLT e .Cut.";
        }
        catch (OperationCanceledException) { FeedbackText.Text = "Geração cancelada."; }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally
        {
            cancellation?.Dispose(); cancellation = null;
            busy = false; UpdateButtons();
        }
    }

    private static (PdfPageImage print, PdfPageImage cut, int pages, double widthMm, double heightMm) Verify(
        string output, SchoolLabelsRequest request, CancellationToken token)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(output, "manifest.json")));
        var data = manifest.RootElement;
        if (data.GetProperty("kit").GetInt32() != request.Kit ||
            data.GetProperty("name").GetString() != request.Name ||
            data.GetProperty("theme").GetString() != request.Theme ||
            data.GetProperty("catalog_code").GetString() != request.CatalogCode ||
            data.GetProperty("art_mode").GetString() != "five-approved-models" ||
            data.GetProperty("name_in_art").GetBoolean() != request.NameInArt ||
            data.GetProperty("art_sha256").GetString() != (request.PhotoSha256.Length == 0 ? null : request.PhotoSha256) ||
            data.GetProperty("layout_style").GetString() != "compact-single-sheet" ||
            data.GetProperty("native_cut").GetProperty("contours").GetInt32() != request.Kit ||
            data.GetProperty("page_width_mm").GetDouble() > 540.01 ||
            data.GetProperty("cut_page_width_mm").GetDouble() > 540.01 ||
            Math.Abs(data.GetProperty("page_width_mm").GetDouble() - data.GetProperty("cut_page_width_mm").GetDouble()) > .01 ||
            data.GetProperty("page_height_mm").GetDouble() > 1000.01 ||
            data.GetProperty("pages").GetInt32() != 1 ||
            data.GetProperty("print_pages").GetInt32() != 1 ||
            !data.GetProperty("kiss_cut_only").GetBoolean() ||
            data.GetProperty("machine_commands_sent").GetBoolean())
            throw new RuleException("O resultado não corresponde ao kit ou à imagem solicitada.");
        var modelHashes = data.GetProperty("model_sha256");
        if (request.ModelSha256 is null || request.ModelSha256.Count != SchoolLabelFormats.All.Length ||
            SchoolLabelFormats.All.Any(format => modelHashes.GetProperty(format.Id).GetString() !=
                request.ModelSha256.GetValueOrDefault(format.Id)))
            throw new RuleException("A grade não corresponde aos cinco modelos aprovados.");
        var counts = data.GetProperty("counts");
        if (counts.EnumerateObject().Sum(part => part.Value.GetInt32()) != request.Kit)
            throw new RuleException("A contagem das etiquetas não bate com o kit.");
        var files = data.GetProperty("files");
        var printPath = Path.Combine(output, SchoolLabelsProcess.PrintFile);
        var cutPath = Path.Combine(output, SchoolLabelsProcess.CutFile);
        var nativePath = Path.Combine(output, SchoolLabelsProcess.NativeCutFile);
        var importPath = Path.Combine(output, SchoolLabelsProcess.ImportCutFile);
        var printHash = files.GetProperty(SchoolLabelsProcess.PrintFile).GetString()!;
        var cutHash = files.GetProperty(SchoolLabelsProcess.CutFile).GetString()!;
        var nativeHash = files.GetProperty(SchoolLabelsProcess.NativeCutFile).GetString()!;
        var importHash = files.GetProperty(SchoolLabelsProcess.ImportCutFile).GetString()!;
        if (Hash(printPath) != printHash || Hash(cutPath) != cutHash || Hash(nativePath) != nativeHash || Hash(importPath) != importHash)
            throw new RuleException("Impressão ou faca mudaram depois da geração. Gere a prévia novamente.");
        var print = PdfPagePreview.RenderPage(printPath, printHash, 1500, 0, token);
        var cut = PdfPagePreview.RenderPage(cutPath, cutHash, 1500, 0, token);
        var width = data.GetProperty("page_width_mm").GetDouble();
        var height = data.GetProperty("page_height_mm").GetDouble();
        if (Math.Abs(print.WidthPt * 25.4 / 72 - width) > .02 ||
            Math.Abs(cut.WidthPt * 25.4 / 72 - width) > .02 ||
            Math.Abs(print.HeightPt * 25.4 / 72 - height) > .02 ||
            Math.Abs(cut.HeightPt * 25.4 / 72 - height) > .02)
            throw new RuleException("A impressão e a faca não têm a mesma medida compacta.");
        return (print, cut, data.GetProperty("pages").GetInt32(), width, height);
    }

    private void Cancel(object sender, RoutedEventArgs e) => cancellation?.Cancel();

    private void PreviousPage(object sender, RoutedEventArgs e) => Ready = ShowPageAsync(currentPage - 1);
    private void NextPage(object sender, RoutedEventArgs e) => Ready = ShowPageAsync(currentPage + 1);

    public async Task ShowPageAsync(int page)
    {
        if (disposed || busy || preparedPath is null || page < 0 || page >= preparedPages) return;
        busy = true; UpdateButtons();
        try
        {
            var path = preparedPath;
            var result = await Task.Run(() =>
            {
                using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(path, "manifest.json")));
                var files = manifest.RootElement.GetProperty("files");
                var print = Path.Combine(path, SchoolLabelsProcess.PrintFile);
                var cut = Path.Combine(path, SchoolLabelsProcess.CutFile);
                var printHash = files.GetProperty(SchoolLabelsProcess.PrintFile).GetString()!;
                var cutHash = files.GetProperty(SchoolLabelsProcess.CutFile).GetString()!;
                if (Hash(print) != printHash || Hash(cut) != cutHash)
                    throw new RuleException("PDFs mudaram depois da geração. Gere novamente.");
                var printPage = PdfPagePreview.RenderPage(print, printHash, 1500, page, CancellationToken.None);
                var cutPage = PdfPagePreview.RenderPage(cut, cutHash, 1500, page, CancellationToken.None);
                if (Math.Abs(printPage.WidthPt - cutPage.WidthPt) > .01 ||
                    Math.Abs(printPage.HeightPt - cutPage.HeightPt) > .01)
                    throw new RuleException("Impressão e faca não têm os tamanhos previstos.");
                return (printPage, cutPage);
            });
            if (disposed) return;
            PrintPreviewImage.Source = result.printPage.Image;
            CutPreviewImage.Source = result.cutPage.Image;
            currentPage = page; reviewedPages.Add(page);
            PageText.Text = $"Página {page + 1} de {preparedPages}";
            FeedbackText.Text = reviewedPages.Count == preparedPages
                ? "Todas as páginas abertas. Confira impressão e faca antes de salvar."
                : "Confira esta página e continue até a última.";
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally { busy = false; UpdateButtons(); }
    }

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Pasta de saída dos kits escolares", InitialDirectory = FolderBox.Text };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            FolderBox.Text = Path.GetFullPath(picker.FolderName);
            Directory.CreateDirectory(Path.GetDirectoryName(folderPreference)!);
            File.WriteAllText(folderPreference, JsonSerializer.Serialize(FolderBox.Text));
            FeedbackText.Text = "Pasta de saída salva.";
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }

    private void ConfigurePython(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Python do gerador", Filter = "Python|python.exe" };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try { AutomotiveGeneratorProcess.SetPython(dataRoot, picker.FileName); FeedbackText.Text = "Python do gerador configurado."; }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }

    private void Save(object sender, RoutedEventArgs e) => Ready = SaveAsync();

    public async Task SaveAsync()
    {
        if (disposed || busy || preparedPath is null || reviewedPages.Count != preparedPages ||
            ReviewBox.IsChecked != true || saved) return;
        SchoolLabelsRequest request;
        string folder;
        try
        {
            request = FinalRequest();
            if (Fingerprint(request) != preparedFingerprint) throw new RuleException("Dados mudaram. Gere a prévia novamente.");
            folder = Path.GetFullPath(FolderBox.Text);
            Directory.CreateDirectory(folder);
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); return; }
        busy = true; UpdateButtons();
        try
        {
            var source = preparedPath;
            var final = await Task.Run(() =>
            {
                var label = new string((request.JobName.Length > 0 ? request.JobName : request.Name)
                    .Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').Take(55).ToArray()).Trim();
                if (label.Length == 0) label = "Cliente";
                var id = Guid.NewGuid().ToString("N")[..8];
                var target = Path.Combine(folder, $"Etiquetas escolares {request.Kit} - {label} - {DateTime.Now:yyyyMMdd-HHmmss}-{id}");
                var temp = Path.Combine(folder, ".etiquetas-escolares-" + id);
                if (Directory.Exists(target) || Directory.Exists(temp)) throw new RuleException("Pasta de saída já existe.");
                Directory.CreateDirectory(temp);
                try
                {
                    foreach (var filename in new[] { SchoolLabelsProcess.PrintFile, SchoolLabelsProcess.CutFile, SchoolLabelsProcess.NativeCutFile, SchoolLabelsProcess.ImportCutFile, "manifest.json" })
                        File.Copy(Path.Combine(source, filename), Path.Combine(temp, filename));
                    var artFile = "arte-aprovada" + Path.GetExtension(request.PhotoPath).ToLowerInvariant();
                    File.Copy(request.PhotoPath, Path.Combine(temp, artFile));
                    foreach (var format in SchoolLabelFormats.All)
                        File.Copy(request.ModelPaths![format.Id], Path.Combine(temp, $"modelo-{format.Id}.png"));
                    using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(temp, "manifest.json")));
                    foreach (var filename in new[] { SchoolLabelsProcess.PrintFile, SchoolLabelsProcess.CutFile, SchoolLabelsProcess.NativeCutFile, SchoolLabelsProcess.ImportCutFile })
                        if (Hash(Path.Combine(temp, filename)) != manifest.RootElement.GetProperty("files").GetProperty(filename).GetString())
                            throw new RuleException("Cópia da impressão ou da faca não confere; saída descartada.");
                    if (Hash(Path.Combine(temp, artFile)) != request.PhotoSha256)
                        throw new RuleException("A arte aprovada mudou; saída descartada.");
                    foreach (var format in SchoolLabelFormats.All)
                        if (Hash(Path.Combine(temp, $"modelo-{format.Id}.png")) != request.ModelSha256![format.Id])
                            throw new RuleException($"Modelo {format.Name} mudou; saída descartada.");
                    Directory.Move(temp, target);
                    return target;
                }
                catch
                {
                    var basePath = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (Path.GetFullPath(temp).StartsWith(basePath, StringComparison.OrdinalIgnoreCase) && Directory.Exists(temp))
                        Directory.Delete(temp, recursive: true);
                    throw;
                }
            });
            if (disposed) return;
            preparedPath = final; saved = true;
            FeedbackText.Text = "Kit salvo em: " + final;
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally { busy = false; UpdateButtons(); }
    }

    private void OpenPrint(object sender, RoutedEventArgs e) => OpenPdf(SchoolLabelsProcess.PrintFile);
    private void OpenCut(object sender, RoutedEventArgs e) => OpenPdf(SchoolLabelsProcess.CutFile);
    private void OpenNativeCut(object sender, RoutedEventArgs e) => OpenPdf(SchoolLabelsProcess.NativeCutFile);
    private void OpenImportCut(object sender, RoutedEventArgs e)
    {
        if (preparedPath is null) return;
        try
        {
            var path = Path.Combine(preparedPath, SchoolLabelsProcess.ImportCutFile);
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            start.ArgumentList.Add("/select,");
            start.ArgumentList.Add(path);
            Process.Start(start);
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }
    private void OpenPdf(string filename)
    {
        if (preparedPath is null) return;
        try { Process.Start(new ProcessStartInfo(Path.Combine(preparedPath, filename)) { UseShellExecute = true }); }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }

    private void NewKit(object sender, RoutedEventArgs e)
    {
        restoringDraft = true;
        try { CatalogBox.SelectedIndex = 0; NameBox.Clear(); ShortNameBox.Clear(); ClassBox.Clear(); JobBox.Clear(); GuidanceBox.Clear(); ModelBox.SelectedIndex = 0; }
        finally { restoringDraft = false; }
        rawModels.Clear(); finalModels.Clear(); studentCanvaDesigns.Clear(); approvedModels.Clear();
        artPath = artHash = null; ArtNameText.Text = "Nenhuma arte escolhida";
        session = NewDraftPath(); ModelPreviewImage.Source = null;
        DraftPathText.Text = "Rascunho: " + session;
        ModelStage.Visibility = Visibility.Visible; AssemblyStage.Visibility = Visibility.Collapsed;
        ReviewBox.Visibility = PdfActions.Visibility = Visibility.Collapsed;
        UpdateCatalogFields(); InvalidatePreview(); ShowModels(); ShowModelStatus(); UpdateButtons();
        FeedbackText.Text = "Novo kit. Escolha um tema ou envie uma arte pronta.";
    }

    public void Dispose()
    {
        disposed = true;
        cancellation?.Cancel();
        if (ownsModelAi && modelAi is IDisposable disposable) disposable.Dispose();
    }
}
