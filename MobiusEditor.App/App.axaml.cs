using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace MobiusEditor.App
{
    public partial class App : Application
    {
        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new MainWindow(Program.Args, updates: new MobiusEditor.Shell.UpdateCheck(MainWindow.AppVersion));
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
