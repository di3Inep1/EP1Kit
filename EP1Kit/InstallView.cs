namespace EP1Kit;

// One persistent row per selection, even when services become ready out of order.
internal sealed class InstallView
{
    internal StackPanel Body { get; }
    private readonly TextBlock summary = Txt("", 13, BodyInk);
    private readonly TextBlock count = Txt("", 13, Green, true);
    private readonly ProgressBar bar = new()
    {
        Height = 5, Background = B("#E7F3EF"), Foreground = B(Accent),
        BorderThickness = new Thickness(0), IsIndeterminate = true
    };
    private readonly List<(TextBlock Detail, ContentControl Status, Button Cancel)> rows = [];
    private readonly InstallStage[] stages;

    public InstallView(InstallRecord[] specs, Action<int>? cancel)
    {
        stages = new InstallStage[specs.Length];
        bar.Maximum = specs.Length;
        Body = V(Pair(summary, count), bar.MarginOf(0, 11, 0, 8));
        for (int i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            var pkg = Catalog.ByKey(spec.Product);
            var ports = spec.ConsolePort > 0 ? $"{spec.Port} / {spec.ConsolePort}" : spec.Port.ToString();
            var title = Txt(pkg.Name, 14, Ink, true);
            var detail = Txt("等待安装…", 12, Hint);
            var status = new ContentControl { Content = Badge("等待中"), VerticalAlignment = VerticalAlignment.Center };
            int index = i;
            var stop = Btn("取消下载", () =>
            {
                if (stages[index] != InstallStage.Downloading) return;
                rows[index].Cancel.IsEnabled = false;
                cancel?.Invoke(index);
            }, "", "link", 28).Tip("仅取消 " + pkg.Name + " 的下载");
            stop.Visibility = Visibility.Collapsed;
            rows.Add((detail, status, stop));
            if (i > 0) Body.Put(Rule());
            var labels = V(H(title, Mono(ports, 12, Hint).MarginOf(12)).Tip(spec.Name), detail.MarginOf(0, 4, 5));
            Body.Put(Cols("49 * a", Logo(pkg, 37).Left().Centered(), labels, H(stop, status)).MarginOf(1, 13, 1, 13));
        }
        Refresh();
    }
    internal void Update(int index, InstallProgress progress)
    {
        if (!Body.Dispatcher.CheckAccess())
        {
            Body.Dispatcher.InvokeAsync(() => Update(index, progress));
            return;
        }
        // Docker can still flush a download line after cancellation or the next stage.
        if (stages[index] >= InstallStage.Ready || progress.Stage < stages[index]) return;
        stages[index] = progress.Stage;
        var (detail, status, cancel) = rows[index];
        var label = progress.Stage switch
        {
            InstallStage.Checking => "检查中",
            InstallStage.Downloading => "下载中",
            InstallStage.Preparing => "准备中",
            InstallStage.Creating => "创建中",
            InstallStage.Starting => "启动中",
            InstallStage.Ready => "已就绪",
            InstallStage.Failed => "失败",
            InstallStage.Canceled => "已取消",
            _ => "等待中"
        };
        bool failed = progress.Stage == InstallStage.Failed;
        detail.Text = progress.Message.Split('\n')[0].Trim();
        detail.ToolTip = progress.Message;
        detail.Foreground = B(failed ? Danger : Hint);
        cancel.Visibility = progress.Stage == InstallStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
        if (progress.Finished && !failed) status.Content = Badge(label, progress.Stage == InstallStage.Ready);
        else
        {
            var badge = Box(H(Dot(failed ? Danger : "#4E8DD8", 6).MarginOf(0, 0, 6),
                Txt(label, 12, failed ? Danger : "#316FB6")), failed ? "#FFF0EF" : "#ECF4FF", 14, "");
            badge.Padding = new Thickness(10, 4, 10, 4);
            status.Content = badge;
        }
        Refresh();
    }
    private void Refresh()
    {
        int ready = stages.Count(s => s == InstallStage.Ready);
        int failed = stages.Count(s => s == InstallStage.Failed);
        int canceled = stages.Count(s => s == InstallStage.Canceled);
        int done = ready + failed + canceled;
        var parts = new List<string>();
        if (ready > 0) parts.Add($"{ready} 项已就绪");
        if (failed > 0) parts.Add($"{failed} 项失败");
        if (canceled > 0) parts.Add($"{canceled} 项已取消");
        if (done < stages.Length) parts.Add($"{stages.Length - done} 项进行中");
        summary.Text = string.Join("  ·  ", parts);
        count.Text = $"已完成 {done} / {stages.Length}";
        bar.IsIndeterminate = done == 0;
        bar.Value = done;
        bar.Foreground = B(failed > 0 ? "#DA902E" : canceled > 0 ? Muted : Accent);
    }
}

