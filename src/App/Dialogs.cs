// Small modal dialogs drawn with Avalonia itself (no native message box on Linux).

using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WhisperLite.App
{
    public static class Dialogs
    {
        public static async Task<bool> Confirm(Window owner, string question, string yes, string no)
        {
            bool result = false;
            var w = new Window
            {
                Title = "WhisperX Lite",
                SizeToContent = SizeToContent.WidthAndHeight,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = owner.FlowDirection,
                FontFamily = owner.FontFamily,
                ShowInTaskbar = false,
            };
            var text = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, MaxWidth = 360, FontSize = 14 };
            var yesButton = new Button { Content = yes, Padding = new Thickness(14, 6) };
            yesButton.Classes.Add("accent");
            var noButton = new Button { Content = no, Padding = new Thickness(14, 6), IsDefault = true, IsCancel = true };
            yesButton.Click += (s, e) => { result = true; w.Close(); };
            noButton.Click += (s, e) => w.Close();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(noButton);
            buttons.Children.Add(yesButton);
            var panel = new StackPanel { Margin = new Thickness(22), Spacing = 18 };
            panel.Children.Add(text);
            panel.Children.Add(buttons);
            w.Content = panel;
            await w.ShowDialog(owner);
            return result;
        }
    }
}
