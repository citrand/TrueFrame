using Avalonia;
using Avalonia.Markup.Xaml;

namespace TrueFrame.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}
