global using System.Windows;
global using System.Windows.Input;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Controls.Primitives;
global using static EP1Kit.Ui;
using ShapePath = System.Windows.Shapes.Path;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Automation;
namespace EP1Kit;

public static class Ui
{
    public const string Ink = "#182A3E", BodyInk = "#3D5064", Hint = "#73849A", Muted = "#8B9BAE", Line = "#E1E7EE",
        Green = "#008672", Accent = "#008D78", Light = "#E8F8F3", Danger = "#C34242", Pale = "#F6F8FB", White = "#FFFFFF";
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
    public static Border Box(UIElement child, string bg = White, double radius = 10, string line = Line, double pad = 0) => new()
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
        var input = Input(initial); input.Height = 31; input.BorderThickness = new Thickness(0); input.Padding = new Thickness(0, 5, 2, 4); input.Background = Brushes.Transparent;
        AutomationProperties.SetName(input, prompt); capture?.Invoke(input);
        var placeholder = Txt(prompt, 12, Muted); placeholder.IsHitTestVisible = false; placeholder.Visibility = initial == "" ? Visibility.Visible : Visibility.Collapsed;
        input.TextChanged += (_, _) => { placeholder.Visibility = input.Text == "" ? Visibility.Visible : Visibility.Collapsed; changed(input.Text); };
        var wrap = Box(Cols("26 *", Glyph("search", 15, Hint).Left(), new Grid().Put(placeholder, input)), White, 7, Line);
        wrap.Padding = new Thickness(11, 0, 4, 0); wrap.Width = width; wrap.Height = 34; wrap.VerticalAlignment = VerticalAlignment.Center;
        wrap.MouseLeftButtonDown += (_, _) => input.Focus();
        input.GotFocus += (_, _) => wrap.BorderBrush = B(Accent);
        input.LostFocus += (_, _) => wrap.BorderBrush = B(Line);
        return wrap;
    }
    public static Button Btn(string text, Action action, string icon = "", string kind = "normal", double height = 36)
    {
        (string bg, string fg, string stroke) = kind switch
        {
            "primary" => (Accent, White, Accent),
            "soft" => (Light, Green, Light),
            "danger" => ("#C84040", White, "#C84040"),
            "stop" => (White, BodyInk, "#D9E1E9"),
            "start" => (White, Green, "#ADDDCF"),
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
            Padding = new Thickness(text == "" ? 0 : kind is "link" or "flat" ? 7 : height < 34 ? 10 : 14, 0, text == "" ? 0 : kind is "link" or "flat" ? 7 : height < 34 ? 10 : 14, 0)
        };
        if (text == "") button.Width = height;
        AutomationProperties.SetName(button, text == "" ? icon : text);
        button.Click += (_, _) => action();
        return button;
    }
    public static Button Symbol(string icon, string tip, Action click, double size = 32) => Btn("", click, icon, "flat", size).Tip(tip);
    public static Border Badge(string label, bool ok = false, bool warn = false)
    {
        string fg = warn ? "#B77424" : ok ? "#09826A" : "#6F8195";
        var badge = Box(H(Dot(warn ? "#E7A143" : ok ? "#18B48C" : "#9AAABB", 6).MarginOf(0, 0, 6), Txt(label, 12, fg)), warn ? "#FFF6E7" : ok ? "#E6F8F1" : "#F0F3F7", 14, "");
        badge.Padding = new Thickness(10, 4, 10, 4); return badge.Centered().Left();
    }
    public static Border HintBar(string text, bool alert = false)
    {
        return Box(Cols("24 *", Glyph("info", 16, alert ? "#B47528" : Green).Left(), Txt(text, 12, alert ? "#916326" : "#426B65", false, true)),
            alert ? "#FFF6E9" : "#EFF8F5", 8, "", 12);
    }
    private static readonly Dictionary<string, string> icons = new()
    {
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
    public static FrameworkElement Logo(Package p, double size = 40)
    {
        var c = new Canvas { Width = 32, Height = 32 };
        void Paint(string data, string color, string stroke = "", double width = 1)
        {
            c.Children.Add(new ShapePath { Data = Geometry.Parse(data), Fill = color == "" ? null : B(color), Stroke = stroke == "" ? null : B(stroke), StrokeThickness = width, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
        switch (p.Key)
        {
            case "nginx":
                Paint("M16 1 L29 8.5 V23.5 L16 31 3 23.5 V8.5 Z", "#08994B");
                Paint("M10.5 22.5 V9.5 L21.5 22.5 V9.5", "", White, 3.1); break;
            case "rabbitmq":
                Paint("M4 3 Q4 2 5 2 H10 V11 H14 V2 H19.5 V11 H27 Q29 11 29 13 V27 Q29 29 27 29 H5 Q3 29 3 27 V3 Z", "#FB7410");
                Paint("M17 17 H22.5 V22.5 H17 Z", White); break;
            case "redis":
                for (int i = 2; i >= 0; i--)
                {
                    int y = 10 + i * 5;
                    Paint($"M1 {y} L16 {y + 5} 31 {y} V{y + 3} L16 {y + 9} 1 {y + 3} Z", "#AD211F");
                    Paint($"M1 {y} L16 {y - 6} 31 {y} 16 {y + 6} Z", "#EA4136");
                }
                Paint("M9 9 L12 8 11 6.3 14 7 16 6 16 8 19 8.7 16 9.5 15 11 13 9.5Z M18 11 L22 9.2 26 10.8 22 12.4Z M8.3 11 A2.4 1.2 0 1 0 13.1 11 A2.4 1.2 0 1 0 8.3 11", White); break;
            case "mysql":
                Paint("M29 26 Q25 21 21.5 18 C19 11 15 6 9 6 C6 3 1 3 2 6 Q2 7 6 10 Q7 13 10 16 L12 21 Q14 23 14 17 Q18 21 22 21 L25 25 L25 22 L30 25 M9 9 L9.5 9.3 M7 10 Q11 11 12 14", "", p.Color, 1.65);
                Paint("M21 19 Q27 19 30 24", "", p.Color, 1.4); break;
            case "mongo":
                Paint("M16 1 C12 8 1 18 16 29 C30 18 21 9 16 1Z", p.Color);
                Paint("M16 10 V31", "", "#88B381", 1.2); break;
            default:
                var text = Txt(p.Key == "postgres" ? "Pg" : p.Key == "mariadb" ? "M" : p.Key == "memcached" ? "Mᶜ" : "S", 18, p.Color, true);
                Canvas.SetTop(text, 3); Canvas.SetLeft(text, 4); c.Children.Add(text); break;
        }
        var view = new Viewbox { Height = size * .72, Width = size * .72, Child = c };
        var box = Box(view, p.Tint, 10, ""); box.Width = box.Height = size; return box.Centered();
    }
}

