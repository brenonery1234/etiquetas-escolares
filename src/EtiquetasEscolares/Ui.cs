using System.Windows;
namespace CentralProducao.Desktop;
public sealed class Ui : DependencyObject
{
 public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Ui), new PropertyMetadata(""));
 public static string GetIcon(DependencyObject d) => (string)d.GetValue(IconProperty);
 public static void SetIcon(DependencyObject d, string v) => d.SetValue(IconProperty,v);
 public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached("Placeholder", typeof(string), typeof(Ui), new PropertyMetadata(""));
 public static string GetPlaceholder(DependencyObject d) => (string)d.GetValue(PlaceholderProperty);
 public static void SetPlaceholder(DependencyObject d, string v) => d.SetValue(PlaceholderProperty,v);
}