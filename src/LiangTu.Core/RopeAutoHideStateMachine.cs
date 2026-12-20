namespace LiangTu.Core;

public enum RopeVisibilityState
{
    Hidden,
    Revealing,
    Visible,
    Hiding,
    Interacting,
}

public sealed class RopeAutoHideStateMachine
{
    private int _interactionDepth;
    private DateTimeOffset? _deadline;

    public RopeAutoHideStateMachine(bool autoHideEnabled = true, TimeSpan? autoHideDelay = null)
    {
        AutoHideEnabled = autoHideEnabled;
        AutoHideDelay = autoHideDelay ?? TimeSpan.FromMinutes(2);
        if (AutoHideDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(autoHideDelay));
        }
    }

    public bool AutoHideEnabled { get; private set; }

    public TimeSpan AutoHideDelay { get; }

    public RopeVisibilityState State { get; private set; } = RopeVisibilityState.Hidden;

    public bool IsVisible => State is
        RopeVisibilityState.Revealing
        or RopeVisibilityState.Visible
        or RopeVisibilityState.Interacting;

    public bool IsInteractionActive => _interactionDepth > 0;

    public void Show(DateTimeOffset now)
    {
        if (State is RopeVisibilityState.Revealing
            or RopeVisibilityState.Visible
            or RopeVisibilityState.Interacting)
        {
            return;
        }

        State = RopeVisibilityState.Revealing;
        _deadline = null;
    }

    public void CompleteShow(DateTimeOffset now)
    {
        if (State != RopeVisibilityState.Revealing)
        {
            return;
        }

        State = _interactionDepth > 0
            ? RopeVisibilityState.Interacting
            : RopeVisibilityState.Visible;
        _deadline = State == RopeVisibilityState.Visible && AutoHideEnabled
            ? now + AutoHideDelay
            : null;
    }

    public void HideImmediately()
    {
        State = RopeVisibilityState.Hidden;
        _interactionDepth = 0;
        _deadline = null;
    }

    public bool BeginHide()
    {
        if (!IsVisible || _interactionDepth > 0)
        {
            return false;
        }

        State = RopeVisibilityState.Hiding;
        _deadline = null;
        return true;
    }

    public void ForceBeginHide()
    {
        State = RopeVisibilityState.Hiding;
        _interactionDepth = 0;
        _deadline = null;
    }

    public void CompleteHide()
    {
        State = RopeVisibilityState.Hidden;
        _deadline = null;
    }

    public void BeginInteraction(DateTimeOffset now)
    {
        _deadline = null;
        _interactionDepth++;
        if (IsVisible)
        {
            State = RopeVisibilityState.Interacting;
        }
    }

    public void EndInteraction(DateTimeOffset now)
    {
        if (_interactionDepth == 0)
        {
            return;
        }

        _interactionDepth--;
        if (_interactionDepth == 0 && State == RopeVisibilityState.Interacting)
        {
            State = RopeVisibilityState.Visible;
            _deadline = AutoHideEnabled ? now + AutoHideDelay : null;
        }
    }

    public bool Tick(DateTimeOffset now)
    {
        if (State != RopeVisibilityState.Visible
            || !AutoHideEnabled
            || _interactionDepth > 0
            || _deadline is null
            || now < _deadline)
        {
            return false;
        }

        return BeginHide();
    }

    public void SetAutoHideEnabled(bool enabled, DateTimeOffset now)
    {
        AutoHideEnabled = enabled;
        if (!enabled)
        {
            _deadline = null;
            return;
        }

        if (State == RopeVisibilityState.Visible && _interactionDepth == 0)
        {
            _deadline = now + AutoHideDelay;
        }
    }
}
