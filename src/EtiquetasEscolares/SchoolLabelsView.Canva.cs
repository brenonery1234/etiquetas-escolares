using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CentralProducao.Core;
using Microsoft.Win32;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView
{
    private static readonly Dictionary<string, string> CanvaFiles = new()
    {
        ["grande"] = "caderno.png",
        ["media"] = "estojo.png",
        ["redonda"] = "potes.png",
        ["fina"] = "canetas.png",
        ["mini"] = "lapis.png"
    };

    private void OpenCanva(object sender, RoutedEventArgs e)
    {
        OpenCanvaUrl(ActiveCatalogEntry?.CanvaUrl);
    }

    private void OpenCanvaModel(object sender, RoutedEventArgs e) =>
        OpenCanvaUrl(ActiveCatalogEntry?.ModelUrls?.GetValueOrDefault(Choice(ModelBox)));

    private void EditCanvaModels(object sender, RoutedEventArgs e)
    {
        var entry = ActiveCatalogEntry;
        if (entry?.CanvaUrl is null) return;
        var dialog = new Window
        {
            Title = $"{entry.Code} · Modelos reutilizáveis do Canva",
            Owner = Window.GetWindow(this),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 590,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock
        {
            Text = "Cole o link de cada modelo preparado. Você pode salvar agora e completar os demais depois.",
            TextWrapping = TextWrapping.Wrap
        });
        var fields = new Dictionary<string, TextBox>();
        foreach (var format in SchoolLabelFormats.All)
        {
            panel.Children.Add(new TextBlock
            {
                Text = FormatLabel(format),
                Margin = new Thickness(0, 12, 0, 4)
            });
            var input = new TextBox { Text = entry.ModelUrls?.GetValueOrDefault(format.Id) ?? "", MaxLength = 2000 };
            panel.Children.Add(input);
            fields.Add(format.Id, input);
        }
        var errorText = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(errorText);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var save = new Button { Content = "Salvar modelos", IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        save.Click += (_, _) =>
        {
            try
            {
                var models = fields.Select(pair => (pair.Key, Url: pair.Value.Text.Trim()))
                    .Where(pair => pair.Url.Length > 0).ToDictionary(pair => pair.Key, pair => pair.Url);
                SaveCanvaModels(models);
                dialog.DialogResult = true;
            }
            catch (Exception error) { errorText.Text = UserErrors.Explain(error); }
        };
        buttons.Children.Add(new Button { Content = "Cancelar", IsCancel = true });
        buttons.Children.Add(save);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        if (dialog.ShowDialog() == true) FeedbackText.Text = $"Modelos de {entry.Code} salvos para uso nos próximos pedidos.";
    }

    private void OpenCanvaUrl(string? url)
    {
        if (url is null) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }

    private void ImportCanvaFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog
        {
            Title = "Pasta com caderno.png, estojo.png, potes.png, canetas.png e lapis.png"
        };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        Ready = ImportCanvaAsync(CanvaFiles.ToDictionary(pair => pair.Key,
            pair => Path.Combine(picker.FolderName, pair.Value)));
    }

    private void ImportCanvaFormat()
    {
        var format = SchoolLabelFormats.Get(Choice(ModelBox));
        var picker = new OpenFileDialog
        {
            Title = $"PNG do Canva · {FormatLabel(format)}",
            Filter = "Imagem PNG|*.png",
            CheckFileExists = true
        };
        if (picker.ShowDialog(Window.GetWindow(this)) == true)
            Ready = ImportCanvaAsync(new Dictionary<string, string> { [format.Id] = picker.FileName });
    }

    public async Task ImportCanvaAsync(IReadOnlyDictionary<string, string> files)
    {
        if (!UsesCanva || busy || disposed || files.Count == 0) return;
        try { _ = Request(); }
        catch (RuleException error) { FeedbackText.Text = error.Message; return; }

        var folder = session;
        busy = true;
        UpdateButtons();
        try
        {
            var imported = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                var results = new Dictionary<string, string>();
                try
                {
                    foreach (var (id, source) in files)
                    {
                        var format = SchoolLabelFormats.Get(id);
                        var target = Path.Combine(folder, $"{id}-canva-{Guid.NewGuid():N}.png");
                        results.Add(id, target);
                        WriteCanvaModel(source, target, format);
                    }
                    return results;
                }
                catch
                {
                    foreach (var path in results.Values.Where(File.Exists)) File.Delete(path);
                    throw;
                }
            });
            if (disposed) return;
            foreach (var pair in imported) finalModels[pair.Key] = pair.Value;
            approvedModels.Clear();
            SaveDraft();
            FeedbackText.Text = finalModels.Count == SchoolLabelFormats.All.Length
                ? "Cinco artes do Canva prontas. Confira e aprove o conjunto."
                : "Arte importada. Importe os formatos restantes.";
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
        finally
        {
            busy = false;
            if (!disposed)
            {
                InvalidatePreview();
                var selected = Choice(ModelBox);
                ModelPreviewImage.Source = finalModels.TryGetValue(selected, out var model) ? PngPreview(model) : null;
                ShowModels();
                ShowModelStatus();
                UpdateButtons();
            }
        }
    }

    private static void WriteCanvaModel(string source, string target, SchoolLabelFormat format)
    {
        var label = SchoolLabelFormats.CatalogLabel(format.Id);
        if (!File.Exists(source))
            throw new RuleException($"Faltou {Path.GetFileName(source)} ({label}).");
        if (!string.Equals(Path.GetExtension(source), ".png", StringComparison.OrdinalIgnoreCase) ||
            new FileInfo(source).Length is <= 0 or > 20 * 1024 * 1024)
            throw new RuleException($"Escolha um PNG de até 20 MB para {label}.");
        using var input = File.OpenRead(source);
        Span<byte> header = stackalloc byte[24];
        if (input.Length < header.Length)
            throw new RuleException($"PNG incompleto para {label}.");
        input.ReadExactly(header);
        if (!header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !header[12..16].SequenceEqual("IHDR"u8))
            throw new RuleException($"Arquivo inválido para {label}. Escolha um PNG exportado pelo Canva.");
        var sourceWidth = BinaryPrimitives.ReadUInt32BigEndian(header[16..20]);
        var sourceHeight = BinaryPrimitives.ReadUInt32BigEndian(header[20..24]);
        if (sourceWidth is 0 or > 20000 || sourceHeight is 0 or > 20000 ||
            (long)sourceWidth * sourceHeight > 32_000_000)
            throw new RuleException($"Exportação acima de 32 megapixels para {label}.");

        var heightCm = format.Id switch { "fina" => 1.2m, "mini" => 1m, _ => format.HeightCm };
        var width = (int)Math.Round(format.WidthCm * 300 / 2.54m);
        var height = (int)Math.Round(heightCm * 300 / 2.54m);
        var expectedRatio = (double)(format.WidthCm / heightCm);
        var ratio = (double)sourceWidth / sourceHeight;
        if (Math.Abs(ratio / expectedRatio - 1) > .02)
            throw new RuleException($"Proporção do PNG incompatível com {label}.");
        if (sourceWidth < width * .83 || sourceHeight < height * .83)
            throw new RuleException($"O PNG de {label} tem poucos pixels. Aumente a escala na exportação do Canva.");

        input.Position = 0;
        var original = BitmapFrame.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var bounds = new Rect(0, 0, width, height);
        var radius = Math.Min(3 * 300 / 25.4, height * .35);
        Geometry mask = format.Id == "redonda" ? new EllipseGeometry(bounds)
            : new RectangleGeometry(bounds, radius, radius);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawing = visual.RenderOpen())
        {
            drawing.PushClip(mask);
            drawing.DrawImage(original, bounds);
            drawing.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(target);
        encoder.Save(output);
    }
}
