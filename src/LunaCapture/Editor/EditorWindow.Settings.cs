using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    readonly Action? _showSettings;

    void ShowSettings()
    {
        _stripOpen = false;
        Invalidate();
        if (_showSettings != null) _showSettings();
        else ShowStatus(T("미리보기에서는 설정을 변경할 수 없어요", "You can't change settings in the preview"));
    }

    internal void RefreshToolbar()
    {
        _toolbar.HoverIndex = -1;
        if (_clientW > 0 && _clientH > 0) LayoutCanvas(_clientW, _clientH);
        Invalidate();
    }

    internal void ReloadHistory()
    {
        if (_openEntry == null) return;
        EndHistoryScroll();
        if (AppSettings.Current.HistoryMax == 0)
        {
            _panel?.Dispose();
            _panel = null;
        }
        else
        {
            _panel ??= new HistoryPanel { CurrentId = _doc.HistoryId };
            _panel.SetScale(_scale);
            _panel.Load();
        }
        OnResize(_clientW, _clientH);
    }
}
