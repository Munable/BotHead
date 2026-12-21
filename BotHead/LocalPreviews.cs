using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace BotHead;

// Owned by the local UI thread. This state only affects the pictures we
// request. Sharing our desktop, task delivery and peer grants are separate.
internal sealed class LocalPreviews(Store store)
{
    internal bool Paused { get; private set; } = store.Read(s => s.PreviewsPaused);
    internal bool Desktop { get; private set; } = true;
    internal bool Allowed => Desktop && !Paused;
    internal long Revision { get; private set; }
    internal bool Current(long revision) => Allowed && Revision == revision;
    internal string Message => !Desktop ? "本机桌面不可用，预览已停" : Paused ? "已暂停全部预览" : "";
    internal string ActionLabel => Paused ? "恢复全部预览" : "暂停全部预览";
    internal event Action? Changed;

    // All subscribers must see a stop even if one window has just closed.
    void Refresh()
    {
        Revision++;
        if (Changed is not { } notify)
            return;
        bool faulted = false;
        foreach (Action apply in notify.GetInvocationList())
        {
            try { apply(); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                faulted = true;
            }
        }
        if (faulted)
            store.Note("个别窗口未能更新预览状态，请关闭该窗口后重开。");
    }

    // This is an in-app shortcut. During control, keyboard shortcuts are
    // reserved for the remote desktop except for the local release key.
    internal bool Shortcut(KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.H || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift) ||
            Keyboard.FocusedElement is TextBoxBase)
            return false;
        e.Handled = true;
        if (!e.IsRepeat)
            try { Pause(!Paused); }
            catch (Exception ex) { Ui.Report(ex); }
        return true;
    }

    // Stop first even if persisting the choice fails. Resumption must not
    // start requests until the local preference has been saved successfully.
    internal void Pause(bool paused)
    {
        if (Paused == paused && store.Read(s => s.PreviewsPaused) == paused)
            return;
        if (paused)
        {
            if (!Paused)
            {
                Paused = true;
                Refresh();
            }
            try
            {
                store.Change(s => s.PreviewsPaused = true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("本次已停止预览，但设置未保存。下次启动前请核对本机存储。");
            }
        }
        else
        {
            store.Change(s => s.PreviewsPaused = false);
            Paused = false;
            Refresh();
        }
    }
    internal void SetDesktop(bool present)
    {
        if (Desktop == present)
            return;
        Desktop = present;
        Refresh();
    }
}
