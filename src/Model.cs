using System;
using System.Collections.Generic;

namespace LastPickChecker
{
    /// <summary>Уровень опасности находки.</summary>
    public enum Sev
    {
        Info = 0,     // просто данные для отчёта
        Low = 1,      // мелочь, смотреть глазами
        Medium = 2,   // подозрительно
        High = 3,     // почти наверняка нарушение
        Critical = 4  // читерский софт / зачистка следов
    }

    public class Finding
    {
        public Sev Level;
        public string Title;
        public string Detail;
        public DateTime? When;

        public Finding()
        {
            Level = Sev.Info;
            Title = "";
            Detail = "";
        }
    }

    public class CheckResult
    {
        public string Name;
        public string Category;
        public string Error;
        public bool Skipped;
        public string SkipReason;
        public long ElapsedMs;
        public List<Finding> Findings = new List<Finding>();

        public CheckResult()
        {
            Name = "";
            Category = "";
        }

        public int CountFrom(Sev min)
        {
            int n = 0;
            foreach (Finding f in Findings)
                if (f.Level >= min) n++;
            return n;
        }

        public Sev Worst()
        {
            Sev s = Sev.Info;
            foreach (Finding f in Findings)
                if (f.Level > s) s = f.Level;
            return s;
        }
    }

    /// <summary>Файл, удалённый по данным USN-журнала / корзины.</summary>
    public class DeletedFile
    {
        public string Path;
        public DateTime When;
        public string Source;
    }

    /// <summary>Общее состояние проверки: чеки складывают сюда данные друг для друга.</summary>
    public class Session
    {
        public bool IsAdmin;
        public string OutDir;
        public string Nick;
        public string Code;
        public DateTime Started;
        public DateTime OsInstall;
        public DateTime BootTime;

        public List<CheckResult> Results = new List<CheckResult>();

        /// <summary>Удалённые файлы (USN + корзина) — для перекрёстных проверок.</summary>
        public List<DeletedFile> Deleted = new List<DeletedFile>();

        /// <summary>Пути exe/jar, которые точно запускались (BAM, UserAssist, Shimcache, Prefetch).</summary>
        public List<string> Executed = new List<string>();

        /// <summary>Флаги для итогового блока «Анти-форензика».</summary>
        public List<string> AntiForensics = new List<string>();

        public List<string> Screenshots = new List<string>();

        public object Lock = new object();

        public void AddDeleted(string path, DateTime when, string source)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (Lock)
            {
                Deleted.Add(new DeletedFile { Path = path, When = when, Source = source });
            }
        }

        public void AddExecuted(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (Lock)
            {
                Executed.Add(path);
            }
        }

        public void Flag(string text)
        {
            lock (Lock)
            {
                if (!AntiForensics.Contains(text)) AntiForensics.Add(text);
            }
        }

        public Sev Worst()
        {
            Sev s = Sev.Info;
            foreach (CheckResult r in Results)
            {
                Sev w = r.Worst();
                if (w > s) s = w;
            }
            return s;
        }

        public int Count(Sev level)
        {
            int n = 0;
            foreach (CheckResult r in Results)
                foreach (Finding f in r.Findings)
                    if (f.Level == level) n++;
            return n;
        }
    }

    /// <summary>Контекст одной проверки.</summary>
    public class Ctx
    {
        public Session S;
        public CheckResult R;
        public Action<string> Progress;

        public void Add(Sev level, string title, string detail)
        {
            Add(level, title, detail, null);
        }

        public void Add(Sev level, string title, string detail, DateTime? when)
        {
            Finding f = new Finding();
            f.Level = level;
            f.Title = title == null ? "" : title;
            f.Detail = detail == null ? "" : detail;
            f.When = when;
            R.Findings.Add(f);
        }

        public void Say(string text)
        {
            if (Progress != null) Progress(text);
        }
    }

    public interface ICheck
    {
        string Name { get; }
        string Category { get; }
        bool NeedsAdmin { get; }
        bool NeedsUiThread { get; }
        void Run(Ctx ctx);
    }
}
