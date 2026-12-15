global using System.Windows;
global using System.Windows.Input;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Controls.Primitives;
global using static EP1Kit.Ui;
using ShapePath = System.Windows.Shapes.Path;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
namespace EP1Kit;

public static class Ui
{
    public const string Ink = "#1C2835", BodyInk = "#354554", Hint = "#5E7081", Muted = "#8191A1", Line = "#DCE2E8",
        Green = "#00796B", Accent = "#007F71", Light = "#E2F3EF", Danger = "#BB393D", Pale = "#F4F6F8", White = "#FFFFFF";
    private static readonly Dictionary<string, Brush> brushes = new();
    public static Brush B(string value)
    {
        if (brushes.TryGetValue(value, out var cached)) return cached;
        var b = (Brush)new BrushConverter().ConvertFromString(value)!; b.Freeze(); brushes[value] = b; return b;
    }
    public static T MarginOf<T>(this T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
    public static T Left<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Left; return e; }
    public static T Right<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Right; return e; }
    public static T Centered<T>(this T e) where T : FrameworkElement { e.VerticalAlignment = VerticalAlignment.Center; return e; }
    public static T Tip<T>(this T e, string message) where T : FrameworkElement { e.ToolTip = message; ToolTipService.SetInitialShowDelay(e, 350); AutomationProperties.SetName(e, message); return e; }
    public static T Put<T>(this T panel, params UIElement[] items) where T : Panel { foreach (var item in items) panel.Children.Add(item); return panel; }
    public static TextBlock Txt(string text, double size = 13, string color = BodyInk, bool bold = false, bool wrap = false)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = B(color),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
        };
    }
    public static TextBlock Mono(string text, double size = 14, string color = BodyInk, bool bold = false) => new()
    { Text = text, FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = size, Foreground = B(color), FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    public static TextBlock Number(string text, double size = 28, string color = Ink) => new()
    { Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = B(color), VerticalAlignment = VerticalAlignment.Center };
    public static StackPanel H(params UIElement[] items) => new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }.Put(items);
    public static StackPanel V(params UIElement[] items) => new StackPanel().Put(items);
    public static Border Box(UIElement child, string bg = White, double radius = 5, string line = Line, double pad = 0) => new()
    { Background = B(bg), CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(line == "" ? 0 : 1), BorderBrush = line == "" ? null : B(line), Padding = new Thickness(pad), Child = child };
    public static Border Rule() => new() { Height = 1, Background = B("#EBEFF4") };
    public static Border Dot(string color, double size = 7) => new() { Height = size, Width = size, CornerRadius = new CornerRadius(size), Background = B(color), VerticalAlignment = VerticalAlignment.Center };
    public static Grid Pair(UIElement left, UIElement right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(right, 1); grid.Put(left, right); return grid;
    }
    public static Grid Cols(string layout, params UIElement[] cells)
    {
        var grid = new Grid();
        foreach (string t in layout.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            grid.ColumnDefinitions.Add(new() { Width = Len(t) });
        for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); grid.Children.Add(cells[i]); }
        return grid;
    }
    public static Grid Rows(string layout, params UIElement[] cells)
    {
        var grid = new Grid();
        foreach (string t in layout.Split(' ', StringSplitOptions.RemoveEmptyEntries)) grid.RowDefinitions.Add(new() { Height = Len(t) });
        for (int i = 0; i < cells.Length; i++) { Grid.SetRow(cells[i], i); grid.Children.Add(cells[i]); }
        return grid;
    }
    private static GridLength Len(string text) => text switch
    {
        "a" => GridLength.Auto,
        "*" => new GridLength(1, GridUnitType.Star),
        _ when text.EndsWith('*') => new GridLength(double.Parse(text.TrimEnd('*'), CultureInfo.InvariantCulture), GridUnitType.Star),
        _ => new GridLength(double.Parse(text, CultureInfo.InvariantCulture))
    };
    public static ScrollViewer Scroll(UIElement child) => new() { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    public static Border Pad(UIElement child, double x, double y) => new() { Padding = new Thickness(x, y, x, y), Child = child };
    public static TextBox Input(string value = "", int max = 150) => new() { Text = value, Height = 37, MaxLength = max };
    public static CheckBox Check(string caption, bool value) => new() { Content = caption, IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
    public static FrameworkElement Field(string name, FrameworkElement input) => V(Txt(name, 12, BodyInk, true).MarginOf(0, 0, 0, 7), input);
    public static FrameworkElement Search(string prompt, Action<string> changed, string initial = "", double width = 205, Action<TextBox>? capture = null)
    {
        var input = Input(initial); input.Height = 25; input.FontSize=12; input.BorderThickness = new Thickness(0); input.Padding = new Thickness(0, 2, 2, 2); input.Background = Brushes.Transparent;
        AutomationProperties.SetName(input, prompt); capture?.Invoke(input);
        var placeholder = Txt(prompt, 12, Muted); placeholder.IsHitTestVisible = false; placeholder.Visibility = initial == "" ? Visibility.Visible : Visibility.Collapsed;
        input.TextChanged += (_, _) => { placeholder.Visibility = input.Text == "" ? Visibility.Visible : Visibility.Collapsed; changed(input.Text); };
        var wrap = Box(Cols("21 *", Glyph("search", 14, Hint).Left(), new Grid().Put(placeholder, input)), White, 4, Line);
        wrap.Padding = new Thickness(8, 0, 4, 0); wrap.Width = width; wrap.Height = 28; wrap.VerticalAlignment = VerticalAlignment.Center;
        wrap.MouseLeftButtonDown += (_, _) => input.Focus();
        input.GotFocus += (_, _) => wrap.BorderBrush = B(Accent);
        input.LostFocus += (_, _) => wrap.BorderBrush = B(Line);
        return wrap;
    }
    public static Button StripTab(string text,Action action,bool selected,string icon="")
    {
        string color=selected?Green:BodyInk;
        var button=Btn("",action,"","flat",36);
        button.Width=double.NaN;
        button.Padding=new Thickness(10,2,10,0);
        button.BorderThickness=new Thickness(0,0,0,selected?2:0);
        button.BorderBrush=selected?B(Accent):Brushes.Transparent;
        var content=H();
        if(icon.Length>0)content.Put(Glyph(icon,15,color).MarginOf(0,0,6));
        button.Content=content.Put(Txt(text,12.5,color,selected));
        AutomationProperties.SetName(button,text);
        return button;
    }
    public static Button Btn(string text, Action action, string icon = "", string kind = "normal", double height = 30)
    {
        (string bg, string fg, string stroke) = kind switch
        {
            "primary" => (Accent, White, Accent),
            "soft" => (Light, Green, Light),
            "danger" => ("#C84040", White, "#C84040"),
            "stop" => (White, BodyInk, "#D9E1E9"),
            "start" => ("Transparent", Green, "Transparent"),
            "link" => ("Transparent", Green, "Transparent"),
            "flat" => ("Transparent", Hint, "Transparent"),
            "warn" => ("#FFF2F1", Danger, "#F7DEDB"),
            _ => (White, BodyInk, "#D9E1E9")
        };
        var content = H();
        if (icon != "") content.Children.Add(Glyph(icon, height < 34 ? 14 : 16, fg).MarginOf(0, 0, text == "" ? 0 : 7));
        if (text != "") content.Children.Add(Txt(text, height < 34 ? 12 : 13, fg, kind == "primary"));
        var button = new Button
        {
            Content = content,
            Height = height,
            Background = B(bg),
            BorderBrush = B(stroke),
            Foreground = B(fg),
            Padding = new Thickness(text == "" ? 0 : kind is "link" or "flat" ? 6 : height < 34 ? 9 : 12, 0, text == "" ? 0 : kind is "link" or "flat" ? 6 : height < 34 ? 9 : 12, 0)
        };
        if (text == "") button.Width = height;
        AutomationProperties.SetName(button, text == "" ? icon : text);
        button.Click += (_, _) => action();
        return button;
    }
    public static Button Symbol(string icon, string tip, Action click, double size = 32) => Btn("", click, icon, "flat", size).Tip(tip);
    public static Border Badge(string label, bool ok = false, bool warn = false)
    {
        string fg = warn ? "#A66015" : ok ? Green : Hint;
        return Box(H(Dot(warn?"#D9922F":ok?"#10A576":"#A2AEBA",7).MarginOf(0,0,6),Txt(label,12,fg)),"Transparent",0,"").Centered().Left();
    }
    public static Border HintBar(string text, bool alert = false)
    {
        return Box(Cols("24 *", Glyph("info", 16, alert ? "#B47528" : Green).Left(), Txt(text, 12, alert ? "#916326" : "#426B65", false, true)),
            alert ? "#FFF6E9" : "#EFF8F5", 4, "", 9);
    }
    private static readonly Dictionary<string, string> icons = new()
    {
        ["sidebar"] = "M4 4 H20 Q22 4 22 6 V18 Q22 20 20 20 H4 Q2 20 2 18 V6 Q2 4 4 4 M9 4 V20",
        ["up"] = "M5 15 L12 8 19 15",
        ["services"] = "M3 4 H21 V10 H3 Z M3 14 H21 V20 H3 Z M6 7 H8 M6 17 H8",
        ["database"] = "M3 6 A9 3.5 0 1 1 21 6 A9 3.5 0 1 1 3 6 M3 6 V18 C3 22.5 21 22.5 21 18 V6 M3 12 C3 16.5 21 16.5 21 12",
        ["web"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M2 12 H22 M12 2 C5 8 5 16 12 22 C19 16 19 8 12 2",
        ["queue"] = "M3 4 H21 V17 H13 L7 21 V17 H3 Z M7 9 H17 M7 13 H13",
        ["grid"] = "M3 4 Q3 3 4 3 H9 Q10 3 10 4 V9 Q10 10 9 10 H4 Q3 10 3 9Z M14 4 Q14 3 15 3 H20 Q21 3 21 4 V9 Q21 10 20 10 H15 Q14 10 14 9Z M3 15 Q3 14 4 14 H9 Q10 14 10 15 V20 Q10 21 9 21 H4 Q3 21 3 20Z M14 15 Q14 14 15 14 H20 Q21 14 21 15 V20 Q21 21 20 21 H15 Q14 21 14 20Z",
        ["shop"] = "M3 7 L5 3 H19 L21 7 V9 C21 12 16.5 12 16.5 9 C16.5 12 12 12 12 9 C12 12 7.5 12 7.5 9 C7.5 12 3 12 3 9Z M5 12 V21 H19 V12 M10 21 V15 H14 V21 M3 7 H21",
        ["log"] = "M6 2 H15 L20 7 V20 Q20 22 18 22 H6 Q4 22 4 20 V4 Q4 2 6 2 M14 2 V8 H20 M8 12 H16 M8 16 H14",
        ["engine"] = "M5 5 H19 Q21 5 21 7 V10 Q21 12 19 12 H5 Q3 12 3 10 V7 Q3 5 5 5 M5 12 H19 Q21 12 21 14 V17 Q21 19 19 19 H5 Q3 19 3 17 V14 Q3 12 5 12 M7 8.5 H8 M7 15.5 H8 M12 8.5 H17 M12 15.5 H17",
        ["settings"] = "M4 6 H9 M14 6 H20 M4 12 H13 M18 12 H20 M4 18 H6 M11 18 H20 M13.5 6 A2.3 2.3 0 1 1 8.9 6 A2.3 2.3 0 1 1 13.5 6 M17.5 12 A2.3 2.3 0 1 1 12.9 12 A2.3 2.3 0 1 1 17.5 12 M10.5 18 A2.3 2.3 0 1 1 5.9 18 A2.3 2.3 0 1 1 10.5 18",
        ["terminal"] = "M4 4 H20 Q22 4 22 6 V18 Q22 20 20 20 H4 Q2 20 2 18 V6 Q2 4 4 4 M6 9 L9 12 6 15 M12 15 H17",
        ["box"] = "M12 2 L22 7.5 V16.5 L12 22 2 16.5 V7.5Z M2 7.5 L12 13 22 7.5 M12 13 V22 M7 5 L17 10.2",
        ["layers"] = "M2 7 L12 2 22 7 12 12 Z M2 12 L12 17 22 12 M2 17 L12 22 22 17",
        ["desktop"] = "M4 4 H20 Q22 4 22 6 V15 Q22 17 20 17 H4 Q2 17 2 15 V6 Q2 4 4 4 M12 17 V21 M7 21 H17",
        ["pulse"] = "M2 12 H7 L10 4 14 20 17 12 H22",
        ["start"] = "M6 4.5 Q6 3 7.6 4 L20 11 Q21.5 12 20 13 L7.6 20 Q6 21 6 19Z",
        ["stop"] = "M6 5 H18 Q19 5 19 6 V18 Q19 19 18 19 H6 Q5 19 5 18 V6 Q5 5 6 5",
        ["run"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M10 8 L16 12 10 16 Z",
        ["pause"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M9.3 9 V15 M14.7 9 V15",
        ["refresh"] = "M20 10 A8.2 8.2 0 0 0 6 6 L3.5 9 M3.5 4 V9 H8.5 M4 14 A8.2 8.2 0 0 0 18 18 L20.5 15 M20.5 20 V15 H15.5",
        ["restart"] = "M4 10 A8.5 8.5 0 1 1 5.8 17 M4 4 V10 H10",
        ["plus"] = "M12 4 V20 M4 12 H20",
        ["paste"] = "M8 5 H5 Q4 5 4 7 V20 Q4 21 6 21 H18 Q20 21 20 19 V7 Q20 5 18 5 H16 M8 3 H16 V8 H8 Z M9 12 H15 M9 16 H13",
        ["clear"] = "M4 16 L14 4 Q15 3 16 4 L21 8 Q22 9 21 10 L12 20 H7 Z M9 11 L16 16 M11 20 H21",
        ["tray"] = "M12 3 V13 M8 9 L12 13 16 9 M6 8 H5 L2 16 V20 H22 V16 L19 8 H18 M2 16 H8 L10 18 H14 L16 16 H22",
        ["minus"] = "M5 12 H19",
        ["max"] = "M5 5 H19 V19 H5 Z",
        ["close"] = "M5 5 L19 19 M19 5 L5 19",
        ["restore"] = "M8 7 V4 H20 V16 H17 M4 8 H16 V20 H4Z",
        ["right"] = "M9 5 L16 12 9 19",
        ["swap"] = "M3 7 H20 M15 2 L20 7 15 12 M21 17 H4 M9 12 L4 17 9 22",
        ["down"] = "M5 9 L12 16 19 9",
        ["search"] = "M17 10.5 A6.8 6.8 0 1 1 3.4 10.5 A6.8 6.8 0 1 1 17 10.5 M15.4 15.4 L21 21",
        ["info"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M12 11 V16 M12 7.5 V7.7",
        ["check"] = "M4 12 L10 18 20 6",
        ["ok"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M7 12 L10.5 15.5 17 8.5",
        ["copy"] = "M9 8 H19 Q21 8 21 10 V19 Q21 21 19 21 H10 Q8 21 8 19 V10 Q8 8 9 8 M15 5 V4 Q15 3 14 3 H5 Q3 3 3 5 V14 Q3 16 5 16",
        ["open"] = "M13 4 H20 V11 M20 4 L10 14 M9 5 H5 Q3 5 3 7 V19 Q3 21 5 21 H17 Q19 21 19 19 V15",
        ["folder"] = "M2 6 Q2 4 4 4 H9 L12 7 H20 Q22 7 22 9 V18 Q22 20 20 20 H4 Q2 20 2 18 Z M2 10 H22",
        ["install"] = "M12 3 V15 M6.5 10 L12 15.5 17.5 10 M4 15 V20 H20 V15",
        ["archive"] = "M3 4 H21 V9 H3 Z M5 9 V20 H19 V9 M10 13 H14",
        ["clock"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M12 6 V12 L16 14",
        ["bolt"] = "M14 2 L4 14 H11 L10 22 20 10 H13 Z"
    };
    public static Viewbox Glyph(string key, double size = 18, string color = Hint)
    {
        var shape = new ShapePath
        {
            Data = Geometry.Parse(icons.GetValueOrDefault(key, icons["box"])),
            Stroke = B(color),
            StrokeThickness = key is "close" or "max" or "minus" ? 1.5 : 1.85,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        return new Viewbox { Height = size, Width = size, Child = new Canvas { Height = 24, Width = 24 }.Put(shape), VerticalAlignment = VerticalAlignment.Center };
    }
    private static readonly Dictionary<string, BitmapImage> productIcons = new();
    public static Image ProductIcon(string key, double size)
    {
        if (!productIcons.TryGetValue(key, out var image))
        {
            image = new BitmapImage(new Uri($"pack://application:,,,/EP1Kit;component/ToolIcons/{key}.png"));
            image.Freeze();
            productIcons[key] = image;
        }
        var icon = new Image { Source=image, Width=size, Height=size, Stretch=Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        return icon.Centered();
    }
    public static FrameworkElement Logo(Package p, double size = 40) =>
        p.Key == "service" ? Glyph("services", size, p.Color) : ProductIcon(p.Key, size);
}

