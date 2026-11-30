using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Ordexa.Core;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Ordexa.App;

/// <summary>
/// Shows details and a native preview of the selected file. Files are read into memory (or opened with
/// sharing) so the preview never blocks moving or deleting them; call <see cref="Release"/> before operations.
/// </summary>
public partial class PreviewPanel : UserControl
{
    // A read-only TextBox lays out all of its text: past a few hundred KB, selecting the file freezes the window.
    private const int MaxTextChars = 256 * 1024;
    private const long MaxPreviewBytes = 100L * 1024 * 1024;
    // shortcut: an SVG goes to the browser inline, and NavigateToString takes at most 2 MB (base64 adds a third); bigger ones are declined.
    private const long MaxSvgBytes = 1400 * 1024;

    private static readonly HashSet<string> TextExt = Set(".txt", ".md", ".csv", ".tsv", ".json", ".xml", ".log", ".yaml", ".yml", ".html", ".htm",
        ".css", ".js", ".ts", ".cs", ".py", ".java", ".c", ".cpp", ".h", ".sql", ".ps1", ".bat", ".cmd", ".reg", ".srt", ".toml", ".cfg", ".conf");
    private static readonly HashSet<string> ImageExt = Set(".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif", ".ico");
    private static readonly HashSet<string> AudioExt = Set(".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".ogg", ".opus");
    private static readonly HashSet<string> VideoExt = Set(".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".webm");
    // Old Office formats and RTF: text through the Windows Search reader (FilterReader).
    private static readonly HashSet<string> FilterExt = Set(".doc", ".dot", ".xls", ".xlt", ".ppt", ".pps", ".pot", ".rtf");

    private int _version;
    private MediaElement? _media;
    private WebView2? _web;
    private DispatcherTimer? _timer;

    public PreviewPanel() => InitializeComponent();

    public async Task ShowAsync(FileItem? item)
    {
        var version = ++_version;
        Release();
        EmptyText.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is null)
            return;

        FileIcon.Source = ShellIcons.ForFile(item.Name);
        FileName.Text = item.Name;
        TypeText.Text = $"{L.Get("Category_" + item.Category)} ({Path.GetExtension(item.Name).TrimStart('.').ToUpperInvariant()})";
        SizeText.Text = L.Size(item.Size);
        ModifiedText.Text = item.LastModified.ToString("g");
        CreatedText.Text = File.Exists(item.FullPath) ? File.GetCreationTime(item.FullPath).ToString("g") : "";
        FolderText.Text = item.Folder;
        ProgramWarning.Visibility = item.InProgramFolder ? Visibility.Visible : Visibility.Collapsed;
        // Opening a file that lives only in the cloud downloads it: ask first instead of downloading on every click.
        if (FileItem.IsOnlineOnly(item.FullPath))
        {
            ContentHost.Content = OnlineOnly(item, version);
            return;
        }
        await LoadContentAsync(item, version);
    }

    private async Task LoadContentAsync(FileItem item, int version)
    {
        ContentHost.Content = Message(L.Get("Preview_Loading"));
        UIElement content;
        try
        {
            content = item.Size == 0 ? Message(L.Get("Preview_EmptyFile"), "\uE7C3") : await BuildAsync(item);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            content = Message(L.Format("Preview_Failed", ex.Message), "\uE783", Tone.Error); // missing, locked or no permission: the reason helps
        }
        catch (Exception ex) when (ex.HResult == unchecked((int)0x8007052B)) // ERROR_WRONG_PASSWORD, from the Windows PDF reader
        {
            content = Message(L.Get("Preview_Protected"), "\uE72E", Tone.Warning);
        }
        catch (NotSupportedException) when (Path.GetExtension(item.Name).ToLowerInvariant() is ".heic" or ".heif" or ".webp" or ".avif")
        {
            content = Message(L.Get("Preview_NeedsCodec"), "\uE7BA", Tone.Warning); // Windows decodes these only with a free Microsoft Store extension
        }
        catch (Exception)
        {
            // Decoder messages ("No imaging component suitable…", "File contains corrupted data") mean nothing to users.
            content = Message(L.Format("Preview_Damaged", Path.GetExtension(item.Name).TrimStart('.').ToUpperInvariant()), "\uE783", Tone.Error);
        }

        if (version == _version)
        {
            ContentHost.Content = content;
            if (content is WebView2 web)
                _web = web;
        }
        else if (content is FrameworkElement { Tag: MediaElement stale })
            stale.Close();
        else if (content is WebView2 staleWeb)
            staleWeb.Dispose();
    }

    private UIElement OnlineOnly(FileItem item, int version)
    {
        var panel = (Panel)Message(L.Get("Preview_OnlineOnly"), "\uE753");
        var load = new Button { Content = L.Get("Action_LoadPreview"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        load.Click += async (_, _) =>
        {
            if (version == _version)
                await LoadContentAsync(item, version);
        };
        panel.Children.Add(load);
        return panel;
    }

    /// <summary>Stops media playback and drops the preview so no file handle stays open.</summary>
    public void Release()
    {
        _timer?.Stop();
        _timer = null;
        if (_media is not null)
        {
            _media.Stop();
            _media.Close();
            _media.Source = null;
            _media = null;
        }
        _web?.Dispose(); // ends its browser processes
        _web = null;
        ContentHost.Content = null;
    }

    private async Task<UIElement> BuildAsync(FileItem item)
    {
        var path = item.FullPath;
        var ext = Path.GetExtension(path).ToLowerInvariant();

        if (item.Size > MaxPreviewBytes && !AudioExt.Contains(ext) && !VideoExt.Contains(ext)) // media is streamed, not read into memory
            return Message(L.Get("Preview_TooLarge"), "\uED1A");
        if (TextExt.Contains(ext))
            return TextView(await Task.Run(() => ReadText(path)));
        if (ImageExt.Contains(ext))
            return ImageView(await Task.Run(() => LoadImage(File.ReadAllBytes(path), 1600)));
        if (AudioExt.Contains(ext) || VideoExt.Contains(ext))
            return MediaView(path, VideoExt.Contains(ext));

        if (ext is ".pdf" or ".docx" or ".xlsx" or ".xlsm" or ".pptx" or ".ppsx")
        {
            var bytes = await File.ReadAllBytesAsync(path);
            return ext switch
            {
                ".pdf" => await PdfView(bytes),
                ".docx" => DocumentView(await Task.Run(() => OfficeReader.ReadWord(bytes))),
                ".pptx" or ".ppsx" => DocumentView(await Task.Run(() => OfficeReader.ReadPowerPoint(bytes))),
                _ => SpreadsheetView(await Task.Run(() => OfficeReader.ReadExcel(bytes))),
            };
        }

        if (ext is ".odt" or ".ods" or ".odp")
        {
            var bytes = await File.ReadAllBytesAsync(path);
            return ext switch
            {
                ".odt" => DocumentView(await Task.Run(() => OfficeReader.ReadOdfText(bytes))),
                ".odp" => DocumentView(await Task.Run(() => OfficeReader.ReadOdfPresentation(bytes))),
                _ => SpreadsheetView(await Task.Run(() => OfficeReader.ReadOdfSpreadsheet(bytes))),
            };
        }
        if (FilterExt.Contains(ext))
        {
            // The reader comes from Windows or another program and could hang on a strange file: stop waiting after a while.
            var read = Task.Run(() => FilterReader.ReadText(path, MaxTextChars));
            if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(15))) != read)
                return Message(L.Get("Preview_NotAvailable"), "\uED1A");
            return await read switch
            {
                null => Message(L.Get("Preview_NeedsReader"), "\uED1A"),
                { } text when text.Trim().Length == 0 => Message(L.Get("Preview_Empty_Document"), "\uED1A"),
                { } text => DocumentView([.. text.Split('\n').Where(line => line.Trim().Length > 0)
                    .Select(line => new OfficeReader.Block(false, [new OfficeReader.TextRun(line, false, false)]))]),
            };
        }
        if (ext == ".svg")
        {
            if (item.Size > MaxSvgBytes)
                return Message(L.Get("Preview_TooLarge"), "\uED1A");
            var svg = await File.ReadAllBytesAsync(path);
            // not an SVG at all: say so, instead of the browser's broken-picture icon
            if (TextDecoder.Decode(svg[..Math.Min(svg.Length, 4096)]).IndexOf("<svg", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidDataException("not an SVG");
            return SvgView(svg, _version);
        }

        return Message(L.Get("Preview_NotAvailable"), "\uED1A");
    }

    // An SVG can carry scripts and links to the internet: shown as a picture (<img>, where browsers run no script and load nothing
    // else), in a page that may load nothing, with scripts switched off and every navigation refused.
    private UIElement SvgView(byte[] svg, int version)
    {
        var web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Transparent };
        var html = "<!doctype html><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\">"
            + "<style>html,body{margin:0;height:100%;display:flex;align-items:center;justify-content:center;background:transparent}"
            + "img{max-width:100%;max-height:100%}</style>"
            + $"<img alt=\"\" src=\"data:image/svg+xml;base64,{Convert.ToBase64String(svg)}\">";
        web.Loaded += async (_, _) =>
        {
            try
            {
                await web.EnsureCoreWebView2Async(await WebViewEnvironmentAsync());
                var settings = web.CoreWebView2.Settings;
                settings.IsScriptEnabled = false;
                settings.IsWebMessageEnabled = false;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.AreBrowserAcceleratorKeysEnabled = false;
                web.CoreWebView2.NavigationStarting += (_, e) =>
                    e.Cancel = !(e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || e.Uri == "about:blank");
                web.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
                web.NavigateToString(html);
            }
            catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                App.Log(ex); // the reason, for support: missing runtime, blocked by policy…
                if (version == _version)
                    ContentHost.Content = Message(L.Get("Preview_NeedsWebView"), "\uE7BA", Tone.Warning);
            }
        };
        return web;
    }

    private static async Task<CoreWebView2Environment> WebViewEnvironmentAsync()
    {
        try
        {
            return await CoreWebView2Environment.CreateAsync(null, AppPaths.WebView);
        }
        catch (WebView2RuntimeNotFoundException) when (InstalledWebViewRuntime() is { } folder)
        {
            // The runtime is on disk but Windows' record of it is broken (seen in Windows Sandbox): use its folder directly.
            return await CoreWebView2Environment.CreateAsync(folder, AppPaths.WebView);
        }
    }

    private static string? InstalledWebViewRuntime()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\EdgeWebView\Application");
        return Directory.Exists(root)
            ? Directory.GetDirectories(root).Where(d => File.Exists(Path.Combine(d, "msedgewebview2.exe")))
                .MaxBy(d => Version.TryParse(Path.GetFileName(d), out var v) ? v : new Version())
            : null;
    }

    private static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[Math.Min(stream.Length, MaxTextChars)];
        stream.ReadExactly(bytes);
        var text = TextDecoder.Decode(bytes);
        return stream.Length > MaxTextChars ? text + "\n\n" + L.Get("Preview_Truncated") : text;
    }

    internal static BitmapSource LoadImage(byte[] bytes, int maxWidth)
    {
        int width;
        ushort orientation;
        using (var probe = new MemoryStream(bytes))
        {
            var frame = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            width = frame.PixelWidth;
            orientation = ReadOrientation(frame);
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bytes);
        if (width > maxWidth)
            image.DecodePixelWidth = maxWidth; // keeps memory low for big photos
        image.EndInit();
        image.Freeze();
        if (OrientationTransform(orientation) is not { } turn)
            return image;
        var upright = new TransformedBitmap(image, turn);
        upright.Freeze();
        return upright;
    }

    // Phones store photos as the sensor saw them plus an EXIF "turn it this way" tag, which WPF does not apply by itself.
    private static ushort ReadOrientation(BitmapFrame frame)
    {
        try
        {
            return frame.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o ? o : (ushort)1;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return 1; // formats without metadata support
        }
    }

    // EXIF orientation 1-8: 2/4 mirrored, 3 upside down, 6/8 turned a quarter, 5/7 turned and mirrored.
    private static Transform? OrientationTransform(ushort orientation) => orientation switch
    {
        2 => new ScaleTransform(-1, 1),
        3 => new RotateTransform(180),
        4 => new ScaleTransform(1, -1),
        5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
        6 => new RotateTransform(90),
        7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
        8 => new RotateTransform(270),
        _ => null,
    };

    private static UIElement TextView(string text)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        box.SetResourceReference(BackgroundProperty, "Ordexa.CardSurface");
        return box;
    }

    // Rounded, outlined frame that hugs the picture.
    private static UIElement ImageView(ImageSource source)
    {
        var frame = new Border
        {
            Child = new Image { Source = source, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly },
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };
        frame.SetResourceReference(Border.BorderBrushProperty, "Ordexa.Border");
        frame.SizeChanged += (_, e) => frame.Clip = new RectangleGeometry(new Rect(e.NewSize), 8, 8);
        return frame;
    }

    private UIElement MediaView(string path, bool video)
    {
        var media = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            ScrubbingEnabled = true,
            Stretch = Stretch.Uniform,
            Source = new Uri(path),
        };
        _media = media;

        var play = new Button { Content = Glyph(""), Width = 40, Margin = new Thickness(0, 0, 8, 0) };
        var slider = new Slider { VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        var time = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), MinWidth = 90 };
        var playing = false;

        play.Click += (_, _) =>
        {
            if (playing) media.Pause(); else media.Play();
            playing = !playing;
            play.Content = Glyph(playing ? "" : "");
        };
        media.MediaOpened += (_, _) =>
        {
            if (media.NaturalDuration.HasTimeSpan)
                slider.Maximum = media.NaturalDuration.TimeSpan.TotalSeconds;
        };
        media.MediaEnded += (_, _) =>
        {
            media.Stop();
            playing = false;
            play.Content = Glyph("");
        };
        media.MediaFailed += (_, e) =>
        {
            if (_media != media)
                return; // the user already moved on to another file
            // shortcut: WPF only reports a missing Windows Media Player through the message text; the product name stays in
            // English in its translations too (checked in pt-BR), a language that translates it would show "damaged" instead.
            ContentHost.Content = e.ErrorException.Message.Contains("Windows Media Player")
                ? Message(L.Get("Preview_NeedsMediaPlayer"), "", Tone.Warning)
                : Message(L.Format("Preview_Damaged", Path.GetExtension(path).TrimStart('.').ToUpperInvariant()), "", Tone.Error);
        };
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => media.Position = TimeSpan.FromSeconds(slider.Value)));
        slider.PreviewMouseLeftButtonUp += (_, _) => media.Position = TimeSpan.FromSeconds(slider.Value);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            if (!slider.IsMouseCaptureWithin)
                slider.Value = media.Position.TotalSeconds;
            time.Text = $"{media.Position:mm\\:ss} / {TimeSpan.FromSeconds(slider.Maximum):mm\\:ss}";
        };
        _timer.Start();
        media.Pause(); // opens the file and shows the first video frame without playing

        var controls = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(play, Dock.Left);
        DockPanel.SetDock(time, Dock.Right);
        controls.Children.Add(play);
        controls.Children.Add(time);
        controls.Children.Add(slider);

        var root = new DockPanel { Tag = media, LastChildFill = true };
        DockPanel.SetDock(controls, Dock.Bottom);
        root.Children.Add(controls);
        root.Children.Add(video ? media : new Grid
        {
            Children = { media, new TextBlock { Text = "", FontFamily = IconFont, FontSize = 72, Opacity = 0.4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
        });
        return root;
    }

    private static async Task<UIElement> PdfView(byte[] bytes)
    {
        var document = await PdfDocument.LoadFromStreamAsync(new MemoryStream(bytes).AsRandomAccessStream());
        var image = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top };
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        var previous = new Button { Content = Glyph("") };
        var next = new Button { Content = Glyph("") };
        uint current = 0;

        async Task Render()
        {
            using var page = document.GetPage(current);
            using var output = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output, new PdfPageRenderOptions { DestinationWidth = 1200 });
            using var stream = output.AsStreamForRead();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            image.Source = LoadImage(buffer.ToArray(), 1200);
            label.Text = L.Format("Preview_Page", current + 1, document.PageCount);
            previous.IsEnabled = current > 0;
            next.IsEnabled = current + 1 < document.PageCount;
        }

        previous.Click += async (_, _) => { current--; await Render(); };
        next.Click += async (_, _) => { current++; await Render(); };
        await Render();

        var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        nav.Children.Add(previous);
        nav.Children.Add(label);
        nav.Children.Add(next);
        var root = new DockPanel();
        DockPanel.SetDock(nav, Dock.Bottom);
        root.Children.Add(nav);
        var pages = new ScrollViewer { Content = image, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        pages.SetResourceReference(BackgroundProperty, "Ordexa.SidebarBackground");
        root.Children.Add(pages);
        return root;
    }

    private static UIElement DocumentView(IReadOnlyList<OfficeReader.Block> blocks)
    {
        if (blocks.Count == 0)
            return Message(L.Get("Preview_Empty_Document"), "\uED1A");

        var document = new System.Windows.Documents.FlowDocument { PagePadding = new Thickness(4), FontSize = 13 };
        document.SetResourceReference(System.Windows.Documents.FlowDocument.ForegroundProperty, "TextFillColorPrimaryBrush");
        document.FontFamily = new FontFamily("Segoe UI");
        foreach (var block in blocks)
        {
            var paragraph = new System.Windows.Documents.Paragraph { Margin = new Thickness(0, block.Heading ? 12 : 0, 0, 6) };
            if (block.Heading)
            {
                paragraph.FontSize = 17;
                paragraph.FontWeight = FontWeights.SemiBold;
            }
            foreach (var run in block.Runs)
            {
                paragraph.Inlines.Add(new System.Windows.Documents.Run(run.Text)
                {
                    FontWeight = run.Bold ? FontWeights.Bold : paragraph.FontWeight,
                    FontStyle = run.Italic ? FontStyles.Italic : FontStyles.Normal,
                });
            }
            document.Blocks.Add(paragraph);
        }
        return new FlowDocumentScrollViewer { Document = document, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static UIElement SpreadsheetView(IReadOnlyList<(string Name, System.Data.DataTable Table)> sheets)
    {
        if (sheets.Count == 0)
            return Message(L.Get("Preview_Empty_Document"), "\uED1A");

        var grid = new DataGrid { IsReadOnly = true, AutoGenerateColumns = true, HeadersVisibility = DataGridHeadersVisibility.All, CanUserAddRows = false };
        var picker = new ComboBox { ItemsSource = sheets.Select(s => s.Name).ToList(), SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 8) };
        picker.SelectionChanged += (_, _) => grid.ItemsSource = sheets[Math.Max(0, picker.SelectedIndex)].Table.DefaultView;
        grid.ItemsSource = sheets[0].Table.DefaultView;

        var root = new DockPanel();
        DockPanel.SetDock(picker, Dock.Top);
        if (sheets.Count > 1)
            root.Children.Add(picker);
        root.Children.Add(grid);
        return root;
    }

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static TextBlock Glyph(string glyph) => new() { Text = glyph, FontFamily = IconFont };

    private enum Tone { Neutral, Warning, Error }

    // A centered state message: optional glyph (errors sit in a tinted circle) above the text.
    private static UIElement Message(string text, string? glyph = null, Tone tone = Tone.Neutral)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 300 };
        if (glyph is not null)
        {
            var icon = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = tone == Tone.Error ? 40 : 48, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.ForegroundProperty, tone switch { Tone.Error => "Ordexa.Danger", Tone.Warning => "Ordexa.Warning", _ => "Ordexa.TextSecondary" });
            if (tone == Tone.Error)
            {
                var circle = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(36), HorizontalAlignment = HorizontalAlignment.Center, Child = icon };
                circle.SetResourceReference(Border.BackgroundProperty, "Ordexa.DangerBackground");
                panel.Children.Add(circle);
            }
            else
                panel.Children.Add(icon);
        }
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        if (glyph is null)
            label.SetResourceReference(TextBlock.ForegroundProperty, "Ordexa.TextSecondary");
        else
        {
            label.FontWeight = FontWeights.SemiBold;
            label.Margin = new Thickness(0, 16, 0, 0);
        }
        panel.Children.Add(label);
        return panel;
    }

    private static HashSet<string> Set(params string[] items) => new(items, StringComparer.OrdinalIgnoreCase);
}
