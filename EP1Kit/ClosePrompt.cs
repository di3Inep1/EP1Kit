using System.ComponentModel;
using System.Windows.Threading;

namespace EP1Kit;

public partial class MainWindow
{
    private bool exitApproved;
    private bool ChoosingClose => CloseShade.Visibility == Visibility.Visible;
    private WindowState restoreState = WindowState.Normal;
    private IInputElement? previousFocus;
    private Button? exitChoice;
    private TextBlock? closeNote;
    private int LiveTerminalCount => terminalTabs.Count(t=>t.Live);
    private string ExitTerminalNotice => LiveTerminalCount==0 ? "" :
        $"\n退出会断开 {LiveTerminalCount} 个容器终端，前台任务可能中断。";

    private void OnCloseRequested(object? sender, CancelEventArgs e)
    {
        if (exitApproved || Application.Current.Dispatcher.HasShutdownStarted) return;
        if (!working && !ChoosingClose && Opt.CloseMode == "exit" && LiveTerminalCount==0)
        {
            e.Cancel = !ConfirmLeave();
            return;
        }
        e.Cancel = true;
        if (!ChoosingClose && Opt.CloseMode == "minimize" && !fromTrayExit)
        {
            Dispatcher.InvokeAsync(HideToTray);
            return;
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = restoreState;
            Activate();
        }
        if (ChoosingClose) return;
        previousFocus = Keyboard.FocusedElement;
        var cancel = Btn("取消", HideClosePrompt, "", "flat");
        var minimize = Btn("收起到系统托盘", () =>
        {
            HideClosePrompt();
            HideToTray();
        }, "tray", "primary");
        minimize.IsDefault = true;
        exitChoice = Btn("退出程序", () =>
        {
            if (working) return;
            if (!ConfirmLeave()) { HideClosePrompt(); return; }
            exitApproved = true;
            Close();
        });
        var icon = Box(Glyph("desktop", 21, Green), Light, 10, "");
        icon.Width = icon.Height = 39;
        var heading = Pair(H(icon, Txt("关闭 EP1Kit", 18, Ink, true).MarginOf(12)),
            Symbol("close", "取消关闭", HideClosePrompt, 30));
        closeNote = Txt("", 13, BodyInk, false, true);
        CloseCard.Child = V(heading, closeNote.MarginOf(0, 17, 0, 22),
            Pair(cancel.Left(), H(exitChoice, minimize.MarginOf(10))));
        Surface.IsEnabled = false;
        CloseShade.Visibility = Visibility.Visible;
        RefreshClosePrompt();
        Dispatcher.InvokeAsync(() =>
        {
            if (ChoosingClose && minimize.IsVisible) minimize.Focus();
        }, DispatcherPriority.Input);
    }

    private void RefreshClosePrompt()
    {
        if (!ChoosingClose || closeNote == null || exitChoice == null) return;
        exitChoice.IsEnabled = !working;
        closeNote.Text = (working
            ? "收起到右下角系统托盘后，当前操作会继续执行。请等操作完成后再退出。"
            : dirtyConfig
                ? "Nginx 配置有未保存的更改。收起到系统托盘可保留草稿，退出前会再次确认。"
                : "收起后可在右下角系统托盘或「∧」中单击图标恢复窗口。\n退出 EP1Kit 不会停止正在运行的服务。") + ExitTerminalNotice;
    }

    private void HideClosePrompt()
    {
        CloseShade.Visibility = Visibility.Collapsed;
        CloseCard.Child = null;
        closeNote = null; exitChoice = null;
        Surface.IsEnabled = true;
        if (previousFocus is UIElement { IsVisible: true, IsEnabled: true } element)
            Keyboard.Focus(element);
        previousFocus = null;
    }
}

