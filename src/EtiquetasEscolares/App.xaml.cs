using System.IO;
using System.Windows;
namespace CentralProducao.Desktop;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EtiquetasEscolares", "data");
        Directory.CreateDirectory(root);
        var view = new SchoolLabelsView(root);
        var window = new Window { Title = "Etiquetas Escolares", Width = 1440, Height = 900,
            MinWidth = 1050, MinHeight = 650, Content = view, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        window.Closing += (_, args) => { if (view.IsBusy) { args.Cancel = true; MessageBox.Show("Aguarde a operação ou clique em Cancelar."); } };
        window.Closed += (_, _) => view.Dispose();
        window.Show();
    }
}