// Renders every "Icon.*" DataTemplate of Myria.Wpf's Assets/Icons.xaml to <output>/<key>.png, so the
// Mono client shows exactly the WPF icons (Mono looks up "Icon.<item id>", else "Icon.Default", as
// WPF's IconTemplateSelector does). Re-run after icons are added or changed in Myria.Wpf:
//   dotnet run --project Tools/IconRenderer -- ..\Myria.Wpf\Assets\Icons.xaml Data\icons\items
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

const int Size = 128;
string source = args.Length > 0 ? args[0] : @"..\..\..\Myria.Wpf\Assets\Icons.xaml";
string output = args.Length > 1 ? args[1] : @"..\..\Data\icons\items";

int rendered = 0;
var thread = new Thread(() =>
{
    // The selector and the switcher style need Myria.Wpf's code; the icons themselves don't.
    string xaml = File.ReadAllText(source);
    xaml = Regex.Replace(xaml, @"\s*xmlns:selectors=""[^""]*""", "");
    xaml = Regex.Replace(xaml, @"<selectors:IconTemplateSelector[^>]*/>", "");
    xaml = Regex.Replace(xaml, @"<Style x:Key=""IconSwitcherStyle"".*?</Style>", "", RegexOptions.Singleline);
    var dictionary = (ResourceDictionary)XamlReader.Parse(xaml);

    Directory.CreateDirectory(output);
    foreach (var key in dictionary.Keys.OfType<string>().Where(k => k.StartsWith("Icon.")).Order())
    {
        if (dictionary[key] is not DataTemplate template) continue;
        // A host with the dictionary in scope, so aliases ({StaticResource Icon.Blade.Sword}) resolve.
        var host = new ContentControl { ContentTemplate = template, Content = new object(), Width = Size, Height = Size };
        host.Resources.MergedDictionaries.Add(dictionary);
        host.Measure(new Size(Size, Size));
        host.Arrange(new Rect(0, 0, Size, Size));
        host.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, key + ".png"));
        encoder.Save(file);
        rendered++;
    }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
Console.WriteLine($"Rendered {rendered} icons to {Path.GetFullPath(output)}");
