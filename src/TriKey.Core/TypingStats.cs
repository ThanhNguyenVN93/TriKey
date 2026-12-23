using System.Text.Json;

namespace TriKey.Core;

public sealed class TypingStatsData
{
    public long WordsVi { get; set; }
    public long WordsZh { get; set; }
    public long WordsEn { get; set; }
    public long Corrections { get; set; }
    public double PeakWpm { get; set; }
}

/// <summary>Tracks local offline typing counts and estimated WPM without storing any typed text.</summary>
public sealed class TypingStats
{
    private readonly string _path;
    private readonly object _sync = new();
    private TypingStatsData _data = new();
    private readonly Queue<long> _recentWordTicks = new();
    private bool _dirty;

    public TypingStats(string? path = null)
    {
        _path = path ?? AppDataPaths.GetPath("stats.json");
        Load();
    }

    public TypingStatsData Snapshot()
    {
        lock (_sync)
        {
            return new TypingStatsData
            {
                WordsVi = _data.WordsVi,
                WordsZh = _data.WordsZh,
                WordsEn = _data.WordsEn,
                Corrections = _data.Corrections,
                PeakWpm = _data.PeakWpm,
            };
        }
    }

    public double CurrentWpm
    {
        get
        {
            lock (_sync)
            {
                PruneOldTicks(Environment.TickCount64);
                if (_recentWordTicks.Count < 2) return 0;
                long spanMs = Math.Max(Environment.TickCount64 - _recentWordTicks.Peek(), 1000);
                return Math.Round(_recentWordTicks.Count * 60000.0 / spanMs, 1);
            }
        }
    }

    public void RecordWord(InputMode mode)
    {
        lock (_sync)
        {
            switch (mode)
            {
                case InputMode.VI: _data.WordsVi++; break;
                case InputMode.ZH: _data.WordsZh++; break;
                default: _data.WordsEn++; break;
            }
            long now = Environment.TickCount64;
            _recentWordTicks.Enqueue(now);
            PruneOldTicks(now);
            if (_recentWordTicks.Count >= 5)
            {
                long spanMs = Math.Max(now - _recentWordTicks.Peek(), 1000);
                double wpm = Math.Round(_recentWordTicks.Count * 60000.0 / spanMs, 1);
                if (wpm > _data.PeakWpm) _data.PeakWpm = wpm;
            }
            _dirty = true;
        }
    }

    public void RecordCorrection()
    {
        lock (_sync)
        {
            _data.Corrections++;
            _dirty = true;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _data = new TypingStatsData();
            _recentWordTicks.Clear();
            _dirty = true;
        }
        SaveIfDirty();
    }

    public void SaveIfDirty()
    {
        TypingStatsData? copy = null;
        lock (_sync)
        {
            if (!_dirty) return;
            _dirty = false;
            copy = new TypingStatsData
            {
                WordsVi = _data.WordsVi,
                WordsZh = _data.WordsZh,
                WordsEn = _data.WordsEn,
                Corrections = _data.Corrections,
                PeakWpm = _data.PeakWpm,
            };
        }

        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_path, JsonSerializer.Serialize(copy));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Load()
    {
        if (!File.Exists(_path)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<TypingStatsData>(File.ReadAllText(_path));
            if (loaded is not null) _data = loaded;
        }
        catch { }
    }

    private void PruneOldTicks(long now)
    {
        while (_recentWordTicks.Count > 0 && now - _recentWordTicks.Peek() > 60_000)
            _recentWordTicks.Dequeue();
    }
}
