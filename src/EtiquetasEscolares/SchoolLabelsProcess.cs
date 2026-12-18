using System.Diagnostics;
using System.IO;
using System.Text.Json;
using CentralProducao.Core;

namespace CentralProducao.Desktop;

public sealed record SchoolLabelsRequest(string Name, string ShortName, string ClassName,
    string JobName, string Theme, int Kit, string PhotoPath, string PhotoSha256, bool NameInArt,
    Dictionary<string, string>? ModelPaths = null, Dictionary<string, string>? ModelSha256 = null,
    string? CatalogCode = null);

public static class SchoolLabelsProcess
{
    public const string PrintFile = "impressao-escolar.pdf";
    public const string CutFile = "faca-escolar.pdf";
    public const string NativeCutFile = "faca-escolar.Cut";
    public const string ImportCutFile = "faca-escolar-signmaster.plt";
    public static string CatalogRoot => Path.Combine(AppContext.BaseDirectory, "school-catalog");

    public static async Task<string> GenerateAsync(string dataRoot, string session,
        SchoolLabelsRequest request, CancellationToken cancellationToken)
    {
        var worker = Path.Combine(AppContext.BaseDirectory, "generator", "school_labels.py");
        if (!File.Exists(worker)) throw new RuleException("Gerador escolar ausente. Atualize o módulo completo do aplicativo.");
        Directory.CreateDirectory(session);
        var input = Path.Combine(session, "school-request.json");
        var output = Path.Combine(session, "resultado-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(input, JsonSerializer.Serialize(request,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }), cancellationToken);
        await RunAsync(dataRoot, worker, [worker, input, output], cancellationToken);
        if (!new[] { PrintFile, CutFile, NativeCutFile, ImportCutFile, "manifest.json" }.All(file => File.Exists(Path.Combine(output, file))))
            throw new RuleException("A montagem terminou sem a impressão, a prévia da faca, o .Cut e o PLT para importar no SignMaster.");
        return output;
    }

    public static async Task<string> ComposeAsync(string dataRoot, string session,
        SchoolLabelsRequest request, SchoolLabelFormat format, string backgroundPath,
        CancellationToken cancellationToken)
    {
        var worker = Path.Combine(AppContext.BaseDirectory, "generator", "school_labels.py");
        if (!File.Exists(worker)) throw new RuleException("Gerador escolar ausente. Atualize o módulo completo do aplicativo.");
        Directory.CreateDirectory(session);
        var id = Guid.NewGuid().ToString("N");
        var input = Path.Combine(session, "model-" + id + ".json");
        var output = Path.Combine(session, format.Id + "-final-" + id + ".png");
        var payload = new
        {
            name = request.Name, short_name = request.ShortName, class_name = request.ClassName,
            job_name = request.JobName, theme = request.Theme, kit = request.Kit,
            photo_path = request.PhotoPath, kind = format.Id, background_path = backgroundPath
        };
        await File.WriteAllTextAsync(input, JsonSerializer.Serialize(payload), cancellationToken);
        await RunAsync(dataRoot, worker, [worker, "--compose", input, output], cancellationToken);
        if (!File.Exists(output)) throw new RuleException("A IA respondeu, mas o modelo final não foi montado.");
        return output;
    }

    public static async Task<string> ComposeCatalogAsync(string dataRoot, string session,
        SchoolLabelsRequest request, SchoolLabelFormat format, CancellationToken cancellationToken)
    {
        var worker = Path.Combine(AppContext.BaseDirectory, "generator", "school_labels.py");
        var id = Guid.NewGuid().ToString("N");
        var input = Path.Combine(session, "model-" + id + ".json");
        var output = Path.Combine(session, format.Id + "-final-" + id + ".png");
        Directory.CreateDirectory(session);
        await File.WriteAllTextAsync(input, JsonSerializer.Serialize(new
        {
            name = request.Name, short_name = request.ShortName, class_name = request.ClassName,
            job_name = request.JobName, theme = request.Theme, kit = request.Kit,
            photo_path = request.PhotoPath, kind = format.Id, catalog_root = CatalogRoot
        }), cancellationToken);
        await RunAsync(dataRoot, worker, [worker, "--catalog", input, output], cancellationToken);
        if (!File.Exists(output)) throw new RuleException("O modelo do catálogo não foi montado.");
        return output;
    }

    private static async Task RunAsync(string dataRoot, string worker, string[] args,
        CancellationToken cancellationToken)
    {
        var python = AutomotiveGeneratorProcess.Python(dataRoot);
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(worker)!
        };
        start.ArgumentList.Add("-B");
        foreach (var argument in args) start.ArgumentList.Add(argument);
        start.Environment["PYTHONUTF8"] = "1";
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        using var process = Process.Start(start) ?? throw new RuleException("Não foi possível iniciar o gerador escolar.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            await stdout; await stderr;
            if (cancellationToken.IsCancellationRequested) throw;
            throw new RuleException("A montagem escolar excedeu cinco minutos. Tente novamente.");
        }
        await stdout;
        var error = await stderr;
        if (process.ExitCode != 0)
        {
            var detail = error.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "Erro sem diagnóstico.";
            throw new RuleException("Falha na montagem escolar: " + detail[..Math.Min(detail.Length, 700)]);
        }
    }
}
