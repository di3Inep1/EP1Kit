using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EP1Kit;
internal static class SettingsCheck
{
    private static IEnumerable<T> Find<T>(DependencyObject o) where T:DependencyObject
    {
        if (o is T t) yield return t;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            foreach (var item in Find<T>(VisualTreeHelper.GetChild(o,i))) yield return item;
    }
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    public static async Task Run(MainWindow w, Storage store, bool production, Func<string,Task> save)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Get(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(w);
        void Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(w, args);
        async Task Press(string text, DependencyObject? root = null)
        {
            var button = Find<Button>(root ?? w).FirstOrDefault(b => b.IsEnabled && b.IsVisible && Find<TextBlock>(b).Any(t => t.Text == text))
                ?? throw new Exception("No visible button " + text);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(130); w.UpdateLayout();
        }
        async Task Idle()
        {
            for (int i=0; i < 250 && ((bool)Get("scanning")! || (bool)Get("working")!); i++) await Task.Delay(80);
            await Task.Delay(100); w.UpdateLayout();
        }
        var dialog = (Border)Get("Dialog")!; var body = (ContentControl)Get("Body")!;
        await Press("偏好设置"); await save("prefs");
        await Press("关于 EP1Kit"); await save("about");
        Check(Find<TextBlock>(dialog).Any(t => t.Text == "die in ep1"), "author");
        await Press("第三方许可",dialog);
        Check(Find<TextBox>(dialog).Any(t => t.Text.Length > 500), "license resource");
        Call("Dismiss");
        await Press("服务与容器",body); await save("prefs-services");
        await Press("添加服务",body); await save("prefs-add"); Call("Dismiss");
        await Press("开发与终端",body); await save("prefs-terminal");
        await Press("备份与恢复",body); await save("prefs-backup");
        await Press("恢复默认",body); await save("prefs-reset"); await Press("取消",dialog);
        await Press("常规",body); w.Width=960; w.Height=650; await save("prefs-small");
        w.Width=1160; w.Height=770; await Task.Delay(120);
        if (production) { Console.WriteLine("PASS READ ONLY PREFERENCES"); return; }
        var id = store.Settings.WorkspaceId;
        var instance = new InstallRecord { Product = "mysql", Name = "sp-fixture", Token = Guid.NewGuid().ToString("N"), Archived = true, Secret = "not-a-real-password" };
        store.Settings.Installs.Add(instance);
        var combos = Find<ComboBox>(body).ToArray();
        combos[0].SelectedIndex = 2; combos[1].SelectedIndex = 1; combos[2].SelectedIndex = 3;
        var saved = new Storage(store.Root).Settings;
        Check(saved.StartPage == "dev" && saved.CloseMode == "minimize" && saved.Refresh == 30, "startup close and refresh persisted");
        SystemCommands.CloseWindow(w); await Task.Delay(180);
        Check(!w.IsVisible && w.IsLoaded && TrayProbe.Registered(w),"direct tray preference");
        Call("RestoreFromTray"); await Task.Delay(130);
        await Press("服务与容器",body);
        var fold = Find<CheckBox>(body).Single(c => c.Content?.ToString() == "默认收起");
        fold.IsChecked = false; fold.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        await Press("Docker 管理"); Check(!(bool)store.Settings.FoldServices && (bool)Get("showManaged")!, "Docker collapse preference");
        await Press("偏好设置"); await Press("服务与容器",body);
        await Press("添加服务",body);
        var list = Find<ListBox>(dialog).Single();
        if (list.Items.Count > 0)
        {
            list.SelectedIndex = 0; await Task.Delay(60);
            await Press("添加到面板",dialog); await Idle();
            Check(store.Settings.WindowsServices.Count == 1,"manual enrollment saved without controlling a service");
            await Press("取消接入", body); await Press("确认移除",dialog); await Idle();
            Check(store.Settings.WindowsServices.Count == 0,"remove registration");
        }
        else Call("Dismiss");
        await Press("开发与终端",body);
        Find<ComboBox>(body).Single().SelectedIndex = 1;
        Check(store.Settings.ShellKind == "powershell", "terminal choice saved");
        var shell = DevTools.Terminal(store.Root, [], store.Settings.ShellKind);
        Check(shell.FileName.EndsWith("powershell.exe") && shell.ArgumentList.Contains("-NoProfile"), "PowerShell launch plan");
        await Press("备份与恢复",body); await Press("立即备份",body);
        var backup = store.PreferenceBackups(out int skipped).Single();
        var plain = Storage.Unseal(File.ReadAllText(Directory.GetFiles(store.PreferencesDirectory).Single()));
        Check(skipped == 0 && !plain.Contains("Installs") && !plain.Contains(instance.Secret) && !plain.Contains(instance.Token), "backup excludes instances and secrets");
        await Press("恢复默认",body); await Press("备份并重置",dialog); await Idle();
        Check(store.Settings.Refresh == 10 && store.Settings.CloseMode == "ask" && store.Settings.FoldServices && store.Settings.ShellKind == "cmd", "reset default user preferences");
        var history = store.PreferenceBackups(out _);
        Check(history.Count == 2 && history[0].Reason.Contains("重置前"),"backup before reset");
        await Press("预览恢复",body); await Press("备份并恢复",dialog); await Idle();
        saved = new Storage(store.Root).Settings;
        Check(saved.WorkspaceId == id && saved.Installs.Single().Token == instance.Token && saved.Installs[0].Secret == instance.Secret,"workspace and original instance preserved");
        Check(saved.ShellKind == "powershell" && saved.Refresh == 30 && saved.CloseMode == "minimize" && saved.StartPage == "dev" && !saved.FoldServices, "restore previous settings");
        Check(store.PreferenceBackups(out _).Count == 3, "backup before restore");
        try { store.ReplacePreferences(backup with { WorkspaceId = "other" }); throw new Exception("Bad backup restored"); }
        catch (InvalidOperationException) { Console.WriteLine("PASS reject other workspace"); }
        try { store.EditPreferences(p => p.CloseMode = "unsupported"); throw new Exception("bad edit accepted"); }
        catch (InvalidDataException) { Check(store.Settings.CloseMode == "minimize", "invalid setting leaves original state"); }
        var reopened = new MainWindow(new Storage(store.Root)) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000 };
        Check((string)typeof(MainWindow).GetField("page",flags)!.GetValue(reopened)! == "dev","new start page applied");
        store.EditPreferences(p=>p.CloseMode="exit");
        SystemCommands.CloseWindow(w); await Task.Delay(180);
        Check(!w.IsLoaded, "direct exit preference");
        Console.WriteLine("PASS PREFERENCES SUITE");
    }
}

