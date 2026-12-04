namespace TriKey.Core;

public sealed class ModeRouter
{
    private readonly AppConfig _config;

    public ModeRouter(AppConfig config, InputMode initial = InputMode.EN)
    {
        _config = config;
        CurrentMode = initial;
    }

    public InputMode CurrentMode { get; private set; }

    public event Action<InputMode>? ModeChanged;

    public InputMode Cycle()
    {
        SetMode(CurrentMode switch
        {
            InputMode.EN => InputMode.VI,
            InputMode.VI => InputMode.ZH,
            _ => InputMode.EN,
        });
        return CurrentMode;
    }

    public void SetMode(InputMode mode)
    {
        if (mode == CurrentMode) return;
        CurrentMode = mode;
        ModeChanged?.Invoke(mode);
    }

    /// <summary>Accepts a process name or full path. Returns true if a rule matched.</summary>
    public bool OnForegroundAppChanged(string? processName)
    {
        if (!_config.AppAwareMode || string.IsNullOrWhiteSpace(processName)) return false;
        var name = processName[(processName.LastIndexOfAny(['\\', '/']) + 1)..];
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        foreach (var (app, mode) in _config.AppRules)
        {
            if (!string.Equals(app, name, StringComparison.OrdinalIgnoreCase)) continue;
            SetMode(mode);
            return true;
        }
        return false;
    }
}
