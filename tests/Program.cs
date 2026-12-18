using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using CentralProducao.Desktop;

internal static class Program
{
 [STAThread]
 private static int Main(string[] args)
 {
  var demo=Path.GetFullPath(args[0]);
  var root=Path.Combine(demo,"isolated-data");
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/EtiquetasEscolares;component/Theme.xaml")});
  using var view=new SchoolLabelsView(root);
  var host=new Window{Content=view,Width=1440,Height=900,ShowInTaskbar=false,Left=-10000};
  Exception? failure=null;var checks=0;
  void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
  host.Loaded+=(_,_)=>host.Dispatcher.BeginInvoke(async()=>{
   try
   {
    Check(view.SelectCatalogCode("CF04"),"Código do catálogo disponível sem arquivos privados");
    view.NameBox.Text="ALUNO EXEMPLO";view.ClassBox.Text="3º ano A";view.FolderBox.Text=Path.Combine(demo,"salvos");
    var files=new Dictionary<string,string>{{"grande","caderno"},{"media","estojo"},{"redonda","potes"},{"fina","canetas"},{"mini","lapis"}}
      .ToDictionary(p=>p.Key,p=>Path.Combine(demo,p.Value+".png"));
    await view.ImportCanvaAsync(files);
    Check(view.AllModelsGrid.Children.Count==5 && view.ParentProofButton.IsEnabled,"Importação dos cinco modelos");
    view.AllModelsGrid.Children.OfType<Button>().Single(b=>(string)b.Tag=="redonda").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Check(view.ModelBox.SelectedIndex==2,"Clique na etiqueta seleciona o modelo");
    var proof=Path.Combine(demo,"print-pais.jpg");view.SaveParentProof(proof);
    var bitmap=new BitmapImage(new Uri(proof));Check(bitmap.PixelWidth==1800 && bitmap.PixelHeight==1960,"JPEG dos cinco modelos");
    for(var kitIndex=0;kitIndex<3;kitIndex++)
    {
     view.KitBox.SelectedIndex=kitIndex;view.ApproveAllModels();await view.PrepareAsync();
     Check(view.PrintPreviewImage.Source is not null && view.CutPreviewImage.Source is not null,"PDF e faca do kit "+new[]{50,100,200}[kitIndex]+": "+view.FeedbackText.Text);
     view.ReviewBox.IsChecked=true;await view.SaveAsync();
     Check(view.FeedbackText.Text.StartsWith("Kit salvo em:"),"Salvar arquivos pareados");
    }
    var manifests=Directory.GetFiles(view.FolderBox.Text,"manifest.json",SearchOption.AllDirectories);
    Check(manifests.Length==3,"Três kits exportados");
    foreach(var manifest in manifests)
    {
     using var doc=JsonDocument.Parse(File.ReadAllText(manifest));var d=doc.RootElement;
     Check(d.GetProperty("counts").EnumerateObject().Sum(p=>p.Value.GetInt32())==d.GetProperty("kit").GetInt32()
       && d.GetProperty("page_width_mm").GetDouble()<=540
       && !d.GetProperty("machine_commands_sent").GetBoolean(),"Contagem, largura e ausência de envio para máquinas");
    }
   }
   catch(Exception e){failure=e;Console.Error.WriteLine(e);}
   finally{host.Close();app.Shutdown();}
  });
  host.Show();app.Run();Console.WriteLine($"{checks} verificações");return failure is null?0:1;
 }
}
