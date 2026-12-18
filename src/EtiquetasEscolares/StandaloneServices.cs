using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CentralProducao.Core;
namespace CentralProducao.Desktop;
public static class AutomotiveGeneratorProcess
{
 public static string Python(string root)
 {
  var saved=Path.Combine(root,"python-path.txt");
  if(File.Exists(saved)) return File.ReadAllText(saved).Trim();
  var candidate=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.venv/Scripts/python.exe"));
  return File.Exists(candidate) ? candidate : Environment.GetEnvironmentVariable("SCHOOL_PYTHON") ?? "python";
 }
 public static void SetPython(string root,string path) { Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"python-path.txt"),path); }
}
public static class ArtworkAiRaster
{
 public static (int Width,int Height) InputSize(string path) { using var s=File.OpenRead(path); return Inspect(s); }
 private static (int Width,int Height) Inspect(Stream stream)
 {
  var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
  var frame=decoder.Frames.Single();
  if(frame.PixelWidth<1 || frame.PixelHeight<1 || (long)frame.PixelWidth*frame.PixelHeight>64000000) throw new RuleException("Imagem acima de 64 megapixels.");
  return (frame.PixelWidth,frame.PixelHeight);
 }
 public static (int Width,int Height) ValidateResult(byte[] bytes)
 { if(bytes.Length>20*1024*1024) throw new RuleException("Imagem acima de 20 MB.");using var s=new MemoryStream(bytes);return Inspect(s); }
 public static byte[] Png(string path)
 {
  using var s=File.OpenRead(path); var source=BitmapDecoder.Create(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.Single();
  var rgb=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
  var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(rgb));using var output=new MemoryStream();encoder.Save(output);return output.ToArray();
 }
}
public sealed class ArtworkAiVault(OrderStore store)
{
 private string PathName => Path.Combine(store.Root,"openai-key.dat");
 public string Load() => File.Exists(PathName) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PathName),null,DataProtectionScope.CurrentUser)) : throw new RuleException("Configure sua chave OpenAI.");
 public void Save(string key) { Directory.CreateDirectory(store.Root);File.WriteAllBytes(PathName,ProtectedData.Protect(Encoding.UTF8.GetBytes(key),null,DataProtectionScope.CurrentUser)); }
}
public static class ArtworkAiConnection { public static string Explain(Exception error)=>UserErrors.Explain(error); }
public sealed class ArtworkAiSettingsWindow : Window
{
 public ArtworkAiSettingsWindow(OrderStore store)
 {
  Title="IA das etiquetas";Width=480;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var preferences=store.ReadArtworkAiPreferences();var panel=new StackPanel{Margin=new Thickness(20)};
  panel.Children.Add(new TextBlock{Text="Sua chave da API OpenAI (vazio mantém a chave salva)",TextWrapping=TextWrapping.Wrap});
  var key=new PasswordBox{Margin=new Thickness(0,8,0,12)};panel.Children.Add(key);
  panel.Children.Add(new TextBlock{Text="Modelo de imagem habilitado na sua conta"});
  var model=new TextBox{Text=preferences.ImageModel};panel.Children.Add(model);
  var enabled=new CheckBox{Content="Habilitar geração por IA",IsChecked=preferences.Enabled,Margin=new Thickness(0,12,0,12)};panel.Children.Add(enabled);
  panel.Children.Add(new TextBlock{Text="Cada geração pode ter cobrança da API. Nenhuma chamada é feita ao salvar.",TextWrapping=TextWrapping.Wrap});
  var save=new Button{Content="Salvar",Margin=new Thickness(0,12,0,0)};panel.Children.Add(save);
  save.Click+=(_,_)=>{if(key.Password.Trim().Length>0)new ArtworkAiVault(store).Save(key.Password.Trim());store.SaveArtworkAiPreferences(new(enabled.IsChecked==true,true,model.Text.Trim()));Close();};Content=panel;
 }
}
