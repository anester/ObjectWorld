namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// Run mode's thin bar in full screen (Spec 8 §2): hidden until the pointer rests at the top edge
/// of the screen for <see cref="ShowDelay"/> or the ☰ menu is opened, and hidden again
/// <see cref="HideDelay"/> after the pointer leaves it. While <see cref="Enabled"/> is false the bar
/// is always shown.
/// </summary>
public sealed class RunBarAutoHide : ObservableObject, IDisposable
{
    public static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(1);

    private readonly ITimer _showTimer;
    private readonly ITimer _hideTimer;
    private readonly Action<Action> _post;
    private bool _enabled;
    private bool _isShown = true;
    private bool _menuOpen;
    private bool _atTop;
    private bool _overBar;
    private bool _showPending;
    private bool _hidePending;

    /// <param name="post">Runs timer callbacks on the UI thread.</param>
    public RunBarAutoHide(TimeProvider? time = null, Action<Action>? post = null)
    {
        time ??= TimeProvider.System;
        _post = post ?? (a => a());
        _showTimer = time.CreateTimer(_ => _post(OnShowDue), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _hideTimer = time.CreateTimer(_ => _post(OnHideDue), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>True in full screen run mode; the bar then hides itself.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            CancelShow();
            CancelHide();
            IsShown = !value || _menuOpen;
            OnPropertyChanged();
        }
    }

    public bool IsShown
    {
        get => _isShown;
        private set
        {
            if (_isShown == value)
                return;
            _isShown = value;
            OnPropertyChanged();
        }
    }

    /// <summary>The pointer moved: whether it is at the top edge of the window and whether it is over the bar.</summary>
    public void PointerMoved(bool atTopEdge, bool overBar)
    {
        (_atTop, _overBar) = (atTopEdge, overBar);
        if (!_enabled)
            return;
        if (IsShown)
        {
            if (atTopEdge || overBar || _menuOpen)
                CancelHide();
            else if (!_hidePending)
                StartHide();
        }
        else if (atTopEdge)
        {
            if (!_showPending)
            {
                _showPending = true;
                _showTimer.Change(ShowDelay, Timeout.InfiniteTimeSpan);
            }
        }
        else
            CancelShow();
    }

    /// <summary>The pointer left the window.</summary>
    public void PointerExited() => PointerMoved(false, false);

    /// <summary>The ☰ menu opened (also with Alt) or closed. The bar stays while it is open.</summary>
    public void SetMenuOpen(bool open)
    {
        _menuOpen = open;
        if (!_enabled)
            return;
        if (open)
        {
            CancelShow();
            CancelHide();
            IsShown = true;
        }
        else if (!_atTop && !_overBar)
            StartHide();
    }

    private void StartHide()
    {
        _hidePending = true;
        _hideTimer.Change(HideDelay, Timeout.InfiniteTimeSpan);
    }

    private void CancelShow()
    {
        _showPending = false;
        _showTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private void CancelHide()
    {
        _hidePending = false;
        _hideTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private void OnShowDue()
    {
        if (!_showPending)
            return;
        _showPending = false;
        if (_enabled && _atTop)
            IsShown = true;
    }

    private void OnHideDue()
    {
        if (!_hidePending)
            return;
        _hidePending = false;
        if (_enabled && !_menuOpen && !_atTop && !_overBar)
            IsShown = false;
    }

    public void Dispose()
    {
        _showTimer.Dispose();
        _hideTimer.Dispose();
    }
}
