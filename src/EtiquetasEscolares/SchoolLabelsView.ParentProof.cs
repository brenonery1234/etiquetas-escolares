using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CentralProducao.Core;
using Microsoft.Win32;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView
{
    private void SaveParentProofClicked(object sender, RoutedEventArgs e)
    {
        if (busy || disposed || !ParentProofButton.IsEnabled) return;
        var label = new string(NameBox.Text.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-').Take(60).ToArray()).Trim();
        var picker = new SaveFileDialog
        {
            Title = "Salvar print para os pais", Filter = "Imagem JPEG|*.jpg", DefaultExt = ".jpg",
            FileName = "Etiquetas para aprovar" + (label.Length > 0 ? " - " + label : "") + ".jpg",
            InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : "",
            AddExtension = true, OverwritePrompt = true
        };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            SaveParentProof(picker.FileName);
            FeedbackText.Text = "Print dos cinco modelos salvo em: " + picker.FileName;
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); }
    }

    internal void SaveParentProof(string destination)
    {
        if (busy || disposed || SchoolLabelFormats.All.Any(format =>
            !finalModels.TryGetValue(format.Id, out var path) || !File.Exists(path)))
            throw new RuleException("Prepare os cinco modelos antes de salvar o print para os pais.");
        const int width = 1800, height = 1960;
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            void Text(string value, double x, double y, double size, bool bold = false, double maxWidth = 1660)
            {
                var text = new FormattedText(value, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                        bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, Brushes.Black, 1)
                    { MaxTextWidth = maxWidth };
                drawing.DrawText(text, new Point(x, y));
            }
            Text("Etiquetas escolares", 70, 48, 48, true);
            Text("Confira o nome, a turma e a arte nos cinco formatos.", 70, 116, 29);
            for (var index = 0; index < SchoolLabelFormats.All.Length; index++)
            {
                var format = SchoolLabelFormats.All[index];
                var x = 70 + index % 2 * 850;
                var y = 210 + index / 2 * 535;
                Text(FormatLabel(format), x, y, 27, true, 800);
                var image = PngPreview(finalModels[format.Id]);
                var scale = Math.Min(780d / image.PixelWidth, 425d / image.PixelHeight);
                var imageWidth = image.PixelWidth * scale;
                var imageHeight = image.PixelHeight * scale;
                drawing.DrawImage(image, new Rect(x + (800 - imageWidth) / 2,
                    y + 70 + (425 - imageHeight) / 2, imageWidth, imageHeight));
            }
            Text("Prévia para aprovação • Imagens ampliadas para conferência.", 70, 1870, 26);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(destination, FileMode.Create, FileAccess.Write);
        encoder.Save(stream);
    }
}
