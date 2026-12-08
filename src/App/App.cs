// The application object: Fluent theme, our accent colour and the card colours.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace WhisperLite.App
{
    public class App : Application
    {
        public static string[] Args = new string[0];
        public static bool Demo;
        readonly FluentTheme fluent = new FluentTheme();
        readonly ColorPaletteResources lightPalette = new ColorPaletteResources();
        readonly ColorPaletteResources darkPalette = new ColorPaletteResources();

        public override void Initialize()
        {
            Name = "WhisperX Lite";
            fluent.Palettes[ThemeVariant.Light] = lightPalette;
            fluent.Palettes[ThemeVariant.Dark] = darkPalette;
            Styles.Add(fluent);

            var res = new ResourceDictionary();
            res.ThemeDictionaries[ThemeVariant.Light] = new ResourceDictionary
            {
                ["CardBackground"] = new SolidColorBrush(Color.Parse("#FFFFFF")),
                ["CardBorder"] = new SolidColorBrush(Color.Parse("#E3E3E8")),
                ["AppBackground"] = new SolidColorBrush(Color.Parse("#F2F2F7")),
            };
            res.ThemeDictionaries[ThemeVariant.Dark] = new ResourceDictionary
            {
                ["CardBackground"] = new SolidColorBrush(Color.Parse("#2C2C2E")),
                ["CardBorder"] = new SolidColorBrush(Color.Parse("#3A3A3C")),
                ["AppBackground"] = new SolidColorBrush(Color.Parse("#1C1C1E")),
            };
            Resources.MergedDictionaries.Add(res);
            SetAccent(MainWindow.Accents[0]);
        }

        public void SetAccent(Color c)
        {
            lightPalette.Accent = c;
            darkPalette.Accent = c;
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow = new MainWindow(Args, null, Demo);
            base.OnFrameworkInitializationCompleted();
        }
    }
}
