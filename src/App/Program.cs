using System;
using System.Linq;
using Avalonia;

namespace WhisperLite.App
{
    static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            App.Args = args;
            App.Demo = args.Contains("--demo");
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .With(new MacOSPlatformOptions { ShowInDock = true })
                .LogToTrace();
    }
}
