using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CentralProducao.Core;
using Microsoft.Win32;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView
{
    private bool restoringDraft;
    private sealed record DraftSnapshot(int Schema, int Kit, string Name, string ShortName,
        string ClassName, string JobName, string Guidance, string ReferenceFile,
        string ReferenceSha256, Dictionary<string, string> Raw,
        Dictionary<string, string> Final, Dictionary<string, string> Approved, string? CatalogTheme = null,
        string? CatalogCode = null, Dictionary<string, string>? CanvaDesigns = null);

    private static string FileNameOnly(string path) => Path.GetFileName(path);

    private string DraftRoot => Path.Combine(dataRoot, "montagem-avulsa", "etiquetas-escolares-rascunhos");

    private void SaveDraft()
    {
        if (!initialized || restoringDraft || artPath is null || artHash is null) return;
        try
        {
            Directory.CreateDirectory(session);
            var draft = new DraftSnapshot(UsesCatalog ? 3 : 2, SelectedKit,
                UsesCatalog ? NameBox.Text.Trim() : "Arte enviada", UsesCatalog ? ShortNameBox.Text.Trim() : "",
                UsesCatalog ? ClassBox.Text.Trim() : "", JobBox.Text.Trim(), GuidanceBox.Text,
                FileNameOnly(artPath), artHash,
                rawModels.ToDictionary(p => p.Key, p => FileNameOnly(p.Value)),
                finalModels.ToDictionary(p => p.Key, p => FileNameOnly(p.Value)),
                new Dictionary<string, string>(approvedModels), UsesCatalog ? CatalogTheme : null,
                ActiveCatalogEntry?.Code, new Dictionary<string, string>(studentCanvaDesigns));
            var target = Path.Combine(session, "rascunho.json");
            var temp = target + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(draft,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, target, true);
            DraftPathText.Text = "Rascunho: " + session;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { FeedbackText.Text = "Não foi possível guardar o rascunho. Confira a pasta de dados do PC1."; }
    }

    private void GuidanceChanged(object sender, TextChangedEventArgs e) => SaveDraft();

    private void OpenDraft(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var picker = new OpenFileDialog { Title = "Rascunho de etiquetas escolares",
            Filter = "Rascunho escolar|rascunho.json", CheckFileExists = true,
            InitialDirectory = DraftRoot };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try { RestoreDraft(picker.FileName); }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }

    public void RestoreDraft(string file)
    {
        var full = Path.GetFullPath(file);
        var root = Path.GetFullPath(DraftRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(full) != "rascunho.json")
            throw new RuleException("Escolha um rascunho escolar deste aplicativo.");
        var folder = Path.GetDirectoryName(full)!;
        using var document = JsonDocument.Parse(File.ReadAllBytes(full));
        var draft = JsonSerializer.Deserialize<DraftSnapshot>(document.RootElement.GetRawText()) ??
            throw new RuleException("Rascunho vazio.");
        var validCatalog = draft.CatalogCode is null
            ? draft.CatalogTheme is "lilas" or "jardim" or "espaco"
            : catalog.TryGetValue(draft.CatalogCode, out var entry) && entry.Theme == draft.CatalogTheme;
        if (draft.Schema is not (1 or 2 or 3) || draft.Kit is not (50 or 100 or 200) ||
            (draft.Schema == 3 && !validCatalog) ||
            draft.Raw.Count > 5 || draft.Final.Count > 5 || draft.Approved.Count > 5)
            throw new RuleException("Rascunho escolar incompatível.");
        string Resolve(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name)
                throw new RuleException("Arquivo inválido no rascunho.");
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) throw new RuleException("Arquivo do rascunho não encontrado: " + name);
            return path;
        }
        var reference = Resolve(draft.ReferenceFile);
        if (Hash(reference) != draft.ReferenceSha256)
            throw new RuleException("A referência do rascunho foi alterada.");
        if (draft.Schema == 1)
        {
            var migrated = NewDraftPath();
            Directory.CreateDirectory(migrated);
            var copy = Path.Combine(migrated, draft.ReferenceFile);
            File.Copy(reference, copy);
            restoringDraft = true;
            try
            {
                session = migrated; artPath = copy; artHash = draft.ReferenceSha256;
                CatalogBox.SelectedIndex = 0; UpdateCatalogFields();
                KitBox.SelectedIndex = draft.Kit switch { 50 => 0, 100 => 1, _ => 2 };
                JobBox.Text = draft.JobName;
                GuidanceBox.Text = draft.Guidance;
                rawModels.Clear(); finalModels.Clear(); studentCanvaDesigns.Clear(); approvedModels.Clear();
                ModelBox.SelectedIndex = 0;
                ArtNameText.Text = Path.GetFileName(reference);
                ModelPreviewImage.Source = null;
                InvalidatePreview(); ShowModels(); ShowModelStatus(); UpdateButtons();
            }
            finally { restoringDraft = false; }
            SaveDraft();
            FeedbackText.Text = "Arte antiga importada em novo rascunho. Os formatos anteriores tinham texto sobreposto; gere os cinco novamente e confira as letras.";
            return;
        }
        var raw = draft.Raw.ToDictionary(p => p.Key, p => Resolve(p.Value));
        var final = draft.Final.ToDictionary(p => p.Key, p => Resolve(p.Value));
        if (raw.Keys.Concat(final.Keys).Concat(draft.Approved.Keys)
            .Any(id => !SchoolLabelFormats.All.Any(format => format.Id == id)) ||
            draft.Approved.Any(p => !final.TryGetValue(p.Key, out var path) || Hash(path) != p.Value))
            throw new RuleException("Aprovação do rascunho não confere com os modelos salvos.");
        restoringDraft = true;
        try
        {
            session = folder; artPath = reference; artHash = draft.ReferenceSha256;
            CatalogBox.SelectedItem = CatalogBox.Items.OfType<ComboBoxItem>().Single(item =>
                (string)item.Tag == (draft.Schema == 3 ? draft.CatalogCode ?? draft.CatalogTheme : ""));
            UpdateCatalogFields();
            KitBox.SelectedIndex = draft.Kit switch { 50 => 0, 100 => 1, _ => 2 };
            NameBox.Text = draft.Name; ShortNameBox.Text = draft.ShortName;
            ClassBox.Text = draft.ClassName; JobBox.Text = draft.JobName;
            GuidanceBox.Text = draft.Guidance;
            ArtNameText.Text = Path.GetFileName(reference);
            rawModels.Clear(); finalModels.Clear(); studentCanvaDesigns.Clear(); approvedModels.Clear();
            foreach (var p in raw) rawModels[p.Key] = p.Value;
            foreach (var p in final) finalModels[p.Key] = p.Value;
            if (draft.CanvaDesigns is not null)
                foreach (var p in draft.CanvaDesigns.Where(p => final.ContainsKey(p.Key)))
                {
                    _ = SchoolCanvaAutofill.DesignId("https://www.canva.com/design/" + p.Value + "/edit");
                    studentCanvaDesigns[p.Key] = p.Value;
                }
            foreach (var p in draft.Approved) approvedModels[p.Key] = p.Value;
            ModelBox.SelectedIndex = 0;
            InvalidatePreview();
            ModelPreviewImage.Source = finalModels.TryGetValue(Choice(ModelBox), out var preview)
                ? PngPreview(preview) : null;
            ShowModels();
            DraftPathText.Text = "Rascunho: " + session;
            ShowModelStatus(); UpdateButtons();
            FeedbackText.Text = $"Rascunho retomado: {finalModels.Count} de 5 formatos gerados.";
        }
        finally { restoringDraft = false; }
    }
}
