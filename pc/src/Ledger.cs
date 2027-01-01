// 이 PC 에서 Claude 가 마친 일의 장부 (turns.jsonl, 이 PC 밖으로는 하루 합계만 나감) → 하루 정리 · 걸리는 시간 짐작
//   한 줄 = 마친 턴 하나: 끝난 시각 · 걸린 시간 · 프로젝트 · 세션 제목 · 고친 파일 수 · 실행한 명령 수
using System.Text;
using System.Text.Json;

namespace ClaNotiNow.Core;

public sealed class Ledger(string stateDir)
{
    public sealed class Turn
    {
        /// <summary>끝난 시각 (유닉스 초)</summary>
        public long T { get; set; }
        public int D { get; set; }
        public string P { get; set; }
        public string S { get; set; }
        public int F { get; set; }
        public int C { get; set; }
        public DateTime Day => DateTimeOffset.FromUnixTimeSeconds(T).LocalDateTime.Date;
    }

    const int Keep = 3000, MaxBytes = 1 << 20;
    readonly string _file = Path.Combine(stateDir, "turns.jsonl");
    List<Turn> _all;

    /// <summary>마친 턴들 (오래된 것부터)</summary>
    public List<Turn> All
    {
        get
        {
            if (_all != null) return _all;
            var list = new List<Turn>();
            try
            {
                if (File.Exists(_file))
                {
                    using var fs = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var sr = new StreamReader(fs);
                    for (string l; (l = sr.ReadLine()) != null;) try { if (JsonSerializer.Deserialize<Turn>(l) is { T: > 0 and < 99999999999 } t) list.Add(t); } catch (JsonException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return _all = list;
        }
    }

    public void Add(int dur, string project, string session, int files, int commands)
    {
        try
        {
            Directory.CreateDirectory(stateDir);
            if (File.Exists(_file) && new FileInfo(_file).Length > MaxBytes)
            {
                string tmp = _file + ".tmp"; File.WriteAllLines(tmp, All.TakeLast(Keep).Select(x => JsonSerializer.Serialize(x))); File.Move(tmp, _file, true); _all = null;
            }
            var t = new Turn { T = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), D = dur, P = Composer.Cut(Composer.Clean(project), 80), S = Composer.Cut(Composer.Clean(session), 120), F = files, C = commands };
            File.AppendAllText(_file, JsonSerializer.Serialize(t) + "\n", new UTF8Encoding(false)); _all?.Add(t);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // 장부를 못 써도 알림은 보냄
    }

    /// <summary>그날의 합계. 한 일이 없으면 N = 0</summary>
    public DayInfo Day(DateTime day)
    {
        var l = All.Where(x => x.Day == day.Date).ToList();
        return new DayInfo
        {
            D = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), N = l.Count, Sec = l.Sum(x => (long)x.D), Files = l.Sum(x => x.F), Cmds = l.Sum(x => x.C),
            Top = l.GroupBy(x => x.P ?? "Claude Code").Select(g => new DayProject { P = Composer.Cut(g.Key, 30), N = g.Count(), Sec = g.Sum(x => (long)x.D) }).OrderByDescending(x => x.Sec).Take(3).ToList() is { Count: > 0 } t ? t : null,
        };
    }

    /// <summary>이 프로젝트의 최근 작업 40개에서 절반 · 열에 여덟이 끝난 시간(초). 여덟 번도 안 해 본 일은 짐작하지 않음</summary>
    public (int half, int most)? Typical(string project)
    {
        var d = All.Where(x => x.D > 0 && string.Equals(x.P, project, StringComparison.OrdinalIgnoreCase)).TakeLast(40).Select(x => x.D).Order().ToList();
        return d.Count < 8 ? null : (d[d.Count / 2], d[Math.Min(d.Count - 1, d.Count * 8 / 10)]);
    }

    /// <summary>최근 프로젝트 이름 (요즘 쓴 것부터)</summary>
    public List<string> Projects(int days = 30)
    {
        long from = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds();
        return All.Where(x => x.T >= from && x.P != null).Reverse().Select(x => x.P).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
    }
}
