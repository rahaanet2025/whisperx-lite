// The main window: the queue on the left, the choices on the right, the
// activity log underneath when it is open, and a status line at the bottom.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;

namespace WhisperLite.App
{
    public class MainWindow : Window
    {
        public readonly string AppDir;
        readonly Settings settings;
        readonly Engine engine;
        readonly ObservableCollection<Job> jobs = new ObservableCollection<Job>();
        Thread worker;
        volatile bool stopRequested;
        readonly bool demo;

        // choices (kept in settings)
        string model = "", translatorName = "", outFolder = "";
        bool srt = true, vtt, txt, fixWords = true, hintWords, skipExisting = true, useGpu = true, openFolder = true;
        double maxPiece = 8;
        readonly HashSet<string> translateTo = new HashSet<string>();
        int appearance, accent;
        bool logVisible;
        public string UiLang = "en";
        List<string> models = new List<string>(), translators = new List<string>();

        // controls that change while working
        ListBox queueList;
        Panel emptyPanel;
        TextBlock queueSub, statusTitle, statusDetail, modelCaption;
        ProgressBar statusBar;
        Button startButton;
        TextBox logBox;
        Border logCard;
        ComboBox modelBox, translatorBox, saveBox;
        readonly System.Text.StringBuilder logText = new System.Text.StringBuilder();
        string statusT = "", statusD = "";
        int statusMode;

        static readonly string[] LanguageOrder = { "Persian", "English", "Turkish" };
        public static readonly Color[] Accents = {
            Color.Parse("#0A84FF"), Color.Parse("#BF5AF2"), Color.Parse("#FF375F"), Color.Parse("#FF453A"),
            Color.Parse("#FF9F0A"), Color.Parse("#FFD60A"), Color.Parse("#30D158"), Color.Parse("#8E8E93") };

        string T(string key) => Strings.Get(UiLang, key);
        string T(string key, params object[] a) => string.Format(Strings.Get(UiLang, key), a);

        public MainWindow() : this(new string[0], null) { }

        public MainWindow(string[] args, string appDirOverride, bool demoMode = false)
        {
            demo = demoMode;
            AppDir = appDirOverride ?? FindAppDir();
            settings = new Settings(AppDir);
            engine = new Engine(AppDir);
            engine.Log = s => AddLogSafe(s);
            Title = "WhisperX Lite";
            Width = 1100;
            Height = 700;
            MinWidth = 760;
            MinHeight = 480;
            try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://WhisperXLite/Assets/icon.png"))); } catch { }
            LoadSettings();
            RefreshModels();
            Build();
            ApplyTheme();

            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, (s, e) =>
            {
                e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
            });
            AddHandler(DragDrop.DropEvent, (s, e) =>
            {
                var files = e.Data.GetFiles();
                if (files != null) AddFiles(files.Select(f => f.TryGetLocalPath()).Where(p => p != null));
            });
            Activated += (s, e) => { if (worker == null && !demo) { RefreshModels(); RefreshInspector(); } };
            Closing += OnClosing;
            KeyDown += OnKey;

            var paths = args.Where(a => !a.StartsWith("-")).ToList();
            if (paths.Count > 0) AddFiles(paths);
            if (!demo && engine.MissingParts().Length > 0)
                Note(T("not_installed"), T("not_installed_d"), 3);
            else if (!demo && models.Count == 0)
                Note(T("no_models"), T("no_models_d"), 3);
        }

        public static string FindAppDir()
        {
            string env = Environment.GetEnvironmentVariable("WXL_HOME");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            string here = AppContext.BaseDirectory;
            if (Directory.Exists(Path.Combine(here, "engine")) || Directory.Exists(Path.Combine(here, "models"))) return here;
            try
            {
                foreach (var l in File.ReadAllLines(Path.Combine(Platform.ConfigDir, "install.ini")))
                    if (l.StartsWith("dir=") && Directory.Exists(l.Substring(4).Trim())) return l.Substring(4).Trim();
            }
            catch { }
            return here;
        }

        string ModelsDir => Path.Combine(AppDir, "models");

        // ================================================================== settings

        void LoadSettings()
        {
            srt = settings.Get("srt", true);
            vtt = settings.Get("vtt", false);
            txt = settings.Get("txt", false);
            fixWords = settings.Get("fix_words", true);
            hintWords = settings.Get("hint_words", false);
            skipExisting = settings.Get("skip_existing", true);
            useGpu = settings.Get("gpu", true);
            openFolder = settings.Get("open_folder", true);
            maxPiece = settings.Get("max_piece", 8.0);
            outFolder = settings.Get("output_folder", "");
            if (settings.Get("save_mode", "next") != "folder" || !Directory.Exists(outFolder)) outFolder = "";
            appearance = Math.Max(0, Array.IndexOf(new[] { "auto", "light", "dark" }, settings.Get("appearance", "auto")));
            accent = Math.Max(0, Math.Min(Accents.Length - 1, (int)settings.Get("accent", 0.0)));
            logVisible = settings.Get("log_visible", false);
            foreach (var c in settings.Get("translate_to", "").Split(',')) if (Lang.Codes.Contains(c)) translateTo.Add(c);
            translatorName = settings.Get("translator", "Hy-MT3 7B");
            model = settings.Get("model", "Persian givia turbo");
            UiLang = settings.Get("ui_lang", Strings.Default());
            if (!Strings.Languages.Contains(UiLang)) UiLang = "en";
            double w = settings.Get("win_w", 0.0), h = settings.Get("win_h", 0.0);
            if (w >= MinWidth && h >= MinHeight) { Width = w; Height = h; }
            if (settings.Get("win_max", false)) WindowState = WindowState.Maximized;
        }

        void SaveSettings()
        {
            if (demo) return;
            settings.Set("srt", srt);
            settings.Set("vtt", vtt);
            settings.Set("txt", txt);
            settings.Set("fix_words", fixWords);
            settings.Set("hint_words", hintWords);
            settings.Set("skip_existing", skipExisting);
            settings.Set("gpu", useGpu);
            settings.Set("open_folder", openFolder);
            settings.Set("max_piece", maxPiece);
            settings.Set("save_mode", outFolder.Length > 0 ? "folder" : "next");
            settings.Set("output_folder", outFolder);
            settings.Set("appearance", new[] { "auto", "light", "dark" }[appearance]);
            settings.Set("accent", accent);
            settings.Set("log_visible", logVisible);
            settings.Set("translate_to", string.Join(",", Lang.Codes.Where(translateTo.Contains)));
            settings.Set("translator", translatorName);
            settings.Set("model", model);
            settings.Set("ui_lang", UiLang);
            settings.Set("win_max", WindowState == WindowState.Maximized);
            if (WindowState == WindowState.Normal)
            {
                settings.Set("win_w", Width);
                settings.Set("win_h", Height);
            }
            settings.Save();
        }

        void RefreshModels()
        {
            models = Directory.Exists(ModelsDir)
                ? Directory.GetFiles(ModelsDir, "*.bin").Select(Path.GetFileNameWithoutExtension)
                    .Where(n => n.IndexOf("silero", StringComparison.OrdinalIgnoreCase) < 0 && !n.EndsWith(".f16", StringComparison.OrdinalIgnoreCase))
                    .ToList()
                : new List<string>();
            models = models.OrderBy(n => { int i = Array.IndexOf(LanguageOrder, ModelInfo.Describe(n).LanguageName); return i < 0 ? 99 : i; })
                           .ThenBy(n => ModelInfo.Describe(n).Note == "Most accurate" ? 0 : 1).ThenBy(n => n).ToList();
            if (!models.Contains(model)) model = models.FirstOrDefault() ?? "";
            string tdir = Path.Combine(ModelsDir, "translate");
            translators = Directory.Exists(tdir)
                ? Directory.GetFiles(tdir, "*.gguf").Select(Path.GetFileNameWithoutExtension)
                    .OrderBy(n => n.StartsWith("Hy-MT3 7B") ? 0 : 1).ThenBy(n => n).ToList()
                : new List<string>();
            if (!translators.Contains(translatorName)) translatorName = translators.FirstOrDefault() ?? "";
        }

        public void SetDemoModels(IEnumerable<string> speech, IEnumerable<string> translate)
        {
            models = speech.ToList();
            translators = translate.ToList();
            model = models.FirstOrDefault() ?? "";
            translatorName = translators.FirstOrDefault() ?? "";
            RefreshInspector();
        }

        // ================================================================== layout

        void Build()
        {
            FlowDirection = UiLang == "fa" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            FontFamily = new FontFamily("fonts:Inter#Inter, avares://WhisperXLite/Assets/Fonts#Vazirmatn");
            if (UiLang == "fa") FontFamily = new FontFamily("avares://WhisperXLite/Assets/Fonts#Vazirmatn, fonts:Inter#Inter");

            this.Bind(BackgroundProperty, this.GetResourceObservable("AppBackground"));
            var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(0) };
            root.Children.Add(Toolbar());
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,330"), Margin = new Thickness(14, 0, 14, 8) };
            Grid.SetRow(body, 1);
            var queueCard = QueuePanel();
            body.Children.Add(queueCard);
            var inspector = Inspector();
            Grid.SetColumn(inspector, 1);
            body.Children.Add(inspector);
            root.Children.Add(body);

            logBox = new TextBox
            {
                IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, SF Mono, DejaVu Sans Mono, monospace"),
                FontSize = 12, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                FlowDirection = FlowDirection.LeftToRight, Text = logText.ToString(),
            };
            logCard = new Border
            {
                Child = logBox, Height = 170, Margin = new Thickness(14, 0, 14, 8), Padding = new Thickness(6),
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), IsVisible = logVisible,
            };
            Card(logCard);
            Grid.SetRow(logCard, 2);
            root.Children.Add(logCard);
            root.Children.Add(StatusBar());
            Content = root;
            if (statusT.Length > 0) Note(statusT, statusD, statusMode);
            RefreshAll();
        }

        static void Card(Border b)
        {
            b.Bind(Border.BackgroundProperty, b.GetResourceObservable("CardBackground"));
            b.Bind(Border.BorderBrushProperty, b.GetResourceObservable("CardBorder"));
        }

        static PathIcon Glyph(string data, double size = 16) =>
            new PathIcon { Data = StreamGeometry.Parse(data), Width = size, Height = size, FlowDirection = FlowDirection.LeftToRight };

        // Latin text (file names, engine messages) inside a right-to-left window: keep it
        // left-to-right so numbers and words stay in order, but aligned to the right.
        public static void Bidi(TextBlock t, string text, bool rtlWindow)
        {
            t.Text = text;
            bool persian = text != null && text.Any(c => c >= (char)0x0600 && c <= (char)0x06FF);
            if (rtlWindow && !persian)
            {
                t.FlowDirection = FlowDirection.LeftToRight;
                t.TextAlignment = TextAlignment.Right;
            }
            else
            {
                t.ClearValue(FlowDirectionProperty);
                t.ClearValue(TextBlock.TextAlignmentProperty);
            }
        }

        const string GPlus = "M11 5h2v6h6v2h-6v6h-2v-6H5v-2h6z";
        const string GFolder = "M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z";
        const string GTrash = "M9 3h6l1 2h4v2H4V5h4zM6 9h12l-1 11a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2z";
        const string GDone = "M9 16.2l-4.2-4.2-1.4 1.4L9 19 21 7l-1.4-1.4z";
        const string GList = "M4 6h16v2H4zm0 5h16v2H4zm0 5h10v2H4z";
        const string GLook = "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18zm0 2v14a7 7 0 0 1 0-14z";
        const string GPlay = "M8 5v14l11-7z";
        const string GStop = "M7 7h10v10H7z";

        Button ToolButton(string geometry, string tip, Action click)
        {
            var b = new Button { Content = Glyph(geometry), Padding = new Thickness(9, 7), Margin = new Thickness(2, 0) };
            b.Classes.Add("tool");
            ToolTip.SetTip(b, tip);
            b.Click += (s, e) => click();
            return b;
        }

        Control Toolbar()
        {
            var bar = new DockPanel { Margin = new Thickness(16, 12, 14, 10), LastChildFill = false };
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            try
            {
                title.Children.Add(new Image
                {
                    Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://WhisperXLite/Assets/icon.png"))),
                    Width = 26, Height = 26,
                });
            }
            catch { }
            title.Children.Add(new TextBlock { Text = "WhisperX Lite", FontSize = 19, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(title, Dock.Left);
            bar.Children.Add(title);

            startButton = new Button { Padding = new Thickness(16, 7), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            startButton.Classes.Add("accent");
            startButton.Click += (s, e) => { if (worker == null) StartQueue(); else StopQueue(); };
            DockPanel.SetDock(startButton, Dock.Right);
            bar.Children.Add(startButton);

            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            tools.Children.Add(ToolButton(GPlus, T("tip_add") + "  (" + (Platform.Mac ? "⌘O" : "Ctrl+O") + ")", () => _ = PickFiles()));
            tools.Children.Add(ToolButton(GFolder, T("tip_folder"), () => _ = PickFolder()));
            tools.Children.Add(ToolButton(GTrash, T("tip_remove") + "  (Delete)", RemoveSelected));
            tools.Children.Add(ToolButton(GDone, T("tip_clear"), ClearFinished));
            tools.Children.Add(ToolButton(GList, T("tip_log"), ToggleLog));
            var look = ToolButton(GLook, T("tip_look"), () => { });
            look.Flyout = new Flyout { Content = AppearancePanel(), Placement = PlacementMode.BottomEdgeAlignedRight };
            tools.Children.Add(look);
            DockPanel.SetDock(tools, Dock.Right);
            bar.Children.Add(tools);
            return bar;
        }

        Control QueuePanel()
        {
            var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0), Padding = new Thickness(4) };
            Card(card);
            var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            var head = new StackPanel { Margin = new Thickness(14, 10, 14, 6) };
            head.Children.Add(new TextBlock { Text = T("queue"), FontSize = 17, FontWeight = FontWeight.SemiBold });
            queueSub = new TextBlock { Opacity = 0.65, FontSize = 12.5 };
            head.Children.Add(queueSub);
            grid.Children.Add(head);

            queueList = new ListBox
            {
                ItemsSource = jobs, SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent,
                ItemTemplate = new FuncDataTemplate<Job>((j, _) => new JobRow(j, this), false),
            };
            queueList.DoubleTapped += (s, e) => { var j = queueList.SelectedItem as Job; if (j != null) Reveal(j); };
            var stack = new Panel();
            stack.Children.Add(queueList);
            emptyPanel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 10,
            };
            emptyPanel.Children.Add(new PathIcon { Data = StreamGeometry.Parse("M4 5h16a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1zm6 4v6l5-3z"),
                                                   Width = 46, Height = 46, Opacity = 0.35 });
            emptyPanel.Children.Add(new TextBlock { Text = T("empty_title"), FontSize = 16, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            emptyPanel.Children.Add(new TextBlock { Text = T("empty_sub"), Opacity = 0.6, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 340 });
            var add = new Button { Content = T("add_files"), HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 7), Margin = new Thickness(0, 6, 0, 0) };
            add.Classes.Add("accent");
            add.Click += (s, e) => _ = PickFiles();
            emptyPanel.Children.Add(add);
            stack.Children.Add(emptyPanel);
            Grid.SetRow(stack, 1);
            grid.Children.Add(stack);
            card.Child = grid;
            jobs.CollectionChanged += (s, e) => RefreshAll();
            return card;
        }

        // ------------------------------------------------------------------ inspector

        StackPanel inspectorStack;

        Control Inspector()
        {
            inspectorStack = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 6, 0) };
            var scroll = new ScrollViewer { Content = inspectorStack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(14, 8, 8, 12), Child = scroll };
            Card(card);
            FillInspector();
            return card;
        }

        void RefreshInspector()
        {
            if (inspectorStack == null) return;
            FillInspector();
            RefreshAll();
        }

        static TextBlock Header(string text) =>
            new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Opacity = 0.6, Margin = new Thickness(0, 12, 0, 4) };

        static Control Row(string label, Control right, string tip = null)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 2) };
            var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            g.Children.Add(t);
            Grid.SetColumn(right, 1);
            right.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(right);
            if (tip != null) ToolTip.SetTip(g, tip);
            return g;
        }

        ToggleSwitch Switch(bool on, Action<bool> changed)
        {
            var s = new ToggleSwitch { IsChecked = on, OnContent = "", OffContent = "", MinWidth = 0, Margin = new Thickness(0, -4) };
            s.IsCheckedChanged += (o, e) => { changed(s.IsChecked == true); SaveSettings(); };
            return s;
        }

        void FillInspector()
        {
            var p = inspectorStack;
            p.Children.Clear();

            // ---- model
            p.Children.Add(Header(T("sec_model")));
            modelBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var n in models)
            {
                var info = ModelInfo.Describe(n);
                modelBox.Items.Add(new ComboBoxItem { Content = n + (info.Note.Length > 0 ? "  ·  " + NoteText(info.Note) : ""), Tag = n });
            }
            if (models.Count == 0) modelBox.Items.Add(new ComboBoxItem { Content = T("no_models"), IsEnabled = false });
            modelBox.SelectedIndex = Math.Max(0, models.IndexOf(model));
            modelBox.SelectionChanged += (s, e) =>
            {
                if (modelBox.SelectedItem is ComboBoxItem i && i.Tag is string n) { model = n; SaveSettings(); RefreshAll(); }
            };
            ToolTip.SetTip(modelBox, T("tip_model"));
            p.Children.Add(modelBox);
            modelCaption = new TextBlock { Opacity = 0.6, FontSize = 12, Margin = new Thickness(2, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            p.Children.Add(modelCaption);
            var more = new Button { Content = T("add_models"), Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 4), FontSize = 12.5 };
            more.Click += (s, e) => RunInstaller();
            ToolTip.SetTip(more, T("tip_add_models"));
            p.Children.Add(more);

            // ---- subtitles
            p.Children.Add(Header(T("sec_subs")));
            var lengths = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var values = new[] { 5.0, 8.0, 12.0 };
            var names = new[] { T("len_short"), T("len_normal"), T("len_long") };
            for (int i = 0; i < 3; i++)
            {
                double v = values[i];
                var b = new ToggleButton { Content = names[i], IsChecked = Math.Abs(maxPiece - v) < 0.1, Padding = new Thickness(10, 4), FontSize = 12.5 };
                b.Click += (s, e) => { maxPiece = v; SaveSettings(); FillInspector(); };
                lengths.Children.Add(b);
            }
            p.Children.Add(Row(T("length"), lengths, T("tip_length")));

            saveBox = new ComboBox { MinWidth = 150, MaxWidth = 190 };
            saveBox.Items.Add(new ComboBoxItem { Content = T("save_next"), Tag = "" });
            if (outFolder.Length > 0) saveBox.Items.Add(new ComboBoxItem { Content = Path.GetFileName(outFolder.TrimEnd('/', '\\')), Tag = outFolder });
            saveBox.Items.Add(new ComboBoxItem { Content = T("save_choose"), Tag = "?" });
            saveBox.SelectedIndex = outFolder.Length > 0 ? 1 : 0;
            saveBox.SelectionChanged += async (s, e) =>
            {
                if (!(saveBox.SelectedItem is ComboBoxItem i)) return;
                string tag = i.Tag as string;
                if (tag == "?") await PickOutputFolder();
                else if (tag != null && tag != outFolder) { outFolder = tag; SaveSettings(); }
            };
            ToolTip.SetTip(saveBox, outFolder.Length > 0 ? outFolder : T("tip_save"));
            p.Children.Add(Row(T("save_to"), saveBox));

            var formats = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            formats.Children.Add(Check("SRT", srt, v => srt = v));
            formats.Children.Add(Check("VTT", vtt, v => vtt = v));
            formats.Children.Add(Check("TXT", txt, v => txt = v));
            p.Children.Add(Row(T("formats"), formats, T("tip_formats")));

            // ---- translation
            p.Children.Add(Header(T("sec_trans")));
            var langs = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var code in Lang.Codes)
            {
                string c = code;
                var b = new ToggleButton { Content = T("lang_" + c), IsChecked = translateTo.Contains(c), Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 4, 4), FontSize = 12.5 };
                b.Click += (s, e) => { if (b.IsChecked == true) translateTo.Add(c); else translateTo.Remove(c); SaveSettings(); RefreshAll(); };
                langs.Children.Add(b);
            }
            ToolTip.SetTip(langs, T("tip_translate"));
            p.Children.Add(langs);
            translatorBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 0) };
            foreach (var n in translators)
                translatorBox.Items.Add(new ComboBoxItem { Content = n + "  ·  " + NoteText(n.StartsWith("Hy-MT3 7B") ? "Most accurate" : n.StartsWith("Hy-MT3 1.8B") ? "Fastest" : ""), Tag = n });
            if (translators.Count == 0) translatorBox.Items.Add(new ComboBoxItem { Content = T("no_translator"), IsEnabled = false });
            translatorBox.SelectedIndex = Math.Max(0, translators.IndexOf(translatorName));
            translatorBox.SelectionChanged += (s, e) =>
            {
                if (translatorBox.SelectedItem is ComboBoxItem i && i.Tag is string n) { translatorName = n; SaveSettings(); }
            };
            ToolTip.SetTip(translatorBox, T("tip_translator"));
            p.Children.Add(translatorBox);

            // ---- options
            p.Children.Add(Header(T("sec_options")));
            var fixRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var edit = new Button { Content = T("edit_list"), Padding = new Thickness(8, 2), FontSize = 12 };
            edit.Click += (s, e) => EditWordList();
            fixRow.Children.Add(edit);
            fixRow.Children.Add(Switch(fixWords, v => fixWords = v));
            p.Children.Add(Row(T("opt_fix"), fixRow, T("tip_fix")));
            p.Children.Add(Row(T("opt_hint"), Switch(hintWords, v => hintWords = v), T("tip_hint")));
            p.Children.Add(Row(T("opt_skip"), Switch(skipExisting, v => skipExisting = v), T("tip_skip")));
            p.Children.Add(Row(T("opt_gpu"), Switch(useGpu, v => useGpu = v), T("tip_gpu")));
            p.Children.Add(Row(T("opt_open"), Switch(openFolder, v => openFolder = v), T("tip_open")));
        }

        CheckBox Check(string text, bool on, Action<bool> changed)
        {
            var c = new CheckBox { Content = text, IsChecked = on, MinWidth = 0, FontSize = 12.5 };
            c.IsCheckedChanged += (s, e) =>
            {
                changed(c.IsChecked == true);
                if (!srt && !vtt && !txt) { srt = true; FillInspector(); }
                SaveSettings();
            };
            return c;
        }

        string NoteText(string note)
        {
            switch (note)
            {
                case "Most accurate": return T("note_accurate");
                case "Second opinion": return T("note_second");
                case "Fastest": return T("note_fastest");
                case "Faster": return T("note_faster");
                default: return note;
            }
        }

        Control AppearancePanel()
        {
            var p = new StackPanel { Spacing = 8, Width = 280, Margin = new Thickness(4) };
            p.Children.Add(new TextBlock { Text = T("appearance"), FontWeight = FontWeight.SemiBold });
            var theme = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var themes = new[] { T("theme_auto"), T("theme_light"), T("theme_dark") };
            var themeButtons = new List<ToggleButton>();
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var b = new ToggleButton { Content = themes[i], IsChecked = appearance == i, Padding = new Thickness(10, 4) };
                b.Click += (s, e) =>
                {
                    appearance = k;
                    foreach (var x in themeButtons) x.IsChecked = x == b;
                    ApplyTheme();
                    SaveSettings();
                };
                themeButtons.Add(b);
                theme.Children.Add(b);
            }
            p.Children.Add(theme);
            p.Children.Add(new TextBlock { Text = T("accent"), Opacity = 0.7, FontSize = 12.5 });
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            for (int i = 0; i < Accents.Length; i++)
            {
                int k = i;
                var dot = new Button
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Padding = new Thickness(0),
                    Background = new SolidColorBrush(Accents[i]), BorderThickness = new Thickness(accent == i ? 3 : 0),
                    BorderBrush = Brushes.White,
                };
                dot.Click += (s, e) =>
                {
                    accent = k;
                    foreach (var c in dots.Children.OfType<Button>()) c.BorderThickness = new Thickness(c == dot ? 3 : 0);
                    ApplyTheme();
                    SaveSettings();
                };
                dots.Children.Add(dot);
            }
            p.Children.Add(dots);
            p.Children.Add(new TextBlock { Text = T("ui_language"), Opacity = 0.7, FontSize = 12.5 });
            var langs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var l in Strings.Languages)
            {
                string code = l;
                var b = new ToggleButton { Content = Strings.Get(code, "self"), IsChecked = UiLang == code, Padding = new Thickness(10, 4) };
                b.Click += (s, e) => { UiLang = code; if (worker == null) statusT = ""; SaveSettings(); Build(); ApplyTheme(); };
                langs.Children.Add(b);
            }
            p.Children.Add(langs);
            return p;
        }

        Control StatusBar()
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,220"), Margin = new Thickness(18, 2, 18, 12) };
            var texts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            statusTitle = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 520 };
            statusDetail = new TextBlock { Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 };
            texts.Children.Add(statusTitle);
            texts.Children.Add(statusDetail);
            g.Children.Add(texts);
            statusBar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, MinHeight = 6, VerticalAlignment = VerticalAlignment.Center, IsVisible = false, CornerRadius = new CornerRadius(3) };
            Grid.SetColumn(statusBar, 1);
            g.Children.Add(statusBar);
            Grid.SetRow(g, 3);
            return g;
        }

        // ================================================================== theme

        void ApplyTheme()
        {
            var app = Application.Current;
            if (app == null) return;
            app.RequestedThemeVariant = appearance == 1 ? ThemeVariant.Light : appearance == 2 ? ThemeVariant.Dark : ThemeVariant.Default;
            if (app is App a) a.SetAccent(Accents[accent]);
        }

        // ================================================================== status

        void Note(string t, string d, int mode)
        {
            statusT = t; statusD = d; statusMode = mode;
            if (statusTitle == null) return;
            statusTitle.Text = t;
            statusDetail.Text = d;
            if (mode == 3) statusTitle.Foreground = new SolidColorBrush(Color.Parse("#E5484D"));
            else if (mode == 2) statusTitle.Foreground = new SolidColorBrush(Color.Parse("#28A745"));
            else statusTitle.ClearValue(TextBlock.ForegroundProperty);
        }

        void RefreshAll()
        {
            if (queueSub == null) return;
            int waiting = jobs.Count(j => j.State == JobState.Waiting), done = jobs.Count(j => j.State == JobState.Done),
                failed = jobs.Count(j => j.State == JobState.Failed);
            queueSub.Text = jobs.Count == 0 ? T("queue_empty") : T("queue_counts", jobs.Count, waiting, done) + (failed > 0 ? T("queue_failed", failed) : "");
            emptyPanel.IsVisible = jobs.Count == 0;
            bool running = worker != null;
            startButton.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { Glyph(running ? GStop : GPlay, 14), new TextBlock { Text = running ? T("stop") : T("start"), VerticalAlignment = VerticalAlignment.Center } },
            };
            startButton.IsEnabled = running || waiting > 0;
            var info = ModelInfo.Describe(model);
            if (modelCaption != null)
            {
                string cap = models.Count == 0 ? T("no_models_d") :
                    (info.Language == "auto" ? T("cap_any") : T("cap_lang", T("lang_" + info.Language)));
                if (translateTo.Count > 0 && models.Count > 0)
                    cap += "  ·  " + T("cap_translate", string.Join(", ", Lang.Codes.Where(c => translateTo.Contains(c) && c != info.Language).Select(c => T("lang_" + c))));
                modelCaption.Text = cap;
            }
            if (inspectorStack != null) inspectorStack.IsEnabled = !running;
            if (!running && statusT.Length == 0) Note(T("ready"), jobs.Count == 0 ? T("ready_d") : "", 0);
        }

        // ================================================================== adding files

        async Task PickFiles()
        {
            var types = new FilePickerFileType(T("media_files"))
            {
                Patterns = Engine.MediaExtensions.Select(e => "*" + e).Concat(new[] { "*.srt" }).ToList(),
            };
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("tip_add"), AllowMultiple = true, FileTypeFilter = new[] { types, FilePickerFileTypes.All },
                SuggestedStartLocation = await StartDir(),
            });
            AddFiles(files.Select(f => f.TryGetLocalPath()).Where(p => p != null));
        }

        async Task PickFolder()
        {
            var dirs = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("tip_folder"), AllowMultiple = true, SuggestedStartLocation = await StartDir() });
            AddFiles(dirs.Select(f => f.TryGetLocalPath()).Where(p => p != null));
        }

        async Task PickOutputFolder()
        {
            var dirs = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("save_choose") });
            string p = dirs.Select(d => d.TryGetLocalPath()).FirstOrDefault(x => x != null);
            if (p != null) outFolder = p;
            SaveSettings();
            FillInspector();
        }

        async Task<IStorageFolder> StartDir()
        {
            string last = settings.Get("last_dir", "");
            if (last.Length == 0 || !Directory.Exists(last)) return null;
            try { return await StorageProvider.TryGetFolderFromPathAsync(last); } catch { return null; }
        }

        public void AddFiles(IEnumerable<string> paths)
        {
            int added = 0;
            string lastDir = null;
            foreach (var p in paths)
            {
                IEnumerable<string> files;
                if (Directory.Exists(p))
                {
                    lastDir = p;
                    try
                    {
                        files = Directory.GetFiles(p, "*", SearchOption.AllDirectories)
                                         .Where(f => Engine.IsMedia(f) && !Path.GetFileName(f).StartsWith("."))
                                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
                    }
                    catch { continue; }
                }
                else if (File.Exists(p) && (Engine.IsMedia(p) || p.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)))
                {
                    files = new[] { p };
                    lastDir = Path.GetDirectoryName(p);
                }
                else continue;
                foreach (var f in files)
                {
                    if (jobs.Any(j => string.Equals(j.Path, f, StringComparison.OrdinalIgnoreCase))) continue;
                    // a .fixed.srt or a translation is our own output, not a new job
                    if (Path.GetFileName(f).EndsWith(".fixed.srt", StringComparison.OrdinalIgnoreCase)) continue;
                    jobs.Add(new Job(f));
                    added++;
                }
            }
            if (lastDir != null && !demo) { settings.Set("last_dir", lastDir); settings.Save(); }
            if (added > 0 && worker == null) Note(T("added", added), T("added_d"), 0);
            RefreshAll();
        }

        // Used by the screenshot tests: choose language, theme, accent and log without touching settings.
        public void DemoLook(string lang, int theme, int accentIndex, bool showLog)
        {
            UiLang = lang;
            appearance = theme;
            accent = accentIndex;
            logVisible = showLog;
            statusT = "";
            if (showLog && logText.Length == 0)
            {
                logText.Append("---- 2026-01-01 10:00  model: Persian givia turbo\n");
                logText.Append("interview-part1.mp4\n  speech found: 41 pieces, 18:22 of 19:05\n  -> Done  ·  412 lines · 2m 41s\n");
                logText.Append("interview-part2.mp4\n  speech found: 37 pieces, 16:58 of 17:40\n");
            }
            Build();
            ApplyTheme();
        }

        public void AddDemoJob(string path, JobState state, string detail, double progress)
        {
            jobs.Add(new Job(path) { State = state, Detail = detail, Progress = progress });
        }

        void RemoveSelected()
        {
            foreach (var j in queueList.SelectedItems.OfType<Job>().Where(j => j.State != JobState.Working).ToList()) jobs.Remove(j);
        }

        void ClearFinished()
        {
            foreach (var j in jobs.Where(j => j.State == JobState.Done || j.State == JobState.Skipped).ToList()) jobs.Remove(j);
        }

        public void Reveal(Job j)
        {
            Platform.Reveal(j.Output != null && File.Exists(j.Output) ? j.Output : j.Path);
        }

        public void OpenOutput(Job j)
        {
            if (j.Output != null && File.Exists(j.Output)) Platform.Open(j.Output);
        }

        public void Again(Job j)
        {
            if (j.State == JobState.Working) return;
            j.State = JobState.Waiting;
            j.Detail = "";
            j.Progress = 0;
            j.Again = true;
            RefreshAll();
        }

        public void Remove(Job j)
        {
            if (j.State != JobState.Working) jobs.Remove(j);
        }

        public string Tr(string key) => T(key);

        void ToggleLog()
        {
            logVisible = !logVisible;
            logCard.IsVisible = logVisible;
            SaveSettings();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            var cmd = Platform.Mac ? KeyModifiers.Meta : KeyModifiers.Control;
            if (e.Key == Key.O && e.KeyModifiers == cmd) { _ = PickFiles(); e.Handled = true; }
            else if ((e.Key == Key.Delete || (Platform.Mac && e.Key == Key.Back)) && queueList.IsKeyboardFocusWithin) { RemoveSelected(); e.Handled = true; }
            else if (e.Key == Key.Enter && queueList.SelectedItem is Job j) { Reveal(j); e.Handled = true; }
        }

        void EditWordList()
        {
            string path = Engine.WordListPath(AppDir);
            if (!File.Exists(path))
            {
                try
                {
                    Directory.CreateDirectory(Platform.ConfigDir);
                    path = Path.Combine(Platform.ConfigDir, "trading-words.txt");
                    string example = Path.Combine(AppDir, "trading-words.example.txt");
                    if (File.Exists(example)) File.Copy(example, path);
                    else File.WriteAllText(path, "# wrong spelling | another wrong spelling => right text\n", new System.Text.UTF8Encoding(false));
                }
                catch { }
            }
            Platform.Open(path);
        }

        void RunInstaller()
        {
            string setup = Path.Combine(AppDir, Platform.Exe("wxl-setup"));
            if (!File.Exists(setup)) { Note(T("no_setup"), setup, 3); return; }
            try
            {
                if (Platform.Windows) Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true, WorkingDirectory = AppDir });
                else if (Platform.Mac) Process.Start(new ProcessStartInfo("open", "-a Terminal \"" + setup + "\"") { UseShellExecute = false });
                else
                {
                    foreach (var term in new[] { "x-terminal-emulator", "gnome-terminal", "konsole", "xfce4-terminal", "xterm" })
                    {
                        string sep = term == "gnome-terminal" ? "--" : "-e";
                        try
                        {
                            var psi = new ProcessStartInfo(term) { UseShellExecute = false };
                            psi.ArgumentList.Add(sep);
                            psi.ArgumentList.Add(setup);
                            Process.Start(psi);
                            break;
                        }
                        catch { }
                    }
                }
                Note(T("setup_opened"), T("setup_opened_d"), 0);
            }
            catch (Exception ex) { Note(T("no_setup"), ex.Message, 3); }
        }

        // ================================================================== log

        void AddLog(string s)
        {
            logText.Append(s).Append('\n');
            if (logText.Length > 400000) logText.Remove(0, logText.Length - 300000);
            if (logBox != null)
            {
                logBox.Text = logText.ToString();
                logBox.CaretIndex = logBox.Text.Length;
            }
        }

        void AddLogSafe(string s) { Dispatcher.UIThread.Post(() => AddLog(s)); }

        // ================================================================== running

        JobOptions Options()
        {
            var o = new JobOptions
            {
                ModelPath = Path.Combine(ModelsDir, model + ".bin"),
                Srt = srt, Vtt = vtt, Txt = txt,
                FixWords = fixWords,
                HintWords = hintWords,
                UseGpu = useGpu,
                SkipExisting = skipExisting,
                OutputFolder = outFolder,
                MaxPiece = maxPiece,
                TranslatorPath = translatorName.Length > 0 ? Path.Combine(ModelsDir, "translate", translatorName + ".gguf") : null,
            };
            foreach (var c in Lang.Codes) if (translateTo.Contains(c)) o.TranslateTo.Add(c);
            return o;
        }

        void StartQueue()
        {
            if (worker != null) return;
            if (models.Count == 0) { Note(T("no_models"), T("no_models_d"), 3); return; }
            string missing = engine.MissingParts();
            if (missing.Length > 0) { Note(T("missing_parts"), missing, 3); return; }
            SaveSettings();
            var opts = Options();
            stopRequested = false;
            statusT = "";
            worker = new Thread(() => Work(opts)) { IsBackground = true, Name = "queue" };
            AddLog("---- " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  model: " + model);
            RefreshAll();
            worker.Start();
        }

        void StopQueue()
        {
            stopRequested = true;
            engine.Cancel();
            Note(T("stopping"), "", 3);
        }

        void Work(JobOptions opts)
        {
            Platform.KeepAwake(true);
            int ok = 0, skipped = 0, failed = 0;
            string lastOutput = null;
            var total = Stopwatch.StartNew();
            try
            {
                while (!stopRequested)
                {
                    Job job = null;
                    int index = 0, count = 0;
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        job = jobs.FirstOrDefault(j => j.State == JobState.Waiting);
                        count = jobs.Count(j => j.State == JobState.Waiting) + ok + skipped + failed;
                        index = ok + skipped + failed + 1;
                        if (job != null)
                        {
                            job.State = JobState.Working;
                            job.Stopped = false;
                            job.Progress = 0;
                            job.Detail = T("starting");
                            queueList.ScrollIntoView(job);
                            Note(T("file_of", index, count, job.Name), "", 1);
                            statusBar.IsVisible = true;
                            statusBar.Value = 0;
                            RefreshAll();
                        }
                    });
                    if (job == null) break;
                    var current = job;
                    var o = opts;
                    if (current.Again) { o = Options(); o.SkipExisting = false; current.Again = false; }
                    engine.Stage = (text, frac) => Dispatcher.UIThread.Post(() =>
                    {
                        current.Detail = StageText(text) + "  ·  " + (int)(frac * 100) + "%";
                        current.Progress = frac;
                        statusBar.Value = frac;
                    });
                    engine.Preview = t => Dispatcher.UIThread.Post(() => Bidi(statusDetail, t, UiLang == "fa"));
                    AddLogSafe(current.Name);
                    var r = engine.Run(current.Path, o);
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        current.Output = r.MainOutput;
                        current.Progress = r.State == JobState.Done ? 1 : 0;
                        switch (r.State)
                        {
                            case JobState.Done:
                                ok++; lastOutput = r.MainOutput ?? lastOutput;
                                current.State = JobState.Done;
                                current.Detail = r.Message;
                                break;
                            case JobState.Skipped:
                                skipped++;
                                current.State = JobState.Skipped;
                                current.Detail = T("skipped") + "  ·  " + r.Message;
                                break;
                            case JobState.Cancelled:
                                current.State = JobState.Waiting;
                                current.Stopped = true;
                                current.Detail = T("stopped_again");
                                break;
                            default:
                                failed++;
                                current.State = JobState.Failed;
                                current.Detail = r.Message;
                                break;
                        }
                        AddLog("  -> " + current.State + "  ·  " + current.Detail);
                        RefreshAll();
                    });
                }
            }
            catch (Exception ex) { AddLogSafe("Queue error: " + ex.Message); }
            finally
            {
                engine.EndQueue();
                Platform.KeepAwake(false);
                bool stopped = stopRequested;
                string summary = (stopped ? T("stopped") : T("finished")) + "  ·  " + T("n_done", ok) +
                                 (skipped > 0 ? ", " + T("n_skipped", skipped) : "") + (failed > 0 ? ", " + T("n_failed", failed) : "");
                string detail = T("took", Engine.Clock(total.Elapsed.TotalSeconds)) + (ok > 0 ? "  ·  " + T("double_click") : "");
                Dispatcher.UIThread.Post(() =>
                {
                    worker = null;
                    statusBar.IsVisible = false;
                    Note(summary, detail, failed > 0 || stopped ? 3 : 2);
                    statusT = summary;
                    RefreshAll();
                    if (!stopped && ok > 0 && openFolder && lastOutput != null) Platform.Reveal(lastOutput);
                });
            }
        }

        string StageText(string text)
        {
            // "Transcribing 3/40" -> localised words, same numbers
            foreach (var k in new[] { "Reading audio", "Finding speech", "Transcribing", "Saving", "Starting the translator", "Translating to" })
                if (text.StartsWith(k))
                {
                    string rest = text.Substring(k.Length);
                    rest = rest.Replace("English", T("lang_en")).Replace("Persian", T("lang_fa")).Replace("Turkish", T("lang_tr"));
                    return T("stage_" + k.Replace(' ', '_').ToLowerInvariant()) + rest;
                }
            return text;
        }

        bool closingConfirmed;

        async void OnClosing(object sender, WindowClosingEventArgs e)
        {
            if (worker != null && !closingConfirmed)
            {
                e.Cancel = true;
                bool yes = await Dialogs.Confirm(this, T("close_q"), T("close_yes"), T("close_no"));
                if (!yes) return;
                closingConfirmed = true;
                stopRequested = true;
                engine.Cancel();
                await Task.Run(() => worker?.Join(3000));
                Close();
                return;
            }
            SaveSettings();
            engine.EndQueue();
        }
    }

    // One row of the queue: a coloured state mark, the name, what is happening, and progress.
    class JobRow : Border
    {
        readonly Job job;
        readonly MainWindow win;
        readonly TextBlock name, detail;
        readonly ProgressBar bar;
        readonly Border mark;

        public JobRow(Job j, MainWindow w)
        {
            job = j;
            win = w;
            Padding = new Thickness(6, 6);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
            mark = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(2, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            Grid.SetRowSpan(mark, 3);
            g.Children.Add(mark);
            name = new TextBlock { FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
            MainWindow.Bidi(name, j.Name, w.UiLang == "fa");
            Grid.SetColumn(name, 1);
            g.Children.Add(name);
            detail = new TextBlock { FontSize = 12, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(detail, 1);
            Grid.SetRow(detail, 1);
            g.Children.Add(detail);
            bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 3, MinHeight = 3, Margin = new Thickness(0, 4, 0, 0) };
            Grid.SetColumn(bar, 1);
            Grid.SetRow(bar, 2);
            g.Children.Add(bar);
            Child = g;
            ToolTip.SetTip(this, j.Path);

            var menu = new ContextMenu();
            menu.Items.Add(Item(w.Tr("menu_show"), () => w.Reveal(job)));
            menu.Items.Add(Item(w.Tr("menu_open"), () => w.OpenOutput(job)));
            menu.Items.Add(Item(w.Tr("menu_again"), () => w.Again(job)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(w.Tr("menu_remove"), () => w.Remove(job)));
            ContextMenu = menu;

            Update();
            j.PropertyChanged += OnChanged;
            DetachedFromVisualTree += (s, e) => job.PropertyChanged -= OnChanged;
            AttachedToVisualTree += (s, e) => { job.PropertyChanged -= OnChanged; job.PropertyChanged += OnChanged; Update(); };
        }

        static MenuItem Item(string text, Action a)
        {
            var m = new MenuItem { Header = text };
            m.Click += (s, e) => a();
            return m;
        }

        void OnChanged(object s, PropertyChangedEventArgs e)
        {
            if (Dispatcher.UIThread.CheckAccess()) Update();
            else Dispatcher.UIThread.Post(Update);
        }

        void Update()
        {
            string d = job.Detail;
            if (string.IsNullOrEmpty(d))
                d = job.State == JobState.Waiting ? win.Tr(job.Path.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) ? "waiting_srt" : "waiting") : "";
            MainWindow.Bidi(detail, d, win.UiLang == "fa");
            bar.Value = job.Progress;
            bar.IsVisible = job.State == JobState.Working;
            string c;
            switch (job.State)
            {
                case JobState.Working: c = "#0A84FF"; break;
                case JobState.Done: c = "#30D158"; break;
                case JobState.Skipped: c = "#8E8E93"; break;
                case JobState.Failed: c = "#FF453A"; break;
                default: c = job.Stopped ? "#FF9F0A" : "#C7C7CC"; break;
            }
            mark.Background = new SolidColorBrush(Color.Parse(c));
            detail.Foreground = job.State == JobState.Failed ? new SolidColorBrush(Color.Parse("#E5484D")) : null;
            if (job.State != JobState.Failed) detail.ClearValue(TextBlock.ForegroundProperty);
        }
    }
}
