using System.IO;
using System.Text.Json;
using CentralProducao.Desktop;
namespace CentralProducao.Core;
public sealed class RuleException(string message) : Exception(message);
public static class UserErrors { public static string Explain(Exception e) => e is OperationCanceledException ? "Operação cancelada." : e.Message; }
public sealed record ArtworkAiPreferences(bool Enabled = false, bool CorrectionEnabled = true, string ImageModel = "gpt-image-1");
public sealed class OrderStore(string root)
{
 public string Root => root;
 public ArtworkAiPreferences ReadArtworkAiPreferences() => File.Exists(Path.Combine(root,"ai-settings.json"))
    ? JsonSerializer.Deserialize<ArtworkAiPreferences>(File.ReadAllText(Path.Combine(root,"ai-settings.json"))) ?? new() : new();
 public void SaveArtworkAiPreferences(ArtworkAiPreferences value) { Directory.CreateDirectory(root); File.WriteAllText(Path.Combine(root,"ai-settings.json"),JsonSerializer.Serialize(value)); }
}
public static class ArtworkAiImages { public static (int Width,int Height) ValidatePng(byte[] bytes) => ArtworkAiRaster.ValidateResult(bytes); }
public static class BannerAssemblies { public static (int Width,int Height) Inspect(string path) => ArtworkAiRaster.InputSize(path); }
