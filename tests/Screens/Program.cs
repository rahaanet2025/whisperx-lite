// Renders the main window off-screen in a few looks and saves PNGs, so every
// build shows what the app looks like without a real display.

using System;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using WhisperLite;
using WhisperLite.App;

[assembly: AvaloniaTestApplication(typeof(Screens.Program))]

namespace Screens
{
    public static class Program
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>()
                .UseSkia()
                .WithInterFont()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

        public static int Main(string[] args)
        {
            string outDir = args.Length > 0 ? args[0] : "screens";
            Directory.CreateDirectory(outDir);
            string fake = Path.Combine(Path.GetTempPath(), "wxl-screens");
            Directory.CreateDirectory(Path.Combine(fake, "models"));
            int failures = 0;
            using (var session = HeadlessUnitTestSession.StartNew(typeof(Program)))
            {
                var looks = new (string name, string lang, int theme, int accent, bool log)[]
                {
                    ("main-en-light", "en", 1, 0, false),
                    ("main-en-dark", "en", 2, 4, true),
                    ("main-fa-light", "fa", 1, 6, false),
                    ("main-tr-dark", "tr", 2, 1, false),
                    ("empty-en-light", "en", 1, 0, false),
                };
                foreach (var look in looks)
                {
                    try
                    {
                        session.Dispatch(() =>
                        {
                            var w = new MainWindow(new string[0], fake, true) { Width = 1100, Height = 700 };
                            w.SetDemoModels(
                                new[] { "Persian givia turbo", "Persian Gholizadeh turbo", "English TheWhisper turbo", "English Parakeet v3", "Turkish Whisper large-v3" },
                                new[] { "Hy-MT3 7B", "Hy-MT3 1.8B" });
                            if (!look.name.StartsWith("empty"))
                            {
                                w.AddDemoJob("/videos/interview-part1.mp4", JobState.Done, "412 lines · 2m 41s", 1);
                                w.AddDemoJob("/videos/interview-part2.mp4", JobState.Working, "Transcribing 23/37  ·  61%", 0.61);
                                w.AddDemoJob("/videos/lecture-week3.mkv", JobState.Waiting, "", 0);
                                w.AddDemoJob("/videos/podcast-episode-12.m4a", JobState.Waiting, "", 0);
                                w.AddDemoJob("/videos/old-subtitles.srt", JobState.Waiting, "", 0);
                            }
                            w.DemoLook(look.lang, look.theme, look.accent, look.log);
                            w.Show();
                            Dispatcher.UIThread.RunJobs();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                            var frame = w.CaptureRenderedFrame();
                            if (frame == null) throw new Exception("no frame");
                            frame.Save(Path.Combine(outDir, look.name + ".png"));
                            w.Close();
                            Console.WriteLine("saved " + look.name);
                        }, CancellationToken.None).GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        Console.WriteLine("FAILED " + look.name + ": " + ex);
                    }
                }
            }
            return failures == 0 ? 0 : 1;
        }
    }
}
