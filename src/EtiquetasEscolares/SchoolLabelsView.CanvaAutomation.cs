using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

public partial class SchoolLabelsView
{
    private void ConnectCanva(object sender, RoutedEventArgs e)
    {
        if (!UsesCanva || busy || disposed) return;
        var window = new Window
        {
            Owner = Window.GetWindow(this), Title = "Conectar Canva",
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height, Width = 540, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        var intro = new TextBlock
        {
            Text = "Conecte uma vez o aplicativo Etiquetas Escolares. Depois, os pedidos são personalizados dentro do aplicativo.",
            TextWrapping = TextWrapping.Wrap
        };
        panel.Children.Add(intro);
        panel.Children.Add(new TextBlock { Text = "Client ID", Margin = new Thickness(0, 10, 0, 4) });
        var id = new TextBox { MaxLength = 128 };
        SchoolCanvaConnection.Session? saved = null;
        try { saved = SchoolCanvaConnection.Read(); id.Text = saved?.ClientId ?? ""; }
        catch (Exception error) { intro.Text = UserErrors.Explain(error); }
        panel.Children.Add(id);
        panel.Children.Add(new TextBlock
        {
            Text = saved is null ? "Client Secret" : "Client Secret (vazio usa a credencial salva)",
            Margin = new Thickness(0, 10, 0, 4)
        });
        var secret = new PasswordBox { MaxLength = 512 };
        panel.Children.Add(secret);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(feedback);
        var connect = new Button { Content = "Autorizar no Canva", Margin = new Thickness(0, 10, 0, 0), IsDefault = true };
        panel.Children.Add(connect);
        using var stop = new CancellationTokenSource();
        window.Closed += (_, _) => stop.Cancel();
        connect.Click += async (_, _) =>
        {
            connect.IsEnabled = id.IsEnabled = secret.IsEnabled = false;
            feedback.Foreground = Brushes.DimGray;
            feedback.Text = "Conclua a autorização na janela do Canva.";
            try
            {
                var clientId = id.Text.Trim();
                var credential = secret.Password.Trim();
                if (credential.Length == 0 && saved?.ClientId == clientId) credential = saved.Secret;
                await SchoolCanvaConnection.ConnectAsync(clientId, credential, stop.Token);
                window.DialogResult = true;
            }
            catch (Exception error)
            {
                if (stop.IsCancellationRequested) return;
                feedback.Foreground = Brushes.Firebrick;
                feedback.Text = error is OperationCanceledException ? "A autorização expirou." : UserErrors.Explain(error);
                connect.IsEnabled = id.IsEnabled = secret.IsEnabled = true;
            }
        };
        window.Content = panel;
        if (window.ShowDialog() == true) FeedbackText.Text = "Canva conectado. Você já pode personalizar os modelos cadastrados.";
    }

    private async Task GenerateCanvaModelsAsync()
    {
        if (busy || disposed || ActiveCatalogEntry is not { ModelUrls.Count: 5 } entry) return;
        SchoolLabelsRequest request;
        try
        {
            request = Request();
            if (SchoolCanvaConnection.Read() is null)
                throw new RuleException("Use Conectar Canva uma vez para liberar a personalização automática.");
        }
        catch (Exception error) { FeedbackText.Text = UserErrors.Explain(error); return; }

        var pending = SchoolLabelFormats.All.Where(format => !finalModels.ContainsKey(format.Id)).ToArray();
        if (pending.Length == 0) return;
        InvalidatePreview();
        using var stop = new CancellationTokenSource();
        cancellation = stop;
        var ct = stop.Token;
        busy = true;
        UpdateButtons();
        SchoolLabelFormat? current = null;
        try
        {
            var canva = new SchoolCanvaAutofill(SchoolCanvaConnection.Http, SchoolCanvaConnection.AccessAsync);
            var prepared = new List<(SchoolLabelFormat Format, string Id, Dictionary<string, SchoolCanvaAutofill.TextValue> Data)>();
            foreach (var format in pending)
            {
                current = format;
                FeedbackText.Text = $"Conferindo os campos de {FormatLabel(format)} no Canva...";
                var id = SchoolCanvaAutofill.DesignId(entry.ModelUrls[format.Id]);
                var formatRequest = format.Id == "mini" && !string.IsNullOrWhiteSpace(request.ShortName)
                    ? request with { Name = request.ShortName }
                    : request;
                prepared.Add((format, id, await canva.FieldsAsync(id, formatRequest, ct)));
            }
            Directory.CreateDirectory(session);
            foreach (var (format, id, fields) in prepared)
            {
                current = format;
                FeedbackText.Text = $"Personalizando {FormatLabel(format)} · {finalModels.Count + 1} de 5.";
                var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { id, fields })));
                var checkpoint = Path.Combine(session, $"{format.Id}-canva-{key}.json");
                var download = Path.Combine(session, $"{format.Id}-canva-{Guid.NewGuid():N}-export.png");
                var model = Path.Combine(session, $"{format.Id}-canva-{Guid.NewGuid():N}.png");
                try
                {
                    var width = (int)Math.Round(format.WidthCm * 300 / 2.54m);
                    var studentId = await canva.ExportAsync(id, fields, $"{entry.Code} · {format.Id} · Etiqueta", width, download, checkpoint, ct);
                    await Task.Run(() => WriteCanvaModel(download, model, format), ct);
                    studentCanvaDesigns[format.Id] = studentId;
                    SaveComposedModel(format, model);
                }
                finally { if (File.Exists(download)) File.Delete(download); }
            }
            FeedbackText.Text = "Cinco modelos personalizados no Canva. Confira e aprove o conjunto.";
        }
        catch (OperationCanceledException) { FeedbackText.Text = "Personalização interrompida. Os formatos concluídos ficaram salvos."; }
        catch (Exception error)
        {
            FeedbackText.Text = $"{(current is null ? "Canva" : FormatLabel(current))} · {UserErrors.Explain(error)}";
        }
        finally
        {
            cancellation = null;
            busy = false;
            if (!disposed) { ShowModels(); ShowModelStatus(); UpdateButtons(); }
        }
    }
}
